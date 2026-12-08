using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Combat;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1561 — Lee: the World 2 LPPE bolt "is not visually interesting to begin with, and does not get
    /// any more interesting as you upgrade". POWER now shows as DETAIL (crackle filaments 2 -> 6, a longer
    /// trail, a twin spiral ribbon from L6), never as a bolt that grows past +20% thickness.
    /// MV-465 Tier 2: every assertion reads built renderer state (child counts, TrailRenderer.time, mesh
    /// bounds), not an authored constant.
    ///
    /// Fails on 1300355 (pre-fix): the bolt always builds 3 filaments, a 0.10s trail and no ribbon, and
    /// its core is 0.05m across, so the L1 filament-count assertion fails first (quoted in the fix comment).
    /// </summary>
    public sealed class MV1561LppeBoltDetailTests
    {
        [TearDown]
        public void TearDown() => SeekerPulse.ResetForTests();

        private static SeekerPulse FireAt(float powerFraction) =>
            SeekerPulse.Fire(Vector3.zero, Vector3.forward, PulseLaser.DefaultPulseSpeed, 360f, 1f, 9f, 14f, 35f,
                powerLevelFraction: powerFraction);

        private static int CountChildren(SeekerPulse p, string prefix)
        {
            int n = 0;
            foreach (Transform c in p.transform)
                if (c.name.StartsWith(prefix)) n++;
            return n;
        }

        private static float TrailMetres(SeekerPulse p) =>
            p.GetComponentInChildren<TrailRenderer>().time * PulseLaser.DefaultPulseSpeed;

        private static float AcrossOf(SeekerPulse p, string child)
        {
            Bounds b = p.transform.Find(child).GetComponent<MeshRenderer>().bounds;
            return Mathf.Max(b.size.x, b.size.y);
        }

        [Test]
        public void PowerShowsAsDetailNotSize_FilamentsTrailRibbonStepUpAndThicknessCapsAt20Percent()
        {
            // POWER L1, L5, L6, L8 of an 8-level cap -> visual-strength fractions 0, 4/7, 5/7, 1.
            SeekerPulse l1 = FireAt(0f), l5 = FireAt(4f / 7f), l6 = FireAt(5f / 7f), cap = FireAt(1f);
            try
            {
                Assert.That(CountChildren(l1, "Crackle"), Is.EqualTo(2), "L1 crackle filaments");
                Assert.That(CountChildren(cap, "Crackle"), Is.EqualTo(6), "cap crackle filaments");

                Assert.That(TrailMetres(l1), Is.EqualTo(1.2f).Within(0.15f), "L1 trail length (m)");
                Assert.That(TrailMetres(cap), Is.EqualTo(3.0f).Within(0.3f), "cap trail length (m)");

                Assert.That(CountChildren(l1, "Ribbon"), Is.EqualTo(0), "L1 has no ribbon");
                Assert.That(CountChildren(l5, "Ribbon"), Is.EqualTo(0), "L5 has no ribbon");
                Assert.That(CountChildren(l6, "Ribbon"), Is.EqualTo(2), "L6 has the twin ribbon");
                Assert.That(CountChildren(cap, "Ribbon"), Is.EqualTo(2), "cap has the twin ribbon");

                Assert.That(AcrossOf(l1, "Bolt"), Is.EqualTo(0.14f).Within(0.015f), "L1 core diameter (m)");
                float ratio = AcrossOf(cap, "Sheath") / AcrossOf(l1, "Sheath");
                Assert.That(ratio, Is.InRange(1.0f, 1.2f), "cap/L1 core+sheath thickness ratio");
            }
            finally
            {
                Object.DestroyImmediate(l1.gameObject);
                Object.DestroyImmediate(l5.gameObject);
                Object.DestroyImmediate(l6.gameObject);
                Object.DestroyImmediate(cap.gameObject);
            }
        }
    }
}
