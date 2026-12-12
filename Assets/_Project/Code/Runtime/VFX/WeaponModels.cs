using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Weapons;

namespace MaxWorlds.VFX
{
    /// <summary>Which of Max's mount points a weapon model hangs from.</summary>
    public enum WeaponMount { Primary, Secondary, Hip }

    /// <summary>
    /// MV-1612: one row of the weapon model table - the Meshy model for a weapon, where it mounts, how big it
    /// is and where its muzzle is. Every FBX imports with the same shape: the barrel along +X, up along +Y,
    /// about <see cref="WeaponModelCatalog.ModelUnit"/> long, centred on the origin ("model units").
    /// </summary>
    public readonly struct WeaponModelEntry
    {
        public readonly string Name;
        public readonly WeaponMount Mount;
        /// <summary>Longest world dimension the model is scaled to, metres.</summary>
        public readonly float Length;
        /// <summary>Accepted range of the mounted model's longest world dimension, metres.</summary>
        public readonly float MinLength, MaxLength;
        /// <summary>The barrel tip in model units.</summary>
        public readonly Vector3 Muzzle;
        /// <summary>Rotation that turns the model's +X (barrel) onto the socket's +Z (forward).</summary>
        public readonly Vector3 Euler;

        public WeaponModelEntry(string name, WeaponMount mount, float length, float min, float max,
                                Vector3 muzzle, Vector3 euler)
        {
            Name = name; Mount = mount; Length = length; MinLength = min; MaxLength = max;
            Muzzle = muzzle; Euler = euler;
        }

        public float Scale => Length / WeaponModelCatalog.ModelUnit;
    }

    /// <summary>
    /// MV-1612: the weapon model table and the code that builds a mounted model (toon material from the
    /// model's base colour + normal map, muzzle child at the barrel tip, placement that lands the muzzle on a
    /// requested point). The Meshy FBXs live in <c>Resources/Models/Weapons/&lt;Name&gt;/</c>.
    /// </summary>
    public static class WeaponModelCatalog
    {
        /// <summary>Longest dimension of every imported FBX, in its own units (measured in Unity).</summary>
        public const float ModelUnit = 1.9f;

        private static readonly Vector3 Fwd = new Vector3(0f, -90f, 0f);   // +X -> +Z

        public static readonly WeaponModelEntry Rcda = new WeaponModelEntry("W1_RCDA", WeaponMount.Primary, 0.52f, 0.45f, 0.60f, new Vector3(0.95f, 0.13f, -0.08f), Fwd);
        public static readonly WeaponModelEntry WaterBomb = new WeaponModelEntry("W1_WaterBomb", WeaponMount.Secondary, 0.42f, 0.30f, 0.60f, new Vector3(0.95f, 0.13f, 0.02f), new Vector3(-35f, -90f, 0f));
        public static readonly WeaponModelEntry PulseEmitter = new WeaponModelEntry("W2_PulseEmitter", WeaponMount.Primary, 0.52f, 0.45f, 0.60f, new Vector3(0.95f, 0.19f, -0.02f), Fwd);
        public static readonly WeaponModelEntry ShoulderRack = new WeaponModelEntry("ShoulderRack", WeaponMount.Secondary, 0.35f, 0.30f, 0.40f, new Vector3(0.95f, 0.26f, 0f), new Vector3(0f, -105f, 0f));
        public static readonly WeaponModelEntry Ricochet = new WeaponModelEntry("W3_Ricochet", WeaponMount.Primary, 0.52f, 0.45f, 0.60f, new Vector3(0.95f, 0.13f, 0f), Fwd);
        public static readonly WeaponModelEntry Undertow = new WeaponModelEntry("W4_Undertow", WeaponMount.Primary, 0.55f, 0.45f, 0.60f, new Vector3(0.95f, 0.03f, -0.09f), Fwd);
        public static readonly WeaponModelEntry LightMissile = new WeaponModelEntry("W5_LightMissile", WeaponMount.Primary, 0.55f, 0.45f, 0.60f, new Vector3(0.95f, 0.25f, 0f), Fwd);
        public static readonly WeaponModelEntry Orbitals = new WeaponModelEntry("W5_Orbitals", WeaponMount.Secondary, 0.40f, 0.35f, 0.45f, Vector3.zero, new Vector3(0f, 90f, 0f));
        /// <summary>The canister's barrel axis is local Y (+X -> +Y), so it stands upright in the hand.</summary>
        public static readonly WeaponModelEntry ZeroPoint = new WeaponModelEntry("ZeroPoint", WeaponMount.Primary, 0.60f, 0.55f, 0.65f, new Vector3(0.95f, 0f, 0f), new Vector3(0f, 0f, 90f));

        public static readonly WeaponModelEntry[] All =
        {
            Rcda, WaterBomb, PulseEmitter, ShoulderRack, Ricochet, Undertow, LightMissile, Orbitals, ZeroPoint,
        };

        public static WeaponModelEntry ForPrimary(WeaponCatalog.PrimaryKind kind)
        {
            switch (kind)
            {
                case WeaponCatalog.PrimaryKind.Lppe: return PulseEmitter;
                case WeaponCatalog.PrimaryKind.Ricochet: return Ricochet;
                case WeaponCatalog.PrimaryKind.Undertow: return Undertow;
                case WeaponCatalog.PrimaryKind.LightMissile: return LightMissile;
                default: return Rcda;
            }
        }

        public const string MuzzleName = MaxSockets.MuzzleName;

        private static readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>();

        private static Material MaterialFor(string name)
        {
            if (Materials.TryGetValue(name, out Material cached) && cached != null) return cached;
            string path = "Models/Weapons/" + name + "/" + name;
            var baseMap = Resources.Load<Texture2D>(path);
            var normal = Resources.Load<Texture2D>(path + "_normal");
            Material m = MaxToon.CreateMaterial(baseMap, normal);
            if (m == null)
            {
                Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Sprites/Default");
                m = new Material(s);
                if (baseMap != null) m.mainTexture = baseMap;
            }
            m.name = name + "_Toon";
            Materials[name] = m;
            return m;
        }

        /// <summary>Builds the model for <paramref name="e"/> under <paramref name="parent"/>, with its muzzle
        /// child, placed so the muzzle sits at <paramref name="muzzleLocal"/> (in <paramref name="parent"/>'s
        /// space) and rotated by <paramref name="extraEuler"/> on top of the entry's own rotation.
        /// Returns null if the FBX is missing.</summary>
        public static Transform Mount(in WeaponModelEntry e, Transform parent, Vector3 muzzleLocal, Vector3 extraEuler = default)
        {
            var fbx = Resources.Load<GameObject>("Models/Weapons/" + e.Name + "/" + e.Name);
            if (fbx == null || parent == null) return null;

            var root = new GameObject("Weapon_" + e.Name).transform;
            root.SetParent(parent, false);
            float s = e.Scale;
            root.localScale = Vector3.one * s;
            Quaternion rot = Quaternion.Euler(extraEuler) * Quaternion.Euler(e.Euler);
            root.localRotation = rot;
            root.localPosition = muzzleLocal - rot * (e.Muzzle * s);

            var visual = Object.Instantiate(fbx, root, false);
            visual.name = "Model";
            Material mat = MaterialFor(e.Name);
            foreach (var r in visual.GetComponentsInChildren<Renderer>(true))
            {
                var mats = new Material[Mathf.Max(1, r.sharedMaterials.Length)];
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                r.sharedMaterials = mats;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            var muzzle = new GameObject(MuzzleName).transform;
            muzzle.SetParent(root, false);
            muzzle.localPosition = e.Muzzle;
            return root;
        }

        /// <summary>The muzzle child of a mounted model.</summary>
        public static Transform MuzzleOf(Transform mounted) => mounted != null ? mounted.Find(MuzzleName) : null;

        /// <summary>World-scale length of the model's longest dimension: its mesh bounds measured along its own
        /// axes (so how the hand tilts it does not change the number) at its live scale.</summary>
        public static float WorldLength(Transform mounted)
        {
            if (mounted == null) return 0f;
            bool any = false; Bounds b = default;
            foreach (var mf in mounted.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = mb.center + Vector3.Scale(mb.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 w = Vector3.Scale(mounted.InverseTransformPoint(mf.transform.TransformPoint(c)), mounted.lossyScale);
                    if (!any) { b = new Bounds(w, Vector3.zero); any = true; } else b.Encapsulate(w);
                }
            }
            return any ? Mathf.Max(b.size.x, b.size.y, b.size.z) : 0f;
        }
    }
}
