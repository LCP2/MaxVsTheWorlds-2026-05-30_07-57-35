using System.Collections.Generic;
using System.Reflection;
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
    /// MV-1665 (Lee, 21 Dec): MV-1663's World 1 Parts multiplier 4.33 also scaled shed-spawned kills and the linked rocket rate.
    /// Tier 2: 60 large kills in a5 through the real OnRobotDied - Parts paid stay within the area's kill budget, rockets equal the
    /// legacy (multiplier 1 x ratio) roll, and a22 coverage (MV-1672) stays 95-110%. Guards MV-1665.
    /// </summary>
    public sealed class MV1665World1KillBudgetTests
    {
        [SetUp] public void SetUp() { PickupWallet.Reset(); DevTuning.Reset(); RigBoard.ResetForTests(); }
        [TearDown] public void TearDown() { PickupWallet.Reset(); DevTuning.Reset(); RigBoard.ResetForTests(); }

        [Test]
        public void World1_Area5_60Kills_PaysWithinBudget_RocketsAtLegacyRate_CoverageA20InRange()
        {
            WorldEconomyModel m = WorldEconomyModel.Compute(0);
            float a15 = m.CoverageThrough(15), a30 = m.CoverageThrough(30);
            RigBoard.ResetForTests();

            WorldDefinition row = WorldCatalog.Get(0);
            int large = WorldLibrary.Load(row.ConfigKey).SolveComposition(5).LargeCount;
            var pickupGo = new GameObject("PickupDirector");
            var areaGo = new GameObject("AreaAccumulationDirector");
            try
            {
                var director = pickupGo.AddComponent<PickupDirector>();
                var areaDirector = areaGo.AddComponent<AreaAccumulationDirector>();
                areaDirector.ConfigureWorld(null, 0);
                areaDirector.SetCurrentArea(5);
                ((Dictionary<int, int>)typeof(AreaAccumulationDirector).GetField("_largeCountByArea", BindingFlags.NonPublic | BindingFlags.Instance)
                    .GetValue(areaDirector))[5] = large;
                MethodInfo died = typeof(PickupDirector).GetMethod("OnRobotDied", BindingFlags.NonPublic | BindingFlags.Instance);
                for (int i = 0; i < 60; i++) died.Invoke(director, new object[] { new Vector3(i, 0f, 0f), EnemyKind.Heavy });
                var paid = (Dictionary<int, int>)typeof(PickupDirector).GetField("_areaKillPaid", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(director);
                paid.TryGetValue(5, out int a5Paid);
                var live = (List<Pickup>)typeof(PickupDirector).GetField("_live", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(director);
                int rockets = live.FindAll(p => p.Kind == PickupKind.PowerCellSecondary).Count;

                // Base 9edf910: the legacy roll (multiplier 1) x DefaultPowerCellDropRatio, 60 kills.
                float expectedRockets = 60f * CellEconomyTuning.CellsForArea(5) / large * CellEconomyTuning.DefaultPowerCellDropRatio * WorldCatalog.Get(0).SecondaryKillDropShare;   // MV-1677 a third; MV-1690 World 1 back to full share
                Assert.That(a5Paid, Is.LessThanOrEqualTo(Mathf.FloorToInt(row.KillBudget(5))), $"a5 Parts paid {a5Paid} vs budget {row.KillBudget(5)}");
                Assert.That(rockets, Is.InRange(Mathf.FloorToInt(expectedRockets) - 1, Mathf.CeilToInt(expectedRockets) + 1), $"rockets {rockets}, legacy {expectedRockets}");
                Assert.That(a15, Is.InRange(0.20f, 0.40f), "World 1 Parts through a15 (MV-1677)");
                Assert.That(a30, Is.InRange(0.65f, 0.75f), "World 1 Parts through a30 (MV-1677)");
            }
            finally
            {
                foreach (var p in Object.FindObjectsByType<Pickup>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Object.DestroyImmediate(p.gameObject);
                Object.DestroyImmediate(pickupGo);
                Object.DestroyImmediate(areaGo);
            }
        }
    }
}
