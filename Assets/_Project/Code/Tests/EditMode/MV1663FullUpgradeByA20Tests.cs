using System.Text;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1663 (Lee, 20 Dec difficulty review), retargeted by MV-1672 (Lee, 21 Dec: full upgrade observed at a17, target moved a20 -> a22):
    /// every world's Parts supply must fully upgrade the RIG board by about area 22.
    /// Tier 2: the real WorldEconomyModel for all five worlds - cumulative Parts through a22 is 95-110% of FullUpgradeCost,
    /// and through a20 is at most 95% (so the upgrade is not complete before a20).
    /// Guards MV-1663 / MV-1672.
    /// </summary>
    public sealed class MV1663FullUpgradeByA20Tests
    {
        [SetUp] public void SetUp() { RigBoard.ResetForTests(); }
        [TearDown] public void TearDown() { RigBoard.ResetForTests(); }

        [Test]
        public void EveryWorld_CumulativePartsThroughA22_Is95To110PercentOfFullUpgradeCost_AndA20AtMost95()
        {
            string[] ids = { WorldIds.Backyard, WorldIds.Stormdrain, WorldIds.City, WorldIds.Reef, WorldIds.Mothership };
            var report = new StringBuilder();
            var failures = new StringBuilder();
            foreach (string id in ids)
            {
                WorldEconomyModel m = WorldEconomyModel.Compute(WorldCatalog.IndexOf(id));
                float a20 = m.CoverageThrough(20);
                float a22 = m.CoverageThrough(22);
                report.AppendLine($"[MV-1672] {id}: full {m.FullUpgradeCost:0.#}, a17 {m.CoverageThrough(17):P1}, a20 {a20:P1}, a22 {a22:P1}, a30 {m.CoverageThrough(30):P1}");
                if (a22 < 0.95f || a22 > 1.10f) failures.AppendLine($"{id} a22 coverage {a22:P1}");
                if (a20 > 0.95f) failures.AppendLine($"{id} a20 coverage {a20:P1} (must be <= 95%)");
                RigBoard.ResetForTests();
            }
            Debug.Log(report.ToString());
            Assert.That(failures.ToString(), Is.Empty, "coverage through a22 must be in [95%, 110%] and through a20 <= 95%:\n" + report);
        }
    }
}
