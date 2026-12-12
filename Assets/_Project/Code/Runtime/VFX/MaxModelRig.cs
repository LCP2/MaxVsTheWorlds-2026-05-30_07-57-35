using UnityEngine;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// MV-1608: Max's body is the Meshy-generated, Mixamo-skeleton model
    /// (<c>Resources/Models/Max/Max_rigged</c>), driven entirely from code: no clips, no Animator
    /// Controller. <see cref="MaxRig"/> keeps every gameplay hook (aim, recoil, lean, wave, hit flash)
    /// and hands this class the numbers; this class owns the bones.
    ///
    /// Pose maths is pure (<see cref="Gait"/>, <see cref="SolveYaw"/>, <see cref="TwoBoneElbow"/>); only
    /// <see cref="Pose"/> touches transforms, and it writes every bone from its captured rest pose each
    /// call, so nothing accumulates. Rotations are authored in the rig's own axes (+Z forward, +X right,
    /// +Y up), not the bones' local axes, because Mixamo-style rest rotations are not axis-aligned.
    /// </summary>
    public sealed class MaxModelRig
    {
        public const string ResourcePath = "Models/Max/Max_rigged";

        /// <summary>The legacy code-built Max stood 1.955 m to the top of his hair (measured on
        /// <c>MaxBody.Build</c>'s body renderers, feet at y = 0, MV-1608). The model is scaled to match.</summary>
        public const float TargetHeight = 1.955f;

        /// <summary>The upper body may twist this far from the hips toward the aim; beyond it the hips turn.</summary>
        public const float MaxSpineTwist = 60f;

        public const float LegSwingDegrees = 28f;
        public const float KneeFlexRange = 58f;
        public const float KneeFlexBase = 6f;
        public const float BreathHz = 0.25f;
        public const float BreathAmount = 0.012f;

        // ---------------------------------------------------------------- pure pose maths

        public struct Gait
        {
            public float UpLegL, UpLegR, KneeL, KneeR, FootL, FootR;
        }

        /// <summary>Leg angles (degrees about the rig's right axis) at a gait phase in cycles
        /// [0, 1) and a speed 0..1. Left and right are half a cycle apart.</summary>
        public static Gait SolveGait(float phase01, float speed01)
        {
            float q = phase01 * Mathf.PI * 2f;
            float swing = Mathf.Sin(q) * LegSwingDegrees * speed01;
            float kneeL = (Mathf.Max(0f, Mathf.Cos(q)) * KneeFlexRange + KneeFlexBase) * speed01;
            float kneeR = (Mathf.Max(0f, Mathf.Cos(q + Mathf.PI)) * KneeFlexRange + KneeFlexBase) * speed01;
            return new Gait
            {
                UpLegL = swing, UpLegR = -swing, KneeL = kneeL, KneeR = kneeR,
                // keep the soles roughly level while the leg swings
                FootL = -(swing * 0.5f) - kneeL * 0.3f, FootR = swing * 0.5f - kneeR * 0.3f,
            };
        }

        /// <summary>
        /// Where the hips and the upper body face, in world yaw degrees. Not aiming (or not moving): the
        /// whole body faces <paramref name="aimYaw"/>. Aiming while moving: the hips face the move
        /// direction and the upper body twists to the aim, up to <see cref="MaxSpineTwist"/>; past that the
        /// hips turn to keep the twist at the limit.
        /// </summary>
        public static void SolveYaw(float moveYaw, float aimYaw, bool aiming, bool moving,
                                    out float hipsYaw, out float spineTwist)
        {
            if (!aiming || !moving)
            {
                hipsYaw = aimYaw;
                spineTwist = 0f;
                return;
            }
            float delta = Mathf.DeltaAngle(moveYaw, aimYaw);
            spineTwist = Mathf.Clamp(delta, -MaxSpineTwist, MaxSpineTwist);
            hipsYaw = aimYaw - spineTwist;
        }

        /// <summary>Elbow position for a two-bone arm from <paramref name="shoulder"/> to
        /// <paramref name="target"/> (clamped to reach), bent toward <paramref name="pole"/>.</summary>
        public static Vector3 TwoBoneElbow(Vector3 shoulder, float upperLen, float foreLen,
                                           Vector3 target, Vector3 pole)
        {
            Vector3 to = target - shoulder;
            float d = Mathf.Clamp(to.magnitude, 0.05f, (upperLen + foreLen) * 0.999f);
            Vector3 dir = to.sqrMagnitude > 1e-8f ? to.normalized : Vector3.down;
            float x = (upperLen * upperLen - foreLen * foreLen + d * d) / (2f * d);
            float h = Mathf.Sqrt(Mathf.Max(0f, upperLen * upperLen - x * x));
            Vector3 p = Vector3.ProjectOnPlane(pole, dir);
            p = p.sqrMagnitude > 1e-8f ? p.normalized : Vector3.Cross(dir, Vector3.right).normalized;
            return shoulder + dir * x + p * h;
        }

        // ---------------------------------------------------------------- the model

        public struct Inputs
        {
            public float GaitPhase01;
            public float Speed01;
            public float Aim01;
            public float MoveYaw;
            public float AimYaw;
            public bool Aiming, Moving;
            public float Time;
            /// <summary>World targets the hands reach for; the wrist of the Left/Right hand.</summary>
            public Vector3 HandTargetL, HandTargetR;
            public float HeadYaw, HeadPitch;
        }

        public readonly Transform Root;            // the wrapper: scale + foot offset live here
        public readonly SkinnedMeshRenderer Skin;
        public readonly Animator Animator;
        public readonly float Height;

        public Transform Hips { get; private set; }
        public Transform Spine { get; private set; }
        public Transform Spine2 { get; private set; }
        public Transform Head { get; private set; }
        public Transform UpLegL { get; private set; }
        public Transform UpLegR { get; private set; }
        public Transform LegL { get; private set; }
        public Transform LegR { get; private set; }
        public Transform FootL { get; private set; }
        public Transform FootR { get; private set; }
        public Transform ArmL { get; private set; }
        public Transform ForeArmL { get; private set; }
        public Transform HandL { get; private set; }
        public Transform ArmR { get; private set; }
        public Transform ForeArmR { get; private set; }
        public Transform HandR { get; private set; }

        private readonly Transform _axes;          // the rig's own frame (parent of Root)
        private readonly Transform[] _bones;
        private readonly Quaternion[] _rest;
        private readonly Vector3 _spine2RestScale;
        private readonly float _upperLenL, _foreLenL, _upperLenR, _foreLenR;
        private float _hipsYawLocal, _spineTwist;
        private bool _seeded;

        private MaxModelRig(Transform axes, Transform root, SkinnedMeshRenderer skin, Animator animator, float height)
        {
            _axes = axes; Root = root; Skin = skin; Animator = animator; Height = height;

            Hips = Find("Hips"); Spine = Find("Spine"); Spine2 = Find("Spine2"); Head = Find("Head");
            UpLegL = Find("LeftUpLeg"); LegL = Find("LeftLeg"); FootL = Find("LeftFoot");
            UpLegR = Find("RightUpLeg"); LegR = Find("RightLeg"); FootR = Find("RightFoot");
            ArmL = Find("LeftArm"); ForeArmL = Find("LeftForeArm"); HandL = Find("LeftHand");
            ArmR = Find("RightArm"); ForeArmR = Find("RightForeArm"); HandR = Find("RightHand");

            _bones = new[] { Hips, Spine, Spine2, Head, UpLegL, LegL, FootL, UpLegR, LegR, FootR,
                             ArmL, ForeArmL, ArmR, ForeArmR };
            _rest = new Quaternion[_bones.Length];
            for (int i = 0; i < _bones.Length; i++) _rest[i] = _bones[i].localRotation;
            _spine2RestScale = Spine2.localScale;

            _upperLenL = Vector3.Distance(ArmL.position, ForeArmL.position);
            _foreLenL = Vector3.Distance(ForeArmL.position, HandL.position);
            _upperLenR = Vector3.Distance(ArmR.position, ForeArmR.position);
            _foreLenR = Vector3.Distance(ForeArmR.position, HandR.position);
        }

        /// <summary>True for the bones <see cref="Pose"/> writes every call (everything else keeps whatever it was last given).</summary>
        public bool IsPoseDriven(Transform t) => System.Array.IndexOf(_bones, t) >= 0;

        private Transform Find(string name)
        {
            foreach (var t in Root.GetComponentsInChildren<Transform>(true))
                if (t.name == "mixamorig:" + name || t.name == name) return t;
            return null;
        }

        /// <summary>Instantiates the model under <paramref name="axes"/>, scaled to
        /// <see cref="TargetHeight"/>, feet at y = 0, facing +Z. Null if the resource is missing.</summary>
        public static MaxModelRig Attach(Transform axes)
        {
            var prefab = Resources.Load<GameObject>(ResourcePath);
            if (prefab == null) return null;

            var wrapper = new GameObject("MaxModel").transform;
            wrapper.SetParent(axes, false);
            var go = Object.Instantiate(prefab, wrapper, false);
            go.name = "Max_rigged";

            var skin = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var animator = go.GetComponent<Animator>();
            if (skin == null) return null;
            ApplyMaterial(skin);
            skin.updateWhenOffscreen = true;   // bounds must follow the pose; the body is one draw call anyway

            // Face +Z: the character's right side must sit at +X.
            var rUp = FindIn(go.transform, "RightUpLeg");
            var lUp = FindIn(go.transform, "LeftUpLeg");
            if (rUp != null && lUp != null &&
                axes.InverseTransformPoint(rUp.position).x < axes.InverseTransformPoint(lUp.position).x)
                wrapper.localRotation = Quaternion.Euler(0f, 180f, 0f);

            Bounds b = skin.bounds;
            float h = Mathf.Max(0.01f, b.size.y);
            wrapper.localScale = Vector3.one * (TargetHeight / h);
            b = skin.bounds;
            wrapper.localPosition = new Vector3(0f, -b.min.y, 0f);   // feet on y = 0
            b = skin.bounds;

            return new MaxModelRig(axes, wrapper, skin, animator, b.size.y);
        }

        /// <summary>The FBX's embedded PNGs are not picked up by Unity's importer, so they live beside it
        /// (Models/Max/Textures) and are wired onto the MaxToon material here (MV-1611).</summary>
        private static void ApplyMaterial(SkinnedMeshRenderer skin)
        {
            var baseMap = Resources.Load<Texture2D>("Models/Max/Textures/Max_baseColor");
            var normal = Resources.Load<Texture2D>("Models/Max/Textures/Max_normal");
            var m = MaxToon.CreateMaterial(baseMap, normal);
            if (m != null) skin.sharedMaterial = m;
        }

        private static Transform FindIn(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == "mixamorig:" + name) return t;
            return null;
        }

        /// <summary>Drives every bone from its rest pose. <paramref name="dt"/> &lt; 0 snaps the smoothed
        /// yaw state (first frame, tests).</summary>
        public void Pose(in Inputs i, float dt)
        {
            SolveYaw(i.MoveYaw, i.AimYaw, i.Aiming, i.Moving, out float hipsYaw, out float twist);
            float axesYaw = _axes.eulerAngles.y;
            float hipsLocal = Mathf.DeltaAngle(axesYaw, hipsYaw);
            if (dt < 0f || !_seeded) { _hipsYawLocal = hipsLocal; _spineTwist = twist; _seeded = true; }
            else
            {
                float k = 1f - Mathf.Exp(-12f * dt);
                _hipsYawLocal = Mathf.LerpAngle(_hipsYawLocal, hipsLocal, k);
                _spineTwist = Mathf.Lerp(_spineTwist, twist, k);
            }

            for (int n = 0; n < _bones.Length; n++) _bones[n].localRotation = _rest[n];

            Gait g = SolveGait(i.GaitPhase01, i.Speed01);
            float roll = -Mathf.Sin(i.GaitPhase01 * Mathf.PI * 2f) * 1.2f * i.Speed01;

            Turn(Hips, 0, Quaternion.Euler(0f, _hipsYawLocal, roll));
            Turn(Spine, 1, Quaternion.Euler(0f, _spineTwist * 0.5f, 0f));
            Turn(Spine2, 2, Quaternion.Euler(0f, _spineTwist * 0.5f, 0f));
            Turn(Head, 3, Quaternion.Euler(i.HeadPitch, i.HeadYaw, 0f));

            Turn(UpLegL, 4, Quaternion.Euler(g.UpLegL, 0f, 0f));
            Turn(LegL, 5, Quaternion.Euler(g.KneeL, 0f, 0f));
            Turn(FootL, 6, Quaternion.Euler(g.FootL, 0f, 0f));
            Turn(UpLegR, 7, Quaternion.Euler(g.UpLegR, 0f, 0f));
            Turn(LegR, 8, Quaternion.Euler(g.KneeR, 0f, 0f));
            Turn(FootR, 9, Quaternion.Euler(g.FootR, 0f, 0f));

            // idle breathing: a slow scale on Spine2, fading out while moving or aiming
            float breath = Mathf.Sin(i.Time * BreathHz * Mathf.PI * 2f) * BreathAmount * (1f - i.Speed01) * (1f - i.Aim01);
            Spine2.localScale = _spine2RestScale * (1f + breath);

            Reach(ArmL, 10, ForeArmL, 11, HandL, _upperLenL, _foreLenL, i.HandTargetL, -1f);
            Reach(ArmR, 12, ForeArmR, 13, HandR, _upperLenR, _foreLenR, i.HandTargetR, 1f);

            // MV-1611: hair sway inputs. The eyebrow line sits a fixed fraction of Max's height above the Head
            // bone; the tips are the top of the (pose-following) skinned bounds.
            float yaw = i.MoveYaw * Mathf.Deg2Rad;
            Vector3 trail = i.Moving ? new Vector3(-Mathf.Sin(yaw), 0f, -Mathf.Cos(yaw)) : Vector3.zero;
            MaxToon.SetGlobals(Head.position.y + 0.055f * Height, Skin.bounds.max.y,
                               new Vector3(0.96f, 0f, 0.29f), trail, i.Moving ? i.Speed01 : 0f);
        }

        /// <summary>Applies <paramref name="local"/> (authored in the rig's axes) on top of the bone's rest.</summary>
        private void Turn(Transform bone, int index, Quaternion local)
        {
            Quaternion axes = _axes.rotation;
            Quaternion worldDelta = axes * local * Quaternion.Inverse(axes);
            bone.rotation = worldDelta * (bone.parent.rotation * _rest[index]);
        }

        private void Reach(Transform upper, int ui, Transform fore, int fi, Transform hand,
                           float upperLen, float foreLen, Vector3 target, float side)
        {
            Vector3 s = upper.position;
            Vector3 pole = _axes.TransformDirection(new Vector3(side * 0.6f, -0.3f, -1f));
            Vector3 elbow = TwoBoneElbow(s, upperLen, foreLen, target, pole);
            upper.rotation = Quaternion.FromToRotation(fore.position - s, elbow - s) * upper.rotation;
            Vector3 clamped = elbow + (target - elbow).normalized * foreLen;
            fore.rotation = Quaternion.FromToRotation(hand.position - fore.position, clamped - fore.position) * fore.rotation;
        }

        public void Destroy()
        {
            if (Root != null) Object.Destroy(Root.gameObject);
        }
    }
}
