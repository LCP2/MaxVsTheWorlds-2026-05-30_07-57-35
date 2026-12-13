using UnityEngine;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// MV-1608: Max's body is the Meshy-generated, Mixamo-skeleton model
    /// (<c>Resources/Models/Max/Max_rigged</c>), driven entirely from code: no clips, no Animator
    /// Controller. <see cref="MaxRig"/> keeps every gameplay hook (aim, recoil, lean, wave, hit flash)
    /// and hands this class the numbers; this class owns the bones.
    ///
    /// MV-1620: the legs, arms, hips and breathing come from motion-captured clips (<see cref="MaxLocomotion"/>
    /// writes the whole skeleton each frame). This class keeps only the spine yaw toward the aim and the head
    /// look, composed on top of the pose it finds. Rotations are authored in the rig's own axes (+Z forward,
    /// +X right, +Y up), not the bones' local axes, because Mixamo-style rest rotations are not axis-aligned.
    /// </summary>
    public sealed class MaxModelRig
    {
        public const string ResourcePath = "Models/Max/Max_rigged";

        /// <summary>The legacy code-built Max stood 1.955 m to the top of his hair (measured on
        /// <c>MaxBody.Build</c>'s body renderers, feet at y = 0, MV-1608). The model is scaled to match.</summary>
        public const float TargetHeight = 1.955f;

        /// <summary>The upper body may twist this far from the hips toward the aim; beyond it the hips turn.</summary>
        public const float MaxSpineTwist = 60f;

        /// <summary>MV-1616: stride length = 2 x leg length x this, so a planted foot slides back exactly as
        /// fast as the ground goes by.</summary>
        public const float StrideFactor = 0.6f;

        // ---------------------------------------------------------------- pure pose maths

        /// <summary>Metres of ground covered by one full left+right stride for a leg of this reach.</summary>
        public static float StrideLength(float legReach) => 2f * legReach * StrideFactor;

        /// <summary>Gait cycles per second that keep the planted foot still against the ground.</summary>
        public static float StrideFrequency(float speed, float legReach) =>
            legReach > 0.01f ? speed / StrideLength(legReach) : 0f;

        // ---------------------------------------------------------------- the model

        public struct Inputs
        {
            public float Speed01;
            public float MoveYaw;
            public float AimYaw;
            public bool Moving;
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
        private float _spineTwist;
        private bool _seeded;

        /// <summary>MV-1620: true once <see cref="MaxLocomotion"/> writes the whole skeleton every frame. Then
        /// <see cref="Pose"/> composes on top of that pose; otherwise it restores its bones to rest first so
        /// nothing accumulates.</summary>
        public bool PoseFromClips { get; set; }

        /// <summary>MV-1616: hip joint to ankle distance, metres (the leg the gait is planted on).</summary>
        public float LegReach { get; private set; }

        private MaxModelRig(Transform axes, Transform root, SkinnedMeshRenderer skin, Animator animator, float height)
        {
            _axes = axes; Root = root; Skin = skin; Animator = animator; Height = height;

            Hips = Find("Hips"); Spine = Find("Spine"); Spine2 = Find("Spine2"); Head = Find("Head");
            UpLegL = Find("LeftUpLeg"); LegL = Find("LeftLeg"); FootL = Find("LeftFoot");
            UpLegR = Find("RightUpLeg"); LegR = Find("RightLeg"); FootR = Find("RightFoot");
            ArmL = Find("LeftArm"); ForeArmL = Find("LeftForeArm"); HandL = Find("LeftHand");
            ArmR = Find("RightArm"); ForeArmR = Find("RightForeArm"); HandR = Find("RightHand");

            _bones = new[] { Spine, Spine2, Head };   // the only bones Pose writes
            _rest = new Quaternion[_bones.Length];
            for (int i = 0; i < _bones.Length; i++) _rest[i] = _bones[i].localRotation;
            LegReach = Vector3.Distance(axes.InverseTransformPoint(UpLegL.position), axes.InverseTransformPoint(FootL.position));
        }

        /// <summary>True for the bones <see cref="Pose"/> writes every call (everything else keeps whatever it was last given).</summary>
        public bool IsPoseDriven(Transform t) => PoseFromClips || System.Array.IndexOf(_bones, t) >= 0;

        /// <summary>MV-1621: the locomotion/gesture clips are Generic and their paths start at mixamorig:Hips
        /// (Max_locomotion has no SmartRigArmature parent), so they animate a copy of Max_locomotion's own
        /// skeleton. Pairs every live bone with the copy bone of the same name (live-only nodes are skipped).</summary>
        public static void MapBones(Transform live, Transform copy, out Transform[] liveBones, out Transform[] copyBones)
        {
            var byName = new System.Collections.Generic.Dictionary<string, Transform>();
            foreach (var t in copy.GetComponentsInChildren<Transform>(true)) byName[t.name] = t;
            var l = new System.Collections.Generic.List<Transform>(); var c = new System.Collections.Generic.List<Transform>();
            foreach (var t in live.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("mixamorig:") && byName.TryGetValue(t.name, out var m)) { l.Add(t); c.Add(m); }
            liveBones = l.ToArray(); copyBones = c.ToArray();
        }

        public const string ClipsPrefabResource = "Models/Max/Max_locomotion";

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

            Measure(skin, axes, out float minY, out float maxY);
            float total = Mathf.Max(0.01f, maxY - minY);
            if (!Measure(skin, axes, out minY, out maxY, fitLocalBounds: true)) maxY = minY + total;
            // Scale from the renderer's own bounds, as before MV-1616 (they read a few percent taller than the
            // mesh because the root bone is tilted, and the height contract is stated against them).
            float reported = Mathf.Max(0.01f, skin.bounds.size.y);
            float scale = TargetHeight / reported;
            wrapper.localScale = Vector3.one * scale;
            wrapper.localPosition = new Vector3(0f, -minY * scale, 0f);   // feet on y = 0

            return new MaxModelRig(axes, wrapper, skin, animator, reported * scale);
        }

        /// <summary>The posed mesh's lowest and highest point in <paramref name="axes"/> space (a CPU bake), or
        /// the renderer's bounds if the mesh cannot be baked. With <paramref name="fitLocalBounds"/> the
        /// skinned renderer's local bounds are refit to the baked mesh.</summary>
        private static bool Measure(SkinnedMeshRenderer skin, Transform axes, out float minY, out float maxY, bool fitLocalBounds = false)
        {
            var baked = new Mesh();
            try
            {
                skin.BakeMesh(baked, false);
                Vector3[] v = baked.vertices;
                if (v.Length > 0)
                {
                    minY = float.MaxValue; maxY = float.MinValue;
                    Transform rb = skin.rootBone != null ? skin.rootBone : skin.transform;
                    var lb = new Bounds(rb.InverseTransformPoint(skin.transform.TransformPoint(v[0])), Vector3.zero);
                    for (int i = 0; i < v.Length; i++)
                    {
                        Vector3 w = skin.transform.TransformPoint(v[i]);
                        float y = axes.InverseTransformPoint(w).y;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                        if (fitLocalBounds) lb.Encapsulate(rb.InverseTransformPoint(w));
                    }
                    if (fitLocalBounds)
                    {
                        skin.localBounds = lb;
                    }
                    return true;
                }
            }
            catch (System.Exception) { /* fall through to the renderer's bounds */ }
            finally { Object.DestroyImmediate(baked); }

            Bounds b = skin.bounds;
            minY = axes.InverseTransformPoint(b.min).y;
            maxY = axes.InverseTransformPoint(b.max).y;
            return false;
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

        /// <summary>MV-1620: spine yaw toward the aim (Spine and Spine2 share it, at most
        /// <see cref="MaxSpineTwist"/>) and the head look, composed on top of the clip pose already on the
        /// bones. <paramref name="dt"/> &lt; 0 snaps the smoothed twist (first frame, tests).</summary>
        public void Pose(in Inputs i, float dt)
        {
            float twist = Mathf.Clamp(Mathf.DeltaAngle(_axes.eulerAngles.y, i.AimYaw), -MaxSpineTwist, MaxSpineTwist);
            if (dt < 0f || !_seeded) { _spineTwist = twist; _seeded = true; }
            else _spineTwist = Mathf.Lerp(_spineTwist, twist, 1f - Mathf.Exp(-12f * dt));

            if (!PoseFromClips)
                for (int n = 0; n < _bones.Length; n++) _bones[n].localRotation = _rest[n];

            Turn(Spine, Quaternion.Euler(0f, _spineTwist * 0.5f, 0f));
            Turn(Spine2, Quaternion.Euler(0f, _spineTwist * 0.5f, 0f));
            Turn(Head, Quaternion.Euler(i.HeadPitch, i.HeadYaw, 0f));

            // MV-1611: hair sway inputs. The eyebrow line sits a fixed fraction of Max's height above the Head
            // bone; the tips are the top of the (pose-following) skinned bounds.
            float yaw = i.MoveYaw * Mathf.Deg2Rad;
            Vector3 trail = i.Moving ? new Vector3(-Mathf.Sin(yaw), 0f, -Mathf.Cos(yaw)) : Vector3.zero;
            MaxToon.SetGlobals(Head.position.y + 0.055f * Height, Skin.bounds.max.y,
                               new Vector3(0.96f, 0f, 0.29f), trail, i.Moving ? i.Speed01 : 0f);
        }

        /// <summary>Applies <paramref name="local"/> (authored in the rig's axes) on top of the bone's current pose.</summary>
        private void Turn(Transform bone, Quaternion local)
        {
            Quaternion axes = _axes.rotation;
            bone.rotation = axes * local * Quaternion.Inverse(axes) * bone.rotation;
        }

        public void Destroy()
        {
            if (Root != null) Object.Destroy(Root.gameObject);
        }
    }
}
