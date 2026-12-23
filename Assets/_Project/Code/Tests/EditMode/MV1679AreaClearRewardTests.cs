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
    /// MV-1679 (Lee, 23 Dec: "batches of parts appear out of nowhere and move to Max as if he has magneto"): clearing World 1 area 5
    /// with Parts left in its budget raises the "AREA CLEARED +N PARTS" banner with the right N, spawns the burst within 2.5 m of
    /// Max (the last kill was 60 m away), and the wallet gains N within 1.0 s.
    /// </summary>
    public sealed class MV1679AreaClearRewardTests
    {
        [SetUp] public void SetUp() { PickupWallet.Reset(); DevTuning.Reset(); RigBoard.ResetForTests(); AreaThreat.ResetCache(); }
        [TearDown] public void TearDown() { PickupWallet.Reset(); DevTuning.Reset(); RigBoard.ResetForTests(); AreaThreat.ResetCache(); }

        [Test]
        public void AreaClear_BannerNamesBurst_BurstRingsMax_WalletGainsWithinOneSecond()
        {
            DevTuning.PowerCellCapacity = 200f;   // room in the wallet: a banked-out wallet legitimately leaves Parts on the floor (MV-1553)
            WorldDefinition row = WorldCatalog.Get(0);
            var pickupGo = new GameObject("PickupDirector");
            var areaGo = new GameObject("AreaAccumulationDirector");
            var maxGo = new GameObject("Max") { tag = "Player" };
            maxGo.transform.position = new Vector3(5f, 0f, 5f);
            try
            {
                var director = pickupGo.AddComponent<PickupDirector>();
                var areaDirector = areaGo.AddComponent<AreaAccumulationDirector>();
                areaDirector.ConfigureWorld(null, 0);
                areaDirector.SetCurrentArea(5);
                typeof(PickupDirector).GetMethod("OnRobotDied", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(director, new object[] { new Vector3(65f, 0f, 5f), EnemyKind.Heavy });
                var paid = (System.Collections.Generic.Dictionary<int, int>)typeof(PickupDirector)
                    .GetField("_areaKillPaid", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(director);
                paid.TryGetValue(5, out int paidSoFar);
                int owed = Mathf.FloorToInt(row.KillBudget(5)) - paidSoFar;
                Assert.Greater(owed, 0, "area 5 must have budget left after one kill");

                int before = PickupWallet.PowerCells;   // after the kill's own (<= 2 Part) drop is placed, before the burst
                var killDrops = new System.Collections.Generic.HashSet<Pickup>(
                    Object.FindObjectsByType<Pickup>(FindObjectsInactive.Include, FindObjectsSortMode.None));
                int n = director.ResolveAreaClearBursts();
                Assert.AreEqual(owed, n, "burst pays what the budget still owed");
                Assert.IsNotNull(director.AreaClearBanner, "banner raised");
                Assert.AreEqual($"AREA CLEARED +{owed} PARTS", director.AreaClearBanner.Text);
                Assert.AreEqual(PickupDirector.AreaClearBannerSeconds, director.AreaClearBanner.DurationSeconds, 1e-4f);

                foreach (var p in Object.FindObjectsByType<Pickup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (killDrops.Contains(p)) continue;
                    Vector3 d = p.transform.position - maxGo.transform.position; d.y = 0f;
                    Assert.LessOrEqual(d.magnitude, 2.5f + 1e-3f, "burst starts within 2.5 m of Max");
                }

                for (int i = 0; i < 100; i++) director.Tick(0.01f);   // 1.0 s
                Assert.AreEqual(owed, PickupWallet.PowerCells - before, "wallet gains the burst's Parts within 1.0 s");
            }
            finally
            {
                foreach (var p in Object.FindObjectsByType<Pickup>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Object.DestroyImmediate(p.gameObject);
                var banner = Object.FindFirstObjectByType<MaxWorlds.UI.WaveBanner>();
                if (banner != null) banner.DestroySelf();
                Object.DestroyImmediate(pickupGo);
                Object.DestroyImmediate(areaGo);
                Object.DestroyImmediate(maxGo);
            }
        }
    }
}
