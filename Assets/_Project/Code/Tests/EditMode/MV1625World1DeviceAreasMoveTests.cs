using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1625 (the one new test): World 1's ability Devices come from the first sheds of a3, a11, a16 and a24 (MV-1704: SECONDARY, ENERGY, MOVE, SUPPORT)
    /// (ENERGY moved a15 -> a16, SUPPORT moved a20 -> a24); a15 and a20 now carry boosters only.</summary>
    public sealed class MV1625World1DeviceAreasMoveTests
    {
        [TearDown]
        public void TearDown() { RigBoard.UseWorld(0); RigBoard.ResetForTests(); RigState.Reset(); }

        [Test]
        public void World1_DeviceShedsAreA3_A11_A16_A24_AndUnlockSecondaryMoveEnergySupport()
        {
            RigBoard.UseWorld(0);
            RigState.Reset();
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World1);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);

            int locked = RigState.LockedCategoryIds().Count();
            List<ShedDeviceTethers.Assignment> plan = ShedDeviceTethers.Plan(map, locked, allSheds: true, thinning: MapRuntime.WorldStartBoosterThinning);

            var firstShedOfArea = new Dictionary<int, MapEntity>();
            foreach (var a in plan) if (!firstShedOfArea.ContainsKey(a.Area)) firstShedOfArea[a.Area] = a.Shed;
            var expected = new[] { 3, 11, 16, 24 }.Select(ar => firstShedOfArea[ar]).ToList();
            var granting = plan.Where(a => a.GrantsDevice).ToList();
            CollectionAssert.AreEquivalent(expected, granting.Select(a => a.Shed).ToList(), "GrantsDevice only on the first shed of a3, a11, a16, a24");
            CollectionAssert.AreEqual(new[] { 3, 11, 16, 24 }, granting.Select(a => a.Area).OrderBy(x => x).ToArray());

            foreach (int area in new[] { 15, 20 })
            {
                var a = plan.First(x => x.Area == area);
                Assert.IsFalse(a.GrantsDevice, $"a{area} grants no Device");
                Assert.IsTrue(a.HasBooster, $"a{area}'s tower holds a booster");
            }

            // Walk the four Devices in play order (area order), as PickupDirector does: each unlocks the first locked category.
            var unlocked = new List<string>();
            foreach (var a in granting.OrderBy(x => x.Area))
            {
                string c = RigDraft.DrawCandidateCategories().FirstOrDefault();
                Assert.IsNotNull(c, $"a{a.Area}: a category must still be locked");
                RigState.UnlockCategory(c);
                unlocked.Add(c);
            }
            CollectionAssert.AreEqual(new[] { "SECONDARY", "ENERGY", "MOVE", "SUPPORT" }, unlocked);
        }
    }
}
