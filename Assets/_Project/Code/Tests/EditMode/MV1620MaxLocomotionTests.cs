using NUnit.Framework;
using UnityEngine;
using MaxWorlds.VFX;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1620 (the one new test): Max's locomotion is the motion-captured clips, picked from his velocity in
    /// the aim frame. Tier 2: the weights read are the ones the PlayableGraph's mixer resolved after
    /// <see cref="MaxLocomotion.Update"/>, and the leg bones are read after <see cref="MaxModelRig.Pose"/>.
    ///
    /// Fail-first: this file does not compile on the base commit (MaxLocomotion missing).
    /// </summary>
    public sealed class MV1620MaxLocomotionTests
    {
        private const float MaxSpeed = 2.42f;   // PlayerController's authored walk speed, m/s

        [Test]
        public void VelocityInTheAimFramePicksTheClipAndTheModelRigWritesNoLegBone()
        {
            var axes = new GameObject("MV1620-axes").transform;
            try
            {
                MaxModelRig rig = MaxModelRig.Attach(axes);
                Assert.That(rig, Is.Not.Null, "Resources/Models/Max/Max_rigged did not load.");
                MaxLocomotion loco = MaxLocomotion.Create(rig, MaxSpeed);
                Assert.That(loco.IsValid, Is.True, "Resources/Models/Max/Max_locomotion did not give all six clips.");
                float v = 0.5f * MaxSpeed;

                var cases = new (string name, Vector3 vel, MaxLocomotion.Slot expect)[]
                {
                    ("forward", new Vector3(0f, 0f, v), MaxLocomotion.Slot.WalkForward),
                    ("backward", new Vector3(0f, 0f, -v), MaxLocomotion.Slot.Backward),
                    ("left", new Vector3(-v, 0f, 0f), MaxLocomotion.Slot.Left),
                    ("right", new Vector3(v, 0f, 0f), MaxLocomotion.Slot.Right),
                    ("zero", Vector3.zero, MaxLocomotion.Slot.Idle),
                };
                foreach (var c in cases)
                {
                    loco.Update(c.vel, -1f);
                    Assert.That(loco.Dominant(), Is.EqualTo(c.expect), c.name);
                    Assert.That(loco.InputWeight(c.expect), Is.GreaterThan(0.8f), c.name + " weight");
                }

                // MaxModelRig.Pose writes no leg bone: park each on a sentinel and pose
                Transform[] legs = { rig.UpLegL, rig.LegL, rig.FootL, rig.UpLegR, rig.LegR, rig.FootR };
                var sentinel = Quaternion.Euler(33f, 21f, 12f);
                foreach (var t in legs) t.localRotation = sentinel;
                rig.Pose(new MaxModelRig.Inputs { Speed01 = 1f, Moving = true, MoveYaw = 30f, AimYaw = 50f }, 0.016f);
                foreach (var t in legs)
                    Assert.That(Quaternion.Angle(t.localRotation, sentinel), Is.LessThan(0.01f), t.name + " was rotated by Pose");
                loco.Destroy();
            }
            finally { Object.DestroyImmediate(axes.gameObject); }
        }
    }
}
