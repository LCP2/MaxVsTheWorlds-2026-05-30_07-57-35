using NUnit.Framework;
using MaxWorlds.Arena;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1534 (the one new test): World 1 sheds unlock families PRIMARY, SECONDARY, MOVE, ENERGY, SUPPORT
    /// (board "unlockOrder"); World 2 keeps the board's column order PRIMARY, SECONDARY, ENERGY, MOVE, SUPPORT.
    /// </summary>
    public sealed class MV1534World1UnlockOrderTests
    {
        [TearDown]
        public void TearDown()
        {
            RigBoard.UseWorld(0);
            RigBoard.ResetForTests();
            RigState.Reset();
        }

        private static string Next() { var c = RigDraft.DrawCandidateCategories(); return c.Length == 0 ? null : c[0]; }

        [Test]
        public void World1UnlocksMoveBeforeEnergy_World2UnchangedColumnOrder()
        {
            RigBoard.UseWorld(WorldCatalog.IndexOf(WorldIds.Backyard));
            RigState.Reset();
            RigState.UnlockCategory("PRIMARY");
            RigState.UnlockCategory("SECONDARY");
            Assert.That(Next(), Is.EqualTo("ENERGY"), "World 1 (MV-1704): ENERGY is drawn after PRIMARY+SECONDARY");
            RigState.UnlockCategory("ENERGY");
            Assert.That(Next(), Is.EqualTo("MOVE"), "World 1 (MV-1704): MOVE after ENERGY");
            RigState.UnlockCategory("MOVE");
            Assert.That(Next(), Is.EqualTo("SUPPORT"), "World 1: SUPPORT after MOVE");

            RigBoard.UseWorld(WorldCatalog.IndexOf(WorldIds.Stormdrain));
            RigState.Reset();
            RigState.UnlockCategory("PRIMARY");
            RigState.UnlockCategory("SECONDARY");
            Assert.That(Next(), Is.EqualTo("ENERGY"), "World 2: column order unchanged (ENERGY first)");
            RigState.UnlockCategory("ENERGY");
            Assert.That(Next(), Is.EqualTo("MOVE"), "World 2: MOVE after ENERGY");
        }
    }
}
