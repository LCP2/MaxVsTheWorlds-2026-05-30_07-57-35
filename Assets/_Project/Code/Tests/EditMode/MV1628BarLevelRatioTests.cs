using NUnit.Framework;
using MaxWorlds.UI;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1628: a low upgrade level reads as a SHORT bar - LevelRatio is 25% at level 0, 100% at the
    /// top, and 47.5% at level 3 of 10. Resolved value (computed by the engine-side function, not an authored constant).</summary>
    public sealed class MV1628BarLevelRatioTests
    {
        [Test]
        public void LevelRatioRunsFromAQuarterToFull()
        {
            Assert.That(HudBarScale.LevelRatio(0, 10), Is.EqualTo(0.25f).Within(0.001f), "level 0");
            Assert.That(HudBarScale.LevelRatio(3, 10), Is.EqualTo(0.475f).Within(0.001f), "level 3 of 10");
            Assert.That(HudBarScale.LevelRatio(10, 10), Is.EqualTo(1f).Within(0.001f), "top level");
        }
    }
}
