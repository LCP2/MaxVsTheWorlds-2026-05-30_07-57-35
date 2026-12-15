using NUnit.Framework;
using MaxWorlds.Arena;
using MaxWorlds.Enemies;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1637 — reverts MV-1636's 0.5 m cap: the garrison-to-cover gap is collider radius + 0.1 m again
    /// (Heavy 0.68, Sludger 0.55), and every shipped world must still load under that rule.
    /// </summary>
    public sealed class MV1637GarrisonCoverGapRestoredTests
    {
        [Test]
        public void GapIsRadiusPlusMargin_AndAllFiveWorldsLoad()
        {
            Assert.AreEqual(0.68f, MapValidation.MinGarrisonCoverGap(EnemyKind.Heavy), 0.001f);
            Assert.AreEqual(0.55f, MapValidation.MinGarrisonCoverGap(EnemyKind.Sludger), 0.001f);

            Assert.AreEqual(5, WorldLibrary.Count);
            for (int i = 0; i < WorldLibrary.Count; i++)
                Assert.IsNotNull(WorldLibrary.Load(WorldLibrary.KeyForIndex(i)), $"world index {i} failed to load");
        }
    }
}
