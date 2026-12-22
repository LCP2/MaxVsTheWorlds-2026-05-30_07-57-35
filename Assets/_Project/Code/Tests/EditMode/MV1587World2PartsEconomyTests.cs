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
    /// MV-1587 (Lee, 10 Dec, World 2 at a27): the world paid out far more Parts than the RIG costs. Tier 2 (resolved values):
    /// the model's World 2 total / coverage against FullUpgradeCostFor, and the Parts a28 really pays through
    /// <c>PickupDirector.OnRobotDied</c> when 3x its garrison's large kills die (twins). Guards MV-1587.
    /// </summary>
    public sealed class MV1587World2PartsEconomyTests
    {
        [SetUp] public void SetUp() { PickupWallet.Reset(); DevTuning.Reset(); RigBoard.ResetForTests(); }
        [TearDown] public void TearDown() { PickupWallet.Reset(); DevTuning.Reset(); RigBoard.ResetForTests(); }

        [Test]
        public void World2Parts_TotalAbout105PercentOfFullUpgrade_Even_AndAnAreaNeverPaysPastItsBudget()
        {
            int w2 = WorldCatalog.IndexOf(WorldIds.Stormdrain);
            WorldEconomyModel m = WorldEconomyModel.Compute(w2);
            float full = m.FullUpgradeCost;
            float lateShare = (m.CumulativeThrough(31) - m.CumulativeThrough(21)) / full;
            Debug.Log($"[MV-1587] full {full}, total {m.TotalParts / full:P1}, a10 {m.CoverageThrough(10):P1}, a21 {m.CoverageThrough(21):P1}, a22-a31 {lateShare:P1}");
            RigBoard.ResetForTests();

            // MV-1677 (supersedes MV-1663/MV-1672's full upgrade): scarce - a15 22-35%, a30 65-75%.
            Assert.That(m.CoverageThrough(15), Is.InRange(0.22f, 0.35f), $"World 2 Parts through a15 vs full-upgrade cost {full}");
            Assert.That(m.CoverageThrough(30), Is.InRange(0.65f, 0.75f), $"World 2 Parts through a30 vs full-upgrade cost {full}");

            // a28 with 3x its garrison's large kills (replicator twins): pays no more than its budget.
            WorldDefinition row = WorldCatalog.Get(w2);
            int large = WorldLibrary.Load(row.ConfigKey).SolveComposition(28).LargeCount;
            var pickupGo = new GameObject("PickupDirector");
            var areaGo = new GameObject("AreaAccumulationDirector");
            try
            {
                var director = pickupGo.AddComponent<PickupDirector>();
                var areaDirector = areaGo.AddComponent<AreaAccumulationDirector>();
                areaDirector.ConfigureWorld(null, w2);
                areaDirector.SetCurrentArea(28);
                ((Dictionary<int, int>)typeof(AreaAccumulationDirector).GetField("_largeCountByArea", BindingFlags.NonPublic | BindingFlags.Instance)
                    .GetValue(areaDirector))[28] = large;
                MethodInfo died = typeof(PickupDirector).GetMethod("OnRobotDied", BindingFlags.NonPublic | BindingFlags.Instance);
                for (int i = 0; i < large * 3; i++) died.Invoke(director, new object[] { new Vector3(i, 0f, 0f), EnemyKind.Bruiser });
                var paid = (Dictionary<int, int>)typeof(PickupDirector).GetField("_areaKillPaid", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(director);
                paid.TryGetValue(28, out int a28Paid);
                float budget = row.KillBudget(28);
                Assert.That(a28Paid, Is.InRange(budget - 2f, budget), $"a28 paid {a28Paid} Parts from {large * 3} kills; budget {budget}");
            }
            finally
            {
                Object.DestroyImmediate(pickupGo);
                Object.DestroyImmediate(areaGo);
            }
        }
    }
}
