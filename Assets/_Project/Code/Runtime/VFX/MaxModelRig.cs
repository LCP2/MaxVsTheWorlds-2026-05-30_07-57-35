using UnityEngine;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// MV-1623: Max's visual is the signed-off Max_v2 package, imported unchanged
    /// (<c>Resources/Models/Max/Max.prefab</c>). The Animator on its SmartRigArmature child plays
    /// Max.controller; <see cref="MaxAnimatorDriver"/> (the exact file from the reel) feeds it.
    /// This class only instantiates the prefab and finds the bones the weapon sockets ride on. It never
    /// writes a bone, a scale or a material (the 1.3x size is baked into the prefab).
    /// </summary>
    public sealed class MaxModelRig
    {
        public const string ResourcePath = "Models/Max/Max";

        public readonly GameObject Instance;
        public readonly MaxAnimatorDriver Driver;

        public Transform Hips { get; private set; }
        public Transform Spine2 { get; private set; }
        public Transform HandR { get; private set; }

        private MaxModelRig(GameObject instance)
        {
            Instance = instance;
            Driver = instance.AddComponent<MaxAnimatorDriver>();
            Hips = Find("Hips"); Spine2 = Find("Spine2"); HandR = Find("RightHand");
        }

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
