using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using MaxWorlds.Arena;
using MaxWorlds.Pickups;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1596 (the one new test): planning every tether for the full City config must be fast (median of 3 under 250 ms (MV-1597: 50 ms failed on the slower CI runner at ~63 ms)).
    /// Per-machine blocker scans + per-cell ZoneAt made every World 2 / City map build slow and pushed QA past its time limit.
    /// Guards QA suite duration; the plan itself must be unchanged (assignment fingerprint is logged for before/after diffing).
    /// </summary>
    public sealed class MV1596CityTetherPlanSpeedTests
    {
        [Test]
        public void PlanningAllCityTethers_MedianUnder250ms()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);

            List<ShedDeviceTethers.Assignment> plan = null;
            ShedDeviceTethers.Plan(map, 2, allSheds: true); // warm-up (JIT, caches)
            var ms = new List<double>();
            for (int i = 0; i < 3; i++)
            {
                var sw = Stopwatch.StartNew();
                plan = ShedDeviceTethers.Plan(map, 2, allSheds: true);
                sw.Stop();
                ms.Add(sw.Elapsed.TotalMilliseconds);
            }
            ms.Sort();
            int h = 17;
            foreach (var a in plan) h = h * 31 + (a.Shed.id + a.Spot.x.ToString("F2") + a.Spot.z.ToString("F2") + a.Fallback).GetHashCode();
            string fp = plan.Count + " machines, fingerprint " + string.Join(";", plan.Select(a => a.Spot.x.ToString("F1") + "," + a.Spot.z.ToString("F1")).Take(400)).Length;
            TestContext.Out.WriteLine("MV1596 plan " + fp + " spots=" + string.Join("|", plan.Select(a => a.Spot.x.ToString("F2") + "," + a.Spot.z.ToString("F2"))));
            Assert.Greater(plan.Count, 20, "City has many machines");
            Assert.LessOrEqual(ms[1], 250.0, "median planning time (ms) over 3 runs: " + string.Join(", ", ms.Select(m => m.ToString("F1"))));
        }
    }
}
