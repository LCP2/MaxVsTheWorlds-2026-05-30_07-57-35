using UnityEngine;
using MaxWorlds.Weapons;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// MV-1643: Max's visual is the signed-off Max_v3 package, imported unchanged
    /// (<c>Resources/Models/Max/Max.prefab</c>). <see cref="MaxLocomotion3"/> and <see cref="MaxGunGrip"/>
    /// (both on the prefab root) drive the legs, the upper-body twist and the hands. This class only
    /// instantiates the prefab, swaps the gun prefab the grip holds, and finds the bones the sockets
    /// ride on. It never writes a bone, a scale or a material.
    /// </summary>
    public sealed class MaxModelRig
    {
        public const string ResourcePath = "Models/Max/Max";
        public const string GunResourceFolder = "Models/Max/Guns/";

        public readonly GameObject Instance;
        public readonly MaxLocomotion3 Locomotion;
        public readonly MaxGunGrip Grip;
        /// <summary>The held gun's visual muzzle: gun.position + gun.forward * 0.4 (MV-1643). Null with no gun.</summary>
        public Transform GunMuzzle { get; private set; }
        private GameObject _gun;
        private WeaponCatalog.PrimaryKind? _gunKind;

        public Transform Hips { get; private set; }
        public Transform Spine2 { get; private set; }
        public Transform HandR { get; private set; }

        private MaxModelRig(GameObject instance)
        {
            Instance = instance;
            Locomotion = instance.GetComponent<MaxLocomotion3>();
            Grip = instance.GetComponent<MaxGunGrip>();
            // the reel's default gun ships as a child of the prefab; the active primary replaces it
            if (Grip != null && Grip.gun != null) Dispose(Grip.gun.gameObject);
            else foreach (var t in instance.GetComponentsInChildren<Transform>(true))
                if (t != instance.transform && t.name.StartsWith("Gun_W1_RCDA")) { Dispose(t.gameObject); break; }
            Hips = Find("Hips"); Spine2 = Find("Spine2"); HandR = Find("RightHand");
        }

        public static string GunPrefabName(WeaponCatalog.PrimaryKind k)
        {
            switch (k)
            {
                case WeaponCatalog.PrimaryKind.Lppe: return "Gun_W2_PulseEmitter";
                case WeaponCatalog.PrimaryKind.Ricochet: return "Gun_W3_Ricochet";
                case WeaponCatalog.PrimaryKind.Undertow: return "Gun_W4_Undertow";
                case WeaponCatalog.PrimaryKind.LightMissile: return "Gun_W5_LightMissile";
                default: return "Gun_W1_RCDA";
            }
        }

        /// <summary>Holds the gun for <paramref name="kind"/> (instantiated from Guns/, assigned to MaxGunGrip.gun).
        /// Returns true when the gun changed.</summary>
        public bool SetGun(WeaponCatalog.PrimaryKind kind)
        {
            if (Grip == null || (_gun != null && _gunKind == kind)) return false;
            var prefab = Resources.Load<GameObject>(GunResourceFolder + GunPrefabName(kind));
            if (prefab == null) return false;
            if (_gun != null) Dispose(_gun);
            _gun = Object.Instantiate(prefab, Instance.transform, false);
            _gun.name = prefab.name;
            _gunKind = kind;
            Grip.gun = _gun.transform;
            var m = new GameObject(MaxSockets.MuzzleName).transform;
            m.SetParent(_gun.transform, false);
            m.localPosition = new Vector3(0f, 0f, 0.4f);
            GunMuzzle = m;
            return true;
        }

        private static void Dispose(Object o)
        {
            if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o);   // edit-mode tests
        }

        public GameObject Gun => _gun;

        /// <summary>SetGun, then true when a gun is held (so the caller can hide the mounted models).</summary>
        public bool SetGunAndReport(WeaponCatalog.PrimaryKind kind) { SetGun(kind); return _gun != null; }

        private Transform Find(string name)
        {
            foreach (var t in Instance.GetComponentsInChildren<Transform>(true))
                if (t.name == "mixamorig:" + name || t.name == name) return t;
            return null;
        }

        /// <summary>Instantiates Max.prefab under <paramref name="axes"/> (feet at y = 0). Null if missing.</summary>
        public static MaxModelRig Attach(Transform axes)
        {
            var prefab = Resources.Load<GameObject>(ResourcePath);
            if (prefab == null) return null;
            var go = Object.Instantiate(prefab, axes, false);
            go.name = "Max";
            return new MaxModelRig(go);
        }

        public void Destroy()
        {
            if (Instance != null) Object.Destroy(Instance);
        }
    }
}
