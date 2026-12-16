using NUnit.Framework;
using UnityEngine;
using MaxWorlds.VFX;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1643 (the one new test): the in-game Max is the Max_v3 prefab with MaxLocomotion3 and MaxGunGrip on it,
    /// and MaxLocomotion3 matches stride to the real ground speed and picks the backward clip when he moves
    /// against his aim.
    /// </summary>
    public sealed class MV1643MaxV3Tests
    {
        [Test]
        public void MaxPrefabHasV3ScriptsAndStrideMatchesRealSpeed()
        {
            var axes = new GameObject("Axes").transform;
            try
            {
                var rig = MaxModelRig.Attach(axes);
                Assert.That(rig, Is.Not.Null, "Max.prefab did not load");
                Assert.That(rig.Locomotion, Is.Not.Null, "Max.prefab has no MaxLocomotion3");
                Assert.That(rig.Grip, Is.Not.Null, "Max.prefab has no MaxGunGrip");
                var anim = rig.Instance.GetComponentInChildren<Animator>(true);
                Assert.That(anim, Is.Not.Null);

                typeof(MaxLocomotion3).GetMethod("Awake", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(rig.Locomotion, null);   // edit mode does not run Awake on Instantiate
                rig.Locomotion.Tick(new Vector3(2.42f, 0f, 0f), new Vector3(1f, 0f, 0f), 0.02f);
                Assert.That(anim.speed, Is.EqualTo(2.42f / 2.35f).Within(0.02f), "Animator speed is not speed / native stride speed");
                Assert.That(rig.Locomotion.Backward, Is.False);

                rig.Locomotion.Tick(new Vector3(-2.42f, 0f, 0f), new Vector3(1f, 0f, 0f), 0.02f);
                Assert.That(rig.Locomotion.Backward, Is.True);
            }
            finally { Object.DestroyImmediate(axes.gameObject); }
        }
    }
}
