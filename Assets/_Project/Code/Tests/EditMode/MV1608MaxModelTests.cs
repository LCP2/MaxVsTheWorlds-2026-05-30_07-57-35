using NUnit.Framework;
using UnityEngine;
using MaxWorlds.VFX;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1608 (the one new test): Max is the Meshy-generated rigged model, driven from code. Tier 2: every
    /// assertion reads a value the engine resolved (an imported humanoid avatar, a skinned-mesh bounds, a
    /// bone's local rotation after the pose, a bone's world yaw), none an authored constant.
    ///
    /// Fail-first on 568f1c6: this file does not compile there (MaxModelRig missing).
    /// </summary>
    public sealed class MV1608MaxModelTests
    {
        /// <summary>The legacy code-built Max, measured on MaxBody.Build's body renderers with feet at
        /// y = 0 on 568f1c6 (MV-1608): 1.955 m to the top of his hair.</summary>
        private const float LegacyHeight = 1.955f;

        private static float YawOf(Quaternion delta)
        {
            Vector3 f = delta * Vector3.forward;
            return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }

        [Test]
        public void MaxIsTheRiggedModelAtHisOldHeightAndTheBonesFollowTheGaitAndTheAim()
        {
            var axes = new GameObject("MV1608-axes").transform;
            try
            {
                MaxModelRig rig = MaxModelRig.Attach(axes);
                Assert.That(rig, Is.Not.Null, "Resources/Models/Max/Max_rigged did not load.");

                // imported rig: a skinned mesh, a Humanoid avatar, a RightHand bone
                Assert.That(rig.Skin.sharedMesh, Is.Not.Null);
                Assert.That(rig.Animator.avatar, Is.Not.Null);
                Assert.That(rig.Animator.avatar.isHuman, Is.True, "Max_rigged did not import as Humanoid.");
                Assert.That(rig.Animator.GetBoneTransform(HumanBodyBones.RightHand), Is.Not.Null);

                // today's height, +/- 5%
                Assert.That(rig.Skin.bounds.size.y, Is.EqualTo(LegacyHeight).Within(LegacyHeight * 0.05f));

                Vector3 restHandL = rig.HandL.position, restHandR = rig.HandR.position;
                Quaternion restHips = rig.Hips.rotation, restSpine2 = rig.Spine2.rotation;

                // gait phase 0.25 vs 0.75: the left thigh swings to opposite extremes
                var inp = new MaxModelRig.Inputs { Speed01 = 1f, HandTargetL = restHandL, HandTargetR = restHandR };
                inp.GaitPhase01 = 0.25f;
                rig.Pose(inp, -1f);
                Quaternion a = rig.UpLegL.localRotation;
                inp.GaitPhase01 = 0.75f;
                rig.Pose(inp, -1f);
                Quaternion b = rig.UpLegL.localRotation;
                Assert.That(Quaternion.Angle(a, b), Is.GreaterThanOrEqualTo(20f));

                // aim 45 degrees right of the move direction: the upper body is 45 off the hips
                inp = new MaxModelRig.Inputs
                {
                    Speed01 = 1f, Aiming = true, Moving = true, MoveYaw = 0f, AimYaw = 45f,
                    HandTargetL = restHandL, HandTargetR = restHandR,
                };
                rig.Pose(inp, -1f);
                float hipsYaw = YawOf(rig.Hips.rotation * Quaternion.Inverse(restHips));
                float spineYaw = YawOf(rig.Spine2.rotation * Quaternion.Inverse(restSpine2));
                Assert.That(Mathf.DeltaAngle(hipsYaw, spineYaw), Is.EqualTo(45f).Within(5f));
            }
            finally
            {
                Object.DestroyImmediate(axes.gameObject);
            }
        }
    }
}
