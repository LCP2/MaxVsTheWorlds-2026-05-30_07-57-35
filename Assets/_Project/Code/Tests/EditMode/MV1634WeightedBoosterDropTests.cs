using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using MaxWorlds.Arena;
using MaxWorlds.Pickups;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1634 (the one new test): 20 consecutive drops after ResetCycle are 8 Bottomless / 6 Overdrive / 4 EMP / 2 Overshield,
    /// and World 2's real plan gives boosters to at most ceil(n/3) of the n machines in areas 24-31. Tier 2: resolved counts.
    /// </summary>
    public sealed class MV1634WeightedBoosterDropTests
    {
        [Test]
        public void DropsAreWeighted_AndWorld2LateAreasAreThinnedAcrossTheBand()
        {
            BoosterState.ResetCycle();
            var kinds = new List<BoosterKind>();
            for (int i = 0; i < 20; i++) kinds.Add(BoosterState.NextDropKind());
            BoosterState.ResetCycle();
            Assert.AreEqual(8, kinds.Count(k => k == BoosterKind.Bottomless), "Bottomless");
            Assert.AreEqual(6, kinds.Count(k => k == BoosterKind.Overdrive), "Overdrive");
            Assert.AreEqual(4, kinds.Count(k => k == BoosterKind.EmpPulse), "EMP");
            Assert.AreEqual(2, kinds.Count(k => k == BoosterKind.Overshield), "Overshield");

            WorldDefinition w2 = WorldCatalog.Get(WorldCatalog.IndexOf(WorldIds.Stormdrain));
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World2);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
            List<ShedDeviceTethers.Assignment> plan = ShedDeviceTethers.Plan(map, 2, allSheds: true, thinning: w2.BoosterThinning);
            var late = plan.Where(a => a.Area >= 24 && a.Area <= 31).ToList();
            int n = late.Count, carrying = late.Count(a => a.HasBooster);
            Assert.Greater(n, 0, "World 2 has machines in a24-a31");
            Assert.LessOrEqual(carrying, (n + 2) / 3, "late band: " + carrying + " of " + n + " machines carry a booster");
        }
    }
}
