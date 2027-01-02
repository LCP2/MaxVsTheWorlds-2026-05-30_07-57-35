using System.Text;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1663 / MV-1672 asked for a full upgrade by a20-a22; MV-1677 (Lee, 22 Dec: "the player has to make choices") supersedes that.
    /// Tier 2: the real WorldEconomyModel for all five worlds - World 1 a15 20-32% / a30 55-65%, Worlds 2-5 a15 22-35% / a30 65-75% of FullUpgradeCost.
    /// Guards MV-1677.
    /// </summary>
    public sealed class MV1663FullUpgradeByA20Tests
    {
        [SetUp] public void SetUp() { RigBoard.ResetForTests(); }
        [TearDown] public void TearDown() { RigBoard.ResetForTests(); }

        [Test]
        public void EveryWorld_CumulativePartsCoverageSitsInItsMV1677Band_SoNoWorldFullyUpgradesTheRig()
        {
            string[] ids = { WorldIds.Backyard, WorldIds.Stormdrain, WorldIds.City, WorldIds.Reef, WorldIds.Mothership };
            var report = new StringBuilder();
            var failures = new StringBuilder();
            for (int w = 0; w < ids.Length; w++)
            {
                WorldEconomyModel m = WorldEconomyModel.Compute(WorldCatalog.IndexOf(ids[w]));
                float a15 = m.CoverageThrough(15), a30 = m.CoverageThrough(30);
                report.AppendLine($"[MV-1677] {ids[w]}: full {m.FullUpgradeCost:0.#}, a15 {a15:P1}, a20 {m.CoverageThrough(20):P1}, a30 {a30:P1}");
                float lo15 = w == 0 ? 0.20f : 0.22f, hi15 = w == 0 ? 0.40f : 0.35f, lo30 = 0.65f, hi30 = 0.75f;   // MV-1704: World 1 a30 is now 65-75% too (a15 <= 40%)
                if (a15 < lo15 || a15 > hi15) failures.AppendLine($"{ids[w]} a15 coverage {a15:P1}");
                if (a30 < lo30 || a30 > hi30) failures.AppendLine($"{ids[w]} a30 coverage {a30:P1}");
                RigBoard.ResetForTests();
            }
            Debug.Log(report.ToString());
            Assert.That(failures.ToString(), Is.Empty, "coverage bands (MV-1677):\n" + report);
        }
    }
}
