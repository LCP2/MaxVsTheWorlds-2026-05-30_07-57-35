using System.Linq;
using System.Reflection;
using NUnit.Framework;
using MaxWorlds.Arena;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1704 (the one new test): World 1 unlocks SECONDARY, ENERGY, MOVE, SUPPORT in that order; each of a3, a11, a16 and a24 has a
    /// Device-granting shed; SPEED, TELEPORT and FORCE FIELD cost 20 to unlock and 20 for the level-1 upgrade; the corrected Parts model puts
    /// World 1 at most 40% of the way through the board by area 17 and 65-75% by area 30; and a Device banked for a family that a
    /// sibling Device already opened resolves to the NEXT locked family (two Devices collected before THE RIG opens used to waste the second).
    /// </summary>
    public sealed class MV1704World1EconomyTests
    {
        [TearDown]
        public void TearDown() { RigBoard.UseWorld(0); RigBoard.ResetForTests(); RigState.Reset(); }

        [Test]
        public void World1_OrderDevicesPricesAndCoverage()
        {
            RigBoard.UseWorld(0);
            RigState.Reset();
            Assert.That(RigBoard.UnlockOrderCategoryIds.ToArray(), Is.EqualTo(new[] { "PRIMARY", "SECONDARY", "ENERGY", "MOVE", "SUPPORT" }), "unlock order");

            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World1);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
            var deviceAreas = ShedDeviceTethers.Plan(map, RigState.LockedCategoryIds().Count(), allSheds: true, thinning: MapRuntime.WorldStartBoosterThinning)
                .Where(a => a.GrantsDevice).Select(a => a.Area).Distinct().OrderBy(a => a).ToArray();
            Assert.That(deviceAreas, Is.EqualTo(new[] { 3, 11, 16, 24 }), "Device-granting sheds");

            foreach (string id in new[] { "m_spd", "m_tp", "e_ff" })
            {
                Assert.That(CellSpend.UnlockCostFor(id), Is.EqualTo(20), id + " unlock");
                Assert.That(CellSpend.UpgradeCostFor(id, 1), Is.EqualTo(20), id + " level 1 -> 2");
            }

            WorldEconomyModel m = WorldEconomyModel.Compute(0);
            Assert.That(m.CoverageThrough(17), Is.LessThanOrEqualTo(0.40f), "coverage through a17");
            Assert.That(m.CoverageThrough(30), Is.InRange(0.65f, 0.75f), "coverage through a30");

            // A Device banked as SECONDARY, collected after another Device already opened SECONDARY, opens the next family instead.
            RigState.Reset();
            RigState.UnlockCategory("SECONDARY");
            MethodInfo resolve = typeof(RigDraft).GetMethod("ResolveQueuedCategory", BindingFlags.Public | BindingFlags.Static);   // reflection: the base commit has no such method
            Assert.That(resolve != null ? (string)resolve.Invoke(null, new object[] { "SECONDARY" }) : "SECONDARY", Is.EqualTo("ENERGY"), "duplicate banked Device");
        }
    }
}
