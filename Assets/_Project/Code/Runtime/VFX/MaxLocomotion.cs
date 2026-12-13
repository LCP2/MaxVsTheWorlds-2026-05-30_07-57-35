using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// MV-1620: Max's locomotion is motion-captured (<c>Resources/Models/Max/Max_locomotion</c>), not a
    /// hand-written gait. Six clips sit in one <see cref="AnimationMixerPlayable"/> (no Animator Controller):
    /// Combat_Stance, Walk_Forward_While_Shooting, Run_and_Shoot, Walk_Backward_While_Shooting,
    /// Walk_Left_with_Gun and its Humanoid-mirrored twin (the importer's mirror flag, see
    /// <c>MaxModelImportPostprocessor</c>). Max always faces his aim, so the weights come from his velocity in
    /// that frame: <see cref="SolveWeights"/> (pure) blends the four directions by the velocity angle, splits
    /// forward between walk and run, fades to Combat_Stance below 0.1 of max speed; <see cref="Update"/>
    /// smooths them over 0.15 s, scales each clip's playback speed to the ground speed (no skating) and
    /// copies the evaluated pose onto the live bones.
    ///
    /// Like <see cref="MaxGestures"/> the graph drives a hidden copy of the skeleton, never the live bones.
    /// </summary>
    public sealed class MaxLocomotion
    {
        public enum Slot { Idle = 0, WalkForward = 1, RunForward = 2, Backward = 3, Left = 4, Right = 5 }
        public const int SlotCount = 6;

        public static readonly string[] ClipNames =
        {
            "Combat_Stance", "Walk_Forward_While_Shooting", "Run_and_Shoot",
            "Walk_Backward_While_Shooting", "Walk_Left_with_Gun", "Walk_Right_with_Gun",
        };

        /// <summary>Below this fraction of max speed Max stands in Combat_Stance (fully, under 0.1).</summary>
        public const float IdleSpeed01 = 0.1f;
        public const float IdleFadeEnd01 = 0.2f;
        /// <summary>Forward walk cross-fades to the run between these fractions of max speed (run by 0.6+).</summary>
        public const float RunFadeStart01 = 0.5f;
        public const float RunFadeEnd01 = 0.7f;
        public const float SmoothSeconds = 0.15f;
        public const float MinPlaySpeed = 0.6f, MaxPlaySpeed = 1.6f;

        /// <summary>Fallback ground speeds (m/s) for clips whose importer root-motion speed reads ~0.</summary>
        private static readonly float[] TableSpeed = { 0f, 1.1f, 2.16f, 0.77f, 0.88f, 0.88f };

        /// <summary>
        /// Pure. <paramref name="velocity"/> is Max's ground velocity in his aim frame (x = right, z =
        /// forward, m/s). Fills <paramref name="w"/> (length <see cref="SlotCount"/>, sums to 1).
        /// </summary>
        public static void SolveWeights(Vector3 velocity, float maxSpeed, float[] w)
        {
            for (int i = 0; i < SlotCount; i++) w[i] = 0f;
            float speed01 = maxSpeed > 0.01f ? new Vector2(velocity.x, velocity.z).magnitude / maxSpeed : 0f;
            float move = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(IdleSpeed01, IdleFadeEnd01, speed01));
            w[(int)Slot.Idle] = 1f - move;
            if (move <= 0f) return;

            // 2D directional blend: each of the four directions owns 90 degrees either side of its heading
            float angle = Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg;   // 0 = forward, +90 = right
            float fwd = Mathf.Clamp01(1f - Mathf.Abs(Mathf.DeltaAngle(angle, 0f)) / 90f);
            float right = Mathf.Clamp01(1f - Mathf.Abs(Mathf.DeltaAngle(angle, 90f)) / 90f);
            float back = Mathf.Clamp01(1f - Mathf.Abs(Mathf.DeltaAngle(angle, 180f)) / 90f);
            float left = Mathf.Clamp01(1f - Mathf.Abs(Mathf.DeltaAngle(angle, -90f)) / 90f);

            float run = Mathf.Clamp01(Mathf.InverseLerp(RunFadeStart01, RunFadeEnd01, speed01));
            w[(int)Slot.WalkForward] = move * fwd * (1f - run);
            w[(int)Slot.RunForward] = move * fwd * run;
            w[(int)Slot.Backward] = move * back;
            w[(int)Slot.Left] = move * left;
            w[(int)Slot.Right] = move * right;
        }

        /// <summary>Playback speed that makes a clip of native ground speed <paramref name="native"/> keep
        /// pace with <paramref name="actual"/> (clamped 0.6 to 1.6).</summary>
        public static float PlaySpeed(float actual, float native) =>
            native > 0.05f ? Mathf.Clamp(actual / native, MinPlaySpeed, MaxPlaySpeed) : 1f;

        private readonly MaxModelRig _rig;
        private readonly float _maxSpeed;
        private PlayableGraph _graph;
        private AnimationMixerPlayable _mixer;
        private readonly AnimationClipPlayable[] _clips = new AnimationClipPlayable[SlotCount];
        private readonly float[] _length = new float[SlotCount];
        private readonly float[] _native = new float[SlotCount];
        private readonly float[] _time = new float[SlotCount];
        private readonly float[] _speed = new float[SlotCount];
        private readonly float[] _target = new float[SlotCount];
        private readonly float[] _smooth = new float[SlotCount];
        private GameObject _ghost;
        private Transform[] _live, _copy;
        private bool _seeded;

        public bool IsValid { get; private set; }

        public static MaxLocomotion Create(MaxModelRig rig, float maxSpeed) => new MaxLocomotion(rig, maxSpeed);

        private MaxLocomotion(MaxModelRig rig, float maxSpeed)
        {
            _rig = rig;
            _maxSpeed = maxSpeed;
            for (int i = 0; i < SlotCount; i++) _speed[i] = 1f;
            if (rig == null || rig.Animator == null) return;
            var prefab = Resources.Load<GameObject>(MaxModelRig.ResourcePath);
            var clips = Resources.LoadAll<AnimationClip>(GestureTable.ClipsResource);
            if (prefab == null || clips.Length == 0) return;

            var found = new AnimationClip[SlotCount];
            for (int i = 0; i < SlotCount; i++)
                foreach (var c in clips) if (c != null && c.name == ClipNames[i]) { found[i] = c; break; }
            for (int i = 0; i < SlotCount; i++) if (found[i] == null) return;   // all six or none

            _ghost = Object.Instantiate(prefab, rig.Root, false);
            _ghost.name = "MaxLocomotionCopy";
            _ghost.transform.localPosition = rig.Animator.transform.localPosition;
            _ghost.transform.localRotation = rig.Animator.transform.localRotation;
            _ghost.transform.localScale = rig.Animator.transform.localScale;
            foreach (var r in _ghost.GetComponentsInChildren<Renderer>(true)) Kill(r);
            Animator ghostAnimator = _ghost.GetComponent<Animator>();
            if (ghostAnimator == null) { Kill(_ghost); _ghost = null; return; }
            ghostAnimator.applyRootMotion = false;
            ghostAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            _live = rig.Animator.GetComponentsInChildren<Transform>(true);
            _copy = _ghost.GetComponentsInChildren<Transform>(true);
            if (_live.Length != _copy.Length) { Kill(_ghost); _ghost = null; return; }

            _graph = PlayableGraph.Create("MaxLocomotion");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var output = AnimationPlayableOutput.Create(_graph, "MaxLocomotion", ghostAnimator);
            _mixer = AnimationMixerPlayable.Create(_graph, SlotCount);
            output.SetSourcePlayable(_mixer);
            for (int i = 0; i < SlotCount; i++)
            {
                var p = AnimationClipPlayable.Create(_graph, found[i]);
                p.SetApplyFootIK(false);
                p.SetSpeed(0.0);   // time is advanced by hand (looped)
                _graph.Connect(p, 0, _mixer, i);
                _mixer.SetInputWeight(i, 0f);
                _clips[i] = p;
                _length[i] = Mathf.Max(0.05f, found[i].length);

                // native ground speed: the importer's root-motion speed over one loop, else the table
                float measured = new Vector2(found[i].averageSpeed.x, found[i].averageSpeed.z).magnitude;
                _native[i] = measured > 0.3f ? measured : TableSpeed[i];
                Debug.Log($"[MaxLocomotion] {ClipNames[i]}: length {_length[i]:F2} s, native ground speed {_native[i]:F2} m/s"
                          + (measured > 0.3f ? " (measured)" : $" (table; root-motion speed read {measured:F2})"));
            }
            _graph.Play();
            IsValid = true;
        }

        /// <summary>The mixer input's current weight (smoothed).</summary>
        public float InputWeight(Slot s) => IsValid ? _mixer.GetInputWeight((int)s) : 0f;

        /// <summary>The clip playable's playback speed for this slot (actual / native ground speed, clamped).</summary>
        public float PlaybackSpeed(Slot s) => _speed[(int)s];

        public Slot Dominant()
        {
            int best = 0;
            for (int i = 1; i < SlotCount; i++) if (InputWeight((Slot)i) > InputWeight((Slot)best)) best = i;
            return (Slot)best;
        }

        /// <summary>Evaluates the mixer and writes every bone of the live skeleton. <paramref name="velocity"/>
        /// is the ground velocity in the aim frame (x right, z forward, m/s); <paramref name="dt"/> &lt; 0
        /// snaps the smoothed weights (first frame, tests).</summary>
        public void Update(Vector3 velocity, float dt)
        {
            if (!IsValid) return;
            SolveWeights(velocity, _maxSpeed, _target);
            float k = dt < 0f || !_seeded ? 1f : 1f - Mathf.Exp(-dt * 3f / SmoothSeconds);   // ~95% in 0.15 s
            _seeded = true;
            float actual = new Vector2(velocity.x, velocity.z).magnitude;
            float step = Mathf.Max(0f, dt);
            for (int i = 0; i < SlotCount; i++)
            {
                _smooth[i] = Mathf.Lerp(_smooth[i], _target[i], k);
                _speed[i] = i == (int)Slot.Idle ? 1f : PlaySpeed(actual, _native[i]);
                _time[i] = Mathf.Repeat(_time[i] + step * _speed[i], _length[i]);
                _clips[i].SetTime(_time[i]);
                _mixer.SetInputWeight(i, _smooth[i]);
            }
            _graph.Evaluate(0f);

            for (int i = 0; i < _live.Length; i++)
            {
                _live[i].localPosition = _copy[i].localPosition;
                _live[i].localRotation = _copy[i].localRotation;
            }
        }

        private static void Kill(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o);
        }

        public void Destroy()
        {
            if (_graph.IsValid()) _graph.Destroy();
            Kill(_ghost);
        }
    }
}
