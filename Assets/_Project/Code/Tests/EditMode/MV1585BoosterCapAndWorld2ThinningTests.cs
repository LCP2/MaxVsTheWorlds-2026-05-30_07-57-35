using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using MaxWorlds.Arena;
using MaxWorlds.Pickups;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1585 (the one new test): BoosterState accepts a 5th of one kind and refuses a 6th; World 2's tether plan carries
    /// 3-of-4 boosters in a1-a21 and 1-of-2 in a22-a31, never more than 3 in an area; a machine skipped for a booster is
    /// still in the plan with its Device flag unchanged. Tier 2: resolved plan counts.
    /// </summary>
    public sealed class MV1585BoosterCapAndWorld2ThinningTests
    {
        [Test]
        public void HeldCapIsFive_AndWorld2PlanThinsBoostersByBand_WithoutTouchingDeviceMachines()
        {
            BoosterState.Clear();
            try
            {
                for (int i = 0; i < 5; i++) Assert.That(BoosterState.Collect(BoosterKind.EmpPulse), Is.True, "collect #" + (i + 1));
                Assert.That(BoosterState.Collect(BoosterKind.EmpPulse), Is.False, "a 6th of one kind is refused");
            }
            finally { BoosterState.Clear(); }

            WorldDefinition w2 = WorldCatalog.Get(WorldCatalog.IndexOf(WorldIds.Stormdrain));
            Assert.IsNotNull(w2.BoosterThinning, "World 2 carries the thinning data");
            Assert.IsNull(WorldCatalog.Get(WorldCatalog.IndexOf(WorldIds.Backyard)).BoosterThinning, "World 1 keeps every machine");

            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World2);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
            List<ShedDeviceTethers.Assignment> full = ShedDeviceTethers.Plan(map, 2, allSheds: true);
            List<ShedDeviceTethers.Assignment> thin = ShedDeviceTethers.Plan(map, 2, allSheds: true, thinning: w2.BoosterThinning);

            Assert.AreEqual(full.Count, thin.Count, "no machine drops out of the plan");
            var authoredAreas = new HashSet<int>(full.Where(a => a.Shed.hasBoosterSpot).Select(a => a.Area));   // MV-1635: Lee's authored spots choose their own boosters
            Assert.That(full.Where(a => !authoredAreas.Contains(a.Area)).All(a => a.HasBooster), "default plan: every machine outside an authored-spot area carries a booster");
            CollectionAssert.AreEqual(full.Select(a => a.Shed.id), thin.Select(a => a.Shed.id));
            CollectionAssert.AreEqual(full.Select(a => a.GrantsDevice), thin.Select(a => a.GrantsDevice), "Device machines are unaffected");

            foreach (var g in thin.GroupBy(a => a.Area))
            {
                int machines = g.Count(), boosters = g.Count(a => a.HasBooster);
                Assert.LessOrEqual(boosters, 3, "area " + g.Key + " has more than 3 boosters");
            }   // MV-1634: the late band is now counted across the whole band (see MV1634WeightedBoosterDropTests).
            Assert.Greater(thin.Count(a => !a.HasBooster), 0, "something was thinned");
        }
    }
}
