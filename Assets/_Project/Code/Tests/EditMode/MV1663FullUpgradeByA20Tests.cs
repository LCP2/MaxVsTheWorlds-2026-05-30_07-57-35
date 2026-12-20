using System.Text;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1663 (Lee, 20 Dec difficulty review): every world's Parts supply must fully upgrade the RIG board by about area 20.
    /// Tier 2: the real WorldEconomyModel for all five worlds - cumulative Parts through a20 is 95-110% of FullUpgradeCost.
    /// Guards MV-1663.
    /// </summary>
    public sealed class MV1663FullUpgradeByA20Tests
    {
        [SetUp] public void SetUp() { RigBoard.ResetForTests(); }
        [TearDown] public void TearDown() { RigBoard.ResetForTests(); }

        [Test]
        public void EveryWorld_CumulativePartsThroughA20_Is95To110PercentOfFullUpgradeCost()
        {
            string[] ids = { WorldIds.Backyard, WorldIds.Stormdrain, WorldIds.City, WorldIds.Reef, WorldIds.Mothership };
            var report = new StringBuilder();
            var failures = new StringBuilder();
            foreach (string id in ids)
            {
                WorldEconomyModel m = WorldEconomyModel.Compute(WorldCatalog.IndexOf(id));
                float a20 = m.CoverageThrough(20);
                report.AppendLine($"[MV-1663] {id}: full {m.FullUpgradeCost:0.#}, a10 {m.CoverageThrough(10):P1}, a20 {a20:P1}, a30 {m.CoverageThrough(30):P1}");
                if (a20 < 0.95f || a20 > 1.10f) failures.AppendLine($"{id} a20 coverage {a20:P1}");
                RigBoard.ResetForTests();
            }
            Debug.Log(report.ToString());
            Assert.That(failures.ToString(), Is.Empty, "coverage through a20 must be in [95%, 110%]:\n" + report);
        }
    }
}
