using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// MV-1610: plays Max's three Meshy gesture clips (Big_Wave_Hello, Booster_Activate, Charged_Ground_Slam)
    /// from code through a PlayableGraph (AnimationClipPlayable -> AnimationLayerMixerPlayable). No Animator
    /// Controller, no .anim, no keyframing.
    ///
    /// The graph drives a hidden copy of Max's skeleton (no renderers, same prefab, same place under the model
    /// wrapper), never the live bones: the live bones are rewritten every frame by <see cref="MaxModelRig.Pose"/>,
    /// and an Animator evaluated over bones something else has just written does not reliably overwrite them.
    /// <see cref="Apply"/> then blends the copy's masked bones (the upper body - Spine and everything under it -
    /// or, for the slam, the whole body) into the live ones by <see cref="MaxGestureMachine.Weight"/> (fade in
    /// 0.15 s, out 0.2 s). The legs keep Pose's code-driven gait. Bones Pose never writes (fingers, shoulders,
    /// ...) return to rest each frame so a finished gesture leaves nothing behind.
    /// </summary>
    public sealed class MaxGestures
    {
        public readonly MaxGestureMachine Machine = new MaxGestureMachine();

        private readonly MaxModelRig _rig;
        private PlayableGraph _graph;
        private AnimationLayerMixerPlayable _mixer;
        private readonly AnimationClipPlayable[] _clips = new AnimationClipPlayable[3];
        private readonly bool[] _hasClip = new bool[3];
        private AvatarMask _upperMask, _fullMask;

        private GameObject _ghost;
        private Transform[] _live, _copy;
        private Vector3[] _restPos;
        private Quaternion[] _restRot;
        private bool[] _upper, _driven;
        private int _handL, _handR;
        private bool _dirty;

        public bool HasClips { get; private set; }

        public static MaxGestures Create(MaxModelRig rig) => new MaxGestures(rig);

        private MaxGestures(MaxModelRig rig)
        {
            _rig = rig;
            if (rig == null || rig.Animator == null) return;
            var prefab = Resources.Load<GameObject>(MaxModelRig.ResourcePath);
            var clips = Resources.LoadAll<AnimationClip>(GestureTable.ClipsResource);
            if (prefab == null || clips.Length == 0) return;

            // the hidden copy: same prefab, same parent and local pose as the live model, every renderer removed
            _ghost = Object.Instantiate(prefab, rig.Root, false);
            _ghost.name = "MaxGestureCopy";
            _ghost.transform.localPosition = rig.Animator.transform.localPosition;
            _ghost.transform.localRotation = rig.Animator.transform.localRotation;
            _ghost.transform.localScale = rig.Animator.transform.localScale;
            foreach (var r in _ghost.GetComponentsInChildren<Renderer>(true)) Kill(r);
            Animator ghostAnimator = _ghost.GetComponent<Animator>();
            if (ghostAnimator == null) { Kill(_ghost); _ghost = null; return; }
            ghostAnimator.applyRootMotion = false;
            ghostAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;   // no renderers left: "based on renderers" would cull it forever

            _live = rig.Animator.GetComponentsInChildren<Transform>(true);
            _copy = _ghost.GetComponentsInChildren<Transform>(true);
            if (_live.Length != _copy.Length) { Kill(_ghost); _ghost = null; return; }
            int n = _live.Length;
            _restPos = new Vector3[n]; _restRot = new Quaternion[n];
            _upper = new bool[n]; _driven = new bool[n];
            var upperSet = new HashSet<Transform>();
            if (rig.Spine != null) foreach (var t in rig.Spine.GetComponentsInChildren<Transform>(true)) upperSet.Add(t);
            for (int i = 0; i < n; i++)
            {
                _restPos[i] = _live[i].localPosition; _restRot[i] = _live[i].localRotation;
                _upper[i] = upperSet.Contains(_live[i]);
                _driven[i] = rig.IsPoseDriven(_live[i]);
                if (_live[i] == rig.HandL) _handL = i;
                if (_live[i] == rig.HandR) _handR = i;
            }

            _upperMask = NewMask(fullBody: false);
            _fullMask = NewMask(fullBody: true);

            _graph = PlayableGraph.Create("MaxGestures");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var output = AnimationPlayableOutput.Create(_graph, "MaxGestures", ghostAnimator);
            _mixer = AnimationLayerMixerPlayable.Create(_graph, 3);
            output.SetSourcePlayable(_mixer);
            for (int i = 0; i < 3; i++)
            {
                GestureDef def = GestureTable.Of((GestureId)i);
                AnimationClip clip = null;
                foreach (var c in clips) if (c != null && c.name == def.ClipName) { clip = c; break; }
                if (clip == null) continue;
                var p = AnimationClipPlayable.Create(_graph, clip);
                p.SetApplyFootIK(false);
                p.SetSpeed(0.0);   // time is set by hand
                _graph.Connect(p, 0, _mixer, i);
                _mixer.SetInputWeight(i, 0f);
                _mixer.SetLayerMaskFromAvatarMask((uint)i, def.FullBody ? _fullMask : _upperMask);
                _clips[i] = p; _hasClip[i] = true;
                Machine.SetClipLength((GestureId)i, clip.length);
            }
            HasClips = _hasClip[0] || _hasClip[1] || _hasClip[2];
            if (!HasClips) return;
            _graph.Play();

            if (_hasClip[(int)GestureId.Slam])
                Machine.SetSlamImpactClipTime(LowestHandClipTime(GestureId.Slam));
        }

        private static AvatarMask NewMask(bool fullBody)
        {
            var m = new AvatarMask();
            foreach (AvatarMaskBodyPart part in System.Enum.GetValues(typeof(AvatarMaskBodyPart)))
            {
                if (part == AvatarMaskBodyPart.LastBodyPart) continue;
                bool legsOrRoot = part == AvatarMaskBodyPart.Root || part == AvatarMaskBodyPart.LeftLeg
                               || part == AvatarMaskBodyPart.RightLeg;
                m.SetHumanoidBodyPartActive(part, fullBody || !legsOrRoot);
            }
            return m;
        }

        /// <summary>The clip time (seconds) at which the lower of the two hands is at its lowest world height -
        /// the slam's impact frame. Measured on the imported clip by sampling the graph at 60 Hz.</summary>
        public float LowestHandClipTime(GestureId id)
        {
            if (!HasClips || !_hasClip[(int)id]) return 0f;
            float length = (float)_clips[(int)id].GetAnimationClip().length;
            float bestY = float.MaxValue, bestT = 0f;
            for (float t = 0f; t <= length + 1e-4f; t += 1f / 60f)
            {
                float y = HandHeightAt(id, t);
                if (y < bestY) { bestY = y; bestT = t; }
            }
            return bestT;
        }

        /// <summary>World height of the lower hand when <paramref name="id"/>'s clip is at <paramref name="clipTime"/>.</summary>
        public float HandHeightAt(GestureId id, float clipTime)
        {
            Evaluate(id, clipTime);
            return Mathf.Min(_copy[_handL].position.y, _copy[_handR].position.y);
        }

        private void Evaluate(GestureId id, float clipTime)
        {
            int i = (int)id;
            for (int k = 0; k < 3; k++) _mixer.SetInputWeight(k, k == i ? 1f : 0f);
            _clips[i].SetTime(clipTime);
            _graph.Evaluate(0f);
        }

        /// <summary>Call every frame AFTER <see cref="MaxModelRig.Pose"/>.</summary>
        public void Apply()
        {
            if (!HasClips) return;

            if (_dirty)
            {
                // fingers, shoulders, ...: nothing else resets them
                for (int i = 0; i < _live.Length; i++)
                    if (!_driven[i]) { _live[i].localPosition = _restPos[i]; _live[i].localRotation = _restRot[i]; }
                _dirty = false;
            }

            GestureId id = Machine.Active;
            float w = Machine.Weight;
            if (id == GestureId.None || w <= 0.0005f || !_hasClip[(int)id]) return;

            Evaluate(id, Machine.ClipTime);

            bool full = GestureTable.Of(id).FullBody;
            for (int i = 0; i < _live.Length; i++)
            {
                if (!full && !_upper[i]) continue;   // the legs keep the code-driven gait
                // MV-1616: the clip animates Hips absolutely; add back how far the shortened legs lowered it
                Vector3 target = _copy[i].localPosition + (_live[i] == _rig.Hips ? _rig.HipsLocalOffset : Vector3.zero);
                _live[i].localPosition = Vector3.Lerp(_live[i].localPosition, target, w);
                _live[i].localRotation = Quaternion.Slerp(_live[i].localRotation, _copy[i].localRotation, w);
            }
            _dirty = true;
        }

        private static void Kill(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o);
        }

        public void Destroy()
        {
            if (_graph.IsValid()) _graph.Destroy();
            Kill(_upperMask); Kill(_fullMask); Kill(_ghost);
        }
    }
}
