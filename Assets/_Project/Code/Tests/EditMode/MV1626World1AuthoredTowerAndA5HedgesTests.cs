using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1626 (the one new test): a3's tether tower stands at the AUTHORED spot (34.5, 123.5), and a5's hedge box is
    /// opened at the bottom (a5_h2 gone, a5_h3 lengthened, a5_h10 added).</summary>
    public sealed class MV1626World1AuthoredTowerAndA5HedgesTests
    {
        [TearDown]
        public void TearDown() { RigBoard.UseWorld(0); RigBoard.ResetForTests(); RigState.Reset(); }

        [Test]
        public void World1_A3TowerIsAuthored_AndA5HedgeBoxIsOpenedAtTheBottom()
        {
            RigBoard.UseWorld(0);
            RigState.Reset();
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World1);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);

            int locked = RigState.LockedCategoryIds().Count();
            List<ShedDeviceTethers.Assignment> plan = ShedDeviceTethers.Plan(map, locked, allSheds: true, thinning: MapRuntime.WorldStartBoosterThinning);

            ShedDeviceTethers.Assignment a3 = plan.First(a => a.Area == 3);
            Assert.IsTrue(a3.HasBooster, "a3's shed carries a tower");
            Assert.IsFalse(a3.Fallback, "a3's authored tower is not a fallback");
            Assert.AreEqual(34.5f, a3.Spot.x, 0.01f, "a3 tower x");
            Assert.AreEqual(123.5f, a3.Spot.z, 0.01f, "a3 tower z");

            WorldArea a5 = cfg.areas.First(a => a.id == "a5");
            Assert.IsFalse(a5.cover.Any(c => c.id == "a5_h2"), "a5_h2 is deleted");
            WorldCover h3 = a5.cover.First(c => c.id == "a5_h3");
            Assert.AreEqual((61.5f, 143.0f, 1.0f, 6.0f), (h3.x, h3.z, h3.width, h3.depth), "a5_h3");
            WorldCover h10 = a5.cover.First(c => c.id == "a5_h10");
            Assert.AreEqual((66.5f, 142.5f, 3.0f, 1.0f), (h10.x, h10.z, h10.width, h10.depth), "a5_h10");

            Assert.IsTrue(MapValidation.ValidateWorldConfig(cfg, out string why), why);
            Assert.IsTrue(MapValidation.Validate(map, out string why2), why2);
        }
    }
}
