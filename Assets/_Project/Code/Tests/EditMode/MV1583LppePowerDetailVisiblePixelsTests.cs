using NUnit.Framework;
using UnityEngine;
using MaxWorlds.VFX;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1583 — MV-1561's POWER detail was built by count but at sizes the play camera cannot show
    /// (filament width ~1 px, reach ~4 px, ribbon radius ~5 px). Every detail element is now held to a
    /// pixel minimum at the play camera's ~48 px per metre. The bolt BODY stays within +20% of L1.
    /// </summary>
    public sealed class MV1583LppePowerDetailVisiblePixelsTests
    {
        private const float PxPerMetre = 48f;

        [Test]
        public void PowerDetailMeetsPixelMinimumsAtPlayCamera_BodyStaysWithin20Percent()
        {
            var l1 = CombatVfxTuning.LppeBolt(0f);
            var cap = CombatVfxTuning.LppeBolt(1f);
            var l5 = CombatVfxTuning.LppeBolt(4f / 7f);

            Assert.That(cap.CrackleMaxOffset * PxPerMetre, Is.GreaterThanOrEqualTo(20f), "cap filament reach px");
            Assert.That(cap.CrackleWidth * PxPerMetre, Is.GreaterThanOrEqualTo(3f), "cap filament width px");
            Assert.That(cap.RibbonRadius * PxPerMetre, Is.GreaterThanOrEqualTo(12f), "cap ribbon radius px");
            Assert.That(cap.RibbonWidth * PxPerMetre, Is.GreaterThanOrEqualTo(2.8f), "cap ribbon width px");
            Assert.That(l1.HasRibbon || l5.HasRibbon, Is.False, "no ribbon below POWER 6");
            Assert.That(l5.RibbonRadius, Is.EqualTo(0f), "no ribbon radius below POWER 6");
            Assert.That(l1.CrackleMaxOffset * PxPerMetre, Is.GreaterThanOrEqualTo(9f), "L1 filament reach px");
            Assert.That(cap.TrailWidth * PxPerMetre, Is.GreaterThanOrEqualTo(10f), "cap trail width px");
            Assert.That(cap.SheathPulseAmount, Is.GreaterThanOrEqualTo(0.15f), "cap sheath pulse depth");
            Assert.That(cap.TotalThickness / l1.TotalThickness, Is.LessThanOrEqualTo(1.2f), "body ratio cap/L1");
        }
    }
}
