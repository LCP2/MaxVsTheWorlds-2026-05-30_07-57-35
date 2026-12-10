using System.Linq;
using NUnit.Framework;
using MaxWorlds.Arena;
using MaxWorlds.UI;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1578 (the one new test): THE RIG draws category columns in the board's unlockOrder when it
    /// defines one (World 1: PRIMARY, SECONDARY, MOVE, ENERGY, SUPPORT); a board without it keeps column order.
    /// </summary>
    public sealed class MV1578RigRowsFollowUnlockOrderTests
    {
        [TearDown]
        public void TearDown()
        {
            RigBoardLayout.UseWorld(0);
            RigBoardLayout.ResetForTests();
        }

        private static string[] Built(string worldId)
        {
            RigBoardLayout.UseWorld(WorldCatalog.IndexOf(worldId));
            RigBoardLayout.ResetForTests();
            return RigBoardLayout.Categories.Select(c => c.Id).ToArray();
        }

        [Test]
        public void World1BuildsMoveBeforeEnergy_World2KeepsColumnOrder()
        {
            Assert.That(Built(WorldIds.Backyard),
                Is.EqualTo(new[] { "PRIMARY", "SECONDARY", "MOVE", "ENERGY", "SUPPORT" }));
            Assert.That(Built(WorldIds.Stormdrain),
                Is.EqualTo(new[] { "PRIMARY", "SECONDARY", "ENERGY", "MOVE", "SUPPORT" }));
        }
    }
}
