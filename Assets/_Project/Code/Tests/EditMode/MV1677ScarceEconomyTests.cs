using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1677 (Lee, 22 Dec: "an absolutely excessive number of ammo and parts are being dropped ... the player has to make choices"):
    /// a scarce economy. Tier 2, real models: (1) every world's coverage through a15/a30 sits in its band, so a full RIG is never reachable;
    /// (2) World 1 area 10, 40 large kills through the real OnRobotDied pay at most 2 Parts each and the area-clear burst brings the area
    /// to its budget; (3) secondary ammo for those kills is a third of the old formula; (4) City a15 focused full-loadout damage is at least
    /// the even-spread value. Supersedes MV-1663/MV-1672's full-upgrade targets.
    /// </summary>
    public sealed class MV1677ScarceEconomyTests
    {
        [SetUp] public void SetUp() { PickupWallet.Reset(); DevTuning.Reset(); RigBoard.ResetForTests(); AreaThreat.ResetCache(); }
        [TearDown] public void TearDown() { PickupWallet.Reset(); DevTuning.Reset(); RigBoard.ResetForTests(); AreaThreat.ResetCache(); }

        [Test]
        public void ScarceEconomy_CoverageBands_KillCapAndAreaBurst_AmmoThird_FocusedToughness()
        {
            var report = new StringBuilder();
            var failures = new StringBuilder();
            string[] ids = { WorldIds.Backyard, WorldIds.Stormdrain, WorldIds.City, WorldIds.Reef, WorldIds.Mothership };
            for (int w = 0; w < ids.Length; w++)
            {
                int wi = WorldCatalog.IndexOf(ids[w]);
                WorldEconomyModel m = WorldEconomyModel.Compute(wi);
                float c15 = m.CoverageThrough(15), c30 = m.CoverageThrough(30);
                report.AppendLine($"[MV-1677] {ids[w]}: a10 {m.CoverageThrough(10):P1} a15 {c15:P1} a20 {m.CoverageThrough(20):P1} a30 {c30:P1}; parts/area a5 {m.PartsByArea[5]:0.#} a15 {m.PartsByArea[15]:0.#} a25 {m.PartsByArea[25]:0.#}");
                float lo15 = w == 0 ? 0.20f : 0.22f, hi15 = w == 0 ? 0.32f : 0.35f, lo30 = w == 0 ? 0.55f : 0.65f, hi30 = w == 0 ? 0.65f : 0.75f;
                if (c15 < lo15 || c15 > hi15) failures.AppendLine($"{ids[w]} a15 coverage {c15:P1} not in [{lo15:P0},{hi15:P0}]");
                if (c30 < lo30 || c30 > hi30) failures.AppendLine($"{ids[w]} a30 coverage {c30:P1} not in [{lo30:P0},{hi30:P0}]");
                RigBoard.ResetForTests();
            }

            // --- City a15: focused vs even-spread full-loadout damage ---
            int city = WorldCatalog.IndexOf(WorldIds.City);
            WorldEconomyModel cm = WorldEconomyModel.Compute(city);
            MaxPowerModel.BoardLevels(city, out string[] nodeIds, out int[] start, out int[] max);
            float spread = MaxPowerModel.FullLoadoutDamage(city, MaxPowerModel.LevelsAt(nodeIds, start, max, cm.CumulativeThrough(15) / cm.FullUpgradeCost));
            float focused = AreaThreat.FullLoadoutAt(city, 15);
            report.AppendLine($"[MV-1677] City a15 FullLoadoutDamage focused {focused:0.#} vs spread {spread:0.#}");
            if (focused < spread) failures.AppendLine($"City a15 focused {focused:0.#} < spread {spread:0.#}");
            RigBoard.ResetForTests();

            // --- World 1 area 10: 40 large kills through the real drop path ---
            WorldDefinition row = WorldCatalog.Get(0);
            int large = WorldLibrary.Load(row.ConfigKey).SolveComposition(10).LargeCount;
            var pickupGo = new GameObject("PickupDirector");
            var areaGo = new GameObject("AreaAccumulationDirector");
            try
            {
                var director = pickupGo.AddComponent<PickupDirector>();
                var areaDirector = areaGo.AddComponent<AreaAccumulationDirector>();
                areaDirector.ConfigureWorld(null, 0);
                areaDirector.SetCurrentArea(10);
                ((Dictionary<int, int>)typeof(AreaAccumulationDirector).GetField("_largeCountByArea", BindingFlags.NonPublic | BindingFlags.Instance)
                    .GetValue(areaDirector))[10] = large;
                MethodInfo died = typeof(PickupDirector).GetMethod("OnRobotDied", BindingFlags.NonPublic | BindingFlags.Instance);
                var paidField = typeof(PickupDirector).GetField("_areaKillPaid", BindingFlags.NonPublic | BindingFlags.Instance);
                var paid = (Dictionary<int, int>)paidField.GetValue(director);
                int worst = 0, last = 0;
                for (int i = 0; i < 40; i++)
                {
                    died.Invoke(director, new object[] { new Vector3(i, 0f, 0f), EnemyKind.Heavy });
                    paid.TryGetValue(10, out int now);
                    worst = Mathf.Max(worst, now - last);
                    last = now;
                }
                MethodInfo clear = typeof(PickupDirector).GetMethod("ResolveAreaClearBursts", BindingFlags.Public | BindingFlags.Instance);   // reflection: the base commit has no such method
                int burst = clear != null ? (int)clear.Invoke(director, null) : 0;
                paid.TryGetValue(10, out int total);
                int budget = Mathf.FloorToInt(row.KillBudget(10));
                var live = (List<Pickup>)typeof(PickupDirector).GetField("_live", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(director);
                int rockets = live.FindAll(p => p.Kind == PickupKind.PowerCellSecondary).Count;
                float oldRockets = 40f * CellEconomyTuning.CellsForArea(10) / large * CellEconomyTuning.DefaultPowerCellDropRatio;
                float third = oldRockets / 3f;
                report.AppendLine($"[MV-1677] W1 a10 (large {large}): worst per-kill {worst}, kills paid {last}, burst {burst}, total {total}, budget {budget}; rockets {rockets} vs old {oldRockets:0.#}/3 = {third:0.#}");
                if (worst > 2) failures.AppendLine($"a kill paid {worst} Parts (max 2)");
                if (Mathf.Abs(total - budget) > 1) failures.AppendLine($"W1 a10 total paid {total} vs budget {budget}");
                if (burst != total - last) failures.AppendLine($"burst {burst} != budget not yet paid {total - last}");
                if (Mathf.Abs(rockets - third) > 1f) failures.AppendLine($"rockets {rockets} vs a third of old {third:0.#}");
            }
            finally
            {
                foreach (var p in Object.FindObjectsByType<Pickup>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Object.DestroyImmediate(p.gameObject);
                Object.DestroyImmediate(pickupGo);
                Object.DestroyImmediate(areaGo);
            }
            Debug.Log(report.ToString());
            Assert.That(failures.ToString(), Is.Empty, report.ToString());
        }
    }
}
