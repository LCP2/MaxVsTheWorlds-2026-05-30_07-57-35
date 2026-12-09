using NUnit.Framework;
using UnityEngine;
using MaxWorlds.VFX;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1570 — a pooled BlinkerLandingWarning whose child GroundRings were destroyed (teardown sweep)
    /// must not throw MissingReferenceException when reused; it shows a fresh visible ring. One test (Rule 1).</summary>
    public sealed class MV1570LandingWarningPoolTests
    {
        [SetUp] public void SetUp() => BlinkerLandingWarning.ResetPool();
        [TearDown] public void TearDown() => BlinkerLandingWarning.ResetPool();

        [Test]
        public void PooledWarning_WithDestroyedRings_IsReusableAndShowsAFreshRing()
        {
            var first = BlinkerLandingWarning.Acquire();
            first.Show(new Vector3(-74123f, 0f, 56789f), 0.1f, 0.5f);
            BlinkerLandingWarning.Release(first);

            foreach (var ring in first.GetComponentsInChildren<GroundRing>(true))
                Object.DestroyImmediate(ring.gameObject);

            BlinkerLandingWarning w = null;
            Assert.DoesNotThrow(() =>
            {
                w = BlinkerLandingWarning.Acquire();
                w.Show(new Vector3(-74123f, 0f, 56789f), 0.1f, 0.5f);
            });
            Assert.IsTrue(w.Visible, "the warning is shown");
            int visibleRings = 0;
            foreach (var ring in w.GetComponentsInChildren<GroundRing>(false)) if (ring.Visible) visibleRings++;
            Assert.GreaterOrEqual(visibleRings, 1, "a fresh visible ring");
        }
    }
}
