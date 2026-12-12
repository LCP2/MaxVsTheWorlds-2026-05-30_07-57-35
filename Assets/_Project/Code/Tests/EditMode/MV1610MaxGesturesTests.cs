using NUnit.Framework;
using UnityEngine;
using MaxWorlds.VFX;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1610 (the one new test): Max's gesture clips. Tier 2: every assertion reads a value the code resolved
    /// at run time - the machine's state after simulated time, the yaw it produces, the moment a booster's
    /// effect fires, and the world height of the hands while the imported slam clip really plays on the rig.
    ///
    /// Fail-first on 068b433: this file does not compile there (MaxGestureMachine / MaxGestures missing).
    /// </summary>
    public sealed class MV1610MaxGesturesTests
    {
        private const float Dt = 1f / 60f;
        private const float CameraYaw = 180f;

        [Test]
        public void IdleWaveFacesTheCameraInputCancelsItBoosterEffectLandsAt045AndTheSlamImpactAt106()
        {
            // --- idle wave: 20 s of nothing -> Wave, facing the camera +/- 10 deg
            var m = new MaxGestureMachine();
            for (float t = 0f; t < 19.9f; t += Dt) m.Tick(Dt, hasInput: false);
            Assert.That(m.Active, Is.EqualTo(GestureId.None), "the wave must not start before 20 s idle");
            for (float t = 0f; t < 0.7f; t += Dt) m.Tick(Dt, hasInput: false);   // 20 s reached + the 0.4 s turn
            Assert.That(m.Active, Is.EqualTo(GestureId.Wave));
            float yaw = m.ApplyFacing(30f, CameraYaw);
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(yaw, CameraYaw)), Is.LessThanOrEqualTo(10f), "Max did not turn to the camera");

            // --- a move input during the wave: back to locomotion on the same frame, facing released
            m.Tick(Dt, hasInput: true);
            Assert.That(m.IsLocomotion, Is.True);
            Assert.That(m.Facing01, Is.EqualTo(0f));

            // --- booster: the effect fires 0.45 +/- 0.05 s after the press, movement is not locked
            var b = new MaxGestureMachine();
            float firedAt = -1f, elapsed = 0f;
            Assert.That(b.BeginBooster(() => firedAt = elapsed), Is.True);
            while (elapsed < 1f)
            {
                elapsed += Dt;
                b.Tick(Dt, hasInput: true);   // moving the whole time
                if (elapsed < 0.4f) Assert.That(b.Active, Is.EqualTo(GestureId.Booster), "moving must not cancel the booster gesture");
            }
            Assert.That(firedAt, Is.EqualTo(0.45f).Within(0.05f));

            // --- ZERO POINT slam: the imported clip's lowest-hand frame, played on the rig, lands at 1.06 s
            var axes = new GameObject("MV1610-axes").transform;
            try
            {
                MaxModelRig rig = MaxModelRig.Attach(axes);
                Assert.That(rig, Is.Not.Null);
                MaxGestures g = MaxGestures.Create(rig);
                Assert.That(g.HasClips, Is.True, "Resources/Models/Max/Max_clips gave no gesture clips");

                var inp = new MaxModelRig.Inputs { HandTargetL = rig.HandL.position, HandTargetR = rig.HandR.position };
                g.Machine.BeginSlam();
                float lowest = float.MaxValue, lowestAt = 0f;
                for (float t = 0f; t < 2.1f; t += Dt)
                {
                    g.Machine.Tick(Dt, hasInput: false);
                    rig.Pose(inp, -1f);
                    g.Apply();
                    float y = Mathf.Min(rig.HandL.position.y, rig.HandR.position.y);
                    if (y < lowest) { lowest = y; lowestAt = t + Dt; }
                }
                Assert.That(lowestAt, Is.EqualTo(1.06f).Within(0.05f), "slam impact (lowest hand) frame");
                g.Destroy();
            }
            finally
            {
                Object.DestroyImmediate(axes.gameObject);
            }
        }
    }
}
