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
    /// MV-1673: ONE test. City a17: a sentinel's DPS (shot damage / fire interval) at u_dmg 15 equals Max's modelled primary DPS
    /// (recomputed here from the economy and the RIG board), at u_dmg 0 equals 15% of it; a u_hp 5 sentinel at a30 has
    /// HP 270 x damageMult(a30); with every RIG node maxed a Parts Cache burst pays 20 Parts and a robot kill pays none.
    /// </summary>
    public sealed class MV1673SentinelScalingTests
    {
        [SetUp] public void SetUp() { PickupWallet.Reset(); DevTuning.Reset(); AreaThreat.ResetCache(); RigBoard.ResetForTests(); }
        [TearDown] public void TearDown() { PickupWallet.Reset(); DevTuning.Reset(); AreaThreat.ResetCache(); RigBoard.ResetForTests(); }

        private static int Parts(Transform root)
        {
            int parts = 0;
            foreach (Pickup p in root.GetComponentsInChildren<Pickup>())
                parts += p.Kind == PickupKind.Supercell ? PickupWallet.SupercellCellValue : p.Kind == PickupKind.PowerCell ? 1 : 0;
            return parts;
        }

        [Test]
        public void SentinelDamageAndHp_ScaleWithArea_AndMaxedRigCachePays20()
        {
            int city = WorldCatalog.IndexOf(WorldIds.City);

            // Independent of AreaThreat: economy -> RIG levels at the end of a17 -> primary dps.
            WorldEconomyModel economy = WorldEconomyModel.Compute(city);
            MaxPowerModel.BoardLevels(city, out string[] ids, out int[] start, out int[] max);
            float u = Mathf.Clamp01(economy.CumulativeThrough(17) / economy.FullUpgradeCost);
            float primaryDps = MaxPowerModel.PrimaryDamagePerSecond(city, MaxPowerModel.LevelsAt(ids, start, max, u));
            Assert.Greater(primaryDps, 0f);
            RigBoard.ResetForTests();

            float interval = AbilityTuning.DefaultSentinelFireInterval;
            float dps15 = AreaThreat.SentinelDamagePerShot(city, 17, 15) / interval;
            float dps0 = AreaThreat.SentinelDamagePerShot(city, 17, 0) / interval;
            Assert.AreEqual(primaryDps, dps15, primaryDps * 0.01f, "u_dmg 15 sentinel dps = Max's primary dps at a17");
            Assert.AreEqual(0.15f * primaryDps, dps0, primaryDps * 0.0015f, "u_dmg 0 sentinel dps = 15% of it");

            float hp = AreaThreat.SentinelMaxHp(city, 30, 5);
            Assert.AreEqual(270f * AreaThreat.DamageMultiplier(city, 30), hp, 0.01f * hp, "u_hp 5 sentinel at a30");

            // Fully maxed RIG on the City board.
            WorldDefinition row = WorldCatalog.Get(city);
            RigBoard.UseLoadout(city, row.PrimaryWeapon, row.SecondaryWeapon);
            var levels = new Dictionary<string, int>();
            foreach (string id in RigBoard.AllIds) levels[id] = RigBoard.MaxLevel(id);
            RigState.RestoreSnapshot(levels, RigBoard.AllCategoryIds);
            Assert.IsTrue(RigState.AllNodesMaxed(), "fixture: every node maxed");

            var pickupGo = new GameObject("PickupDirector");
            var areaGo = new GameObject("AreaAccumulationDirector");
            try
            {
                var director = pickupGo.AddComponent<PickupDirector>();
                var areaDirector = areaGo.AddComponent<AreaAccumulationDirector>();
                areaDirector.ConfigureWorld(null, city);
                areaDirector.SetCurrentArea(17);
                director.SpawnCacheBurst(Vector3.zero, 7);
                Assert.AreEqual(20, Parts(pickupGo.transform), "a maxed-RIG Parts Cache burst pays exactly 20 Parts");

                int before = Parts(pickupGo.transform);
                MethodInfo died = typeof(PickupDirector).GetMethod("OnRobotDied", BindingFlags.NonPublic | BindingFlags.Instance);
                for (int i = 0; i < 40; i++) died.Invoke(director, new object[] { new Vector3(i, 0f, 5f), EnemyKind.Brute });
                Assert.AreEqual(before, Parts(pickupGo.transform), "robot kills pay no Parts once maxed");
            }
            finally
            {
                Object.DestroyImmediate(pickupGo);
                Object.DestroyImmediate(areaGo);
            }
        }
    }
}
