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
    /// MV-1690 (Lee, 29 Dec: "W1 is not dropping enough ammo"). Tier 2: through the real OnRobotDied with the played world
    /// set to World 1 and a fixed legacy roll of 1, 10 Bruiser kills drop 10 PowerCellSecondary (base: 3, a third) and
    /// 10 Rusher kills (a small kind - Bolter is IsLarge) drop exactly 2 (base: 0). Guards MV-1690.
    /// </summary>
    public sealed class MV1690World1AmmoDropTests
    {
        [SetUp] public void SetUp() { PickupWallet.Reset(); DevTuning.Reset(); RigBoard.ResetForTests(); }
        [TearDown] public void TearDown() { PickupWallet.Reset(); DevTuning.Reset(); RigBoard.ResetForTests(); }

        private static int SecondaryAfterKills(EnemyKind kind, int kills)
        {
            var pickupGo = new GameObject("PickupDirector");
            var areaGo = new GameObject("AreaAccumulationDirector");
            try
            {
                var director = pickupGo.AddComponent<PickupDirector>();
                areaGo.AddComponent<AreaAccumulationDirector>().ConfigureWorld(null, 0);   // played world = World 1
                DevTuning.CellsPerLargeKill = 1f;                                           // fixed legacy roll
                MethodInfo died = typeof(PickupDirector).GetMethod("OnRobotDied", BindingFlags.NonPublic | BindingFlags.Instance);
                for (int i = 0; i < kills; i++) died.Invoke(director, new object[] { new Vector3(i, 0f, 0f), kind });
                var live = (List<Pickup>)typeof(PickupDirector).GetField("_live", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(director);
                return live.FindAll(p => p.Kind == PickupKind.PowerCellSecondary).Count;
            }
            finally
            {
                foreach (var p in Object.FindObjectsByType<Pickup>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Object.DestroyImmediate(p.gameObject);
                Object.DestroyImmediate(pickupGo);
                Object.DestroyImmediate(areaGo);
            }
        }

        [Test]
        public void World1_TenBruisers_DropTripleBase_TenRushers_DropTwo()
        {
            Assert.That(SecondaryAfterKills(EnemyKind.Bruiser, 10), Is.EqualTo(10), "10 Bruisers: base third gave 3, World 1 now pays the full roll");
            foreach (var p in Object.FindObjectsByType<Pickup>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Object.DestroyImmediate(p.gameObject);
            Assert.That(SecondaryAfterKills(EnemyKind.Rusher, 10), Is.EqualTo(2), "10 Rushers (a real small kind; Bolter is IsLarge): one per five small kills");
        }
    }
}
