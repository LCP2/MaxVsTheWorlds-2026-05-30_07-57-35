using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1533 (the one new test): FORGE is removed from World 1 -- Lee's decision (2026-12-07), one RIG
    /// model across all worlds. With World 1 active, FORGE must be disabled, nothing can be forged (no
    /// cells spent) and the RIG board builds no FORGE node, exactly as Worlds 2-5 (MV-850).
    /// </summary>
    public sealed class MV1533ForgeOffInWorld1Tests
    {
        private GameObject _go;

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
            RigBoard.UseWorld(0);
            RigBoard.ResetForTests();
            RigBoardLayout.UseWorld(0);
            RigBoardLayout.ResetForTests();
            WeaponSystemState.Reset();
            RigState.Reset();
            RigFusionState.ResetForTests();
            PickupWallet.Reset();
            Time.timeScale = 1f;   // WeaponsScreen.Open() pauses time
        }

        [Test]
        public void World1HasNoForge_NothingCanBeForgedAndNoCellsAreSpent()
        {
            WeaponSystemState.Reset();   // puts RigBoard back on World 1
            RigState.Reset();
            RigFusionState.ResetForTests();
            PickupWallet.Reset();
            RigBoardLayout.UseWorld(0);
            RigBoard.UseWorld(0);
            foreach (string id in RigBoard.AllCategoryIds) RigState.UnlockCategory(id);
            RigState.AcquireCap("e_cel");   // room for 30 cells
            PickupWallet.SetPowerCells(30);
            RigState.AcquireCap("p_dmg");
            RigState.AcquireCap("s_bal");   // both f_del parents lit: only the world switch can refuse it

            Assert.That(RigBoard.ActiveWorldIndex, Is.EqualTo(0), "fixture: World 1 active");
            Assert.That(RigFusionState.EnabledInWorld(RigBoard.ActiveWorldIndex), Is.False, "FORGE must be disabled in World 1");
            Assert.That(RigFusionState.TryForge("f_del"), Is.False, "f_del must not forge in World 1");
            Assert.That(PartSpend.TrySpendOnFusion("f_del"), Is.False, "the cell spend must refuse in World 1");
            Assert.That(PickupWallet.PowerCells, Is.EqualTo(30), "a refused forge must spend no cells");

            _go = new GameObject("WeaponsScreen");
            var screen = _go.AddComponent<WeaponsScreen>();
            screen.Open();
            Assert.That(screen.FusionNodeLabel("f_del"), Is.Null, "World 1's RIG must build no FORGE row");
            Assert.That(screen.FusionNodeSub("f_del"), Is.Null, "World 1's RIG must build no FORGE sub-label");
        }
    }
}
