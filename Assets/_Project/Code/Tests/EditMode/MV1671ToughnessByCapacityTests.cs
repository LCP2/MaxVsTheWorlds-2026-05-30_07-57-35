using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1678 (retargets MV-1671): toughness by seconds-to-kill. ONE test: in each of the five worlds a Bruiser and a Brute (built the
    /// way the directors build them, <c>EnemyArchetype.For</c> then <c>AreaThreat.Apply</c>) and a shed (built through
    /// <c>MapRuntime.Build</c>) at a1/a15/a30 have max HP == primary DPS x min(TTK, cap x TankSeconds) (+-1%), DPS and tank seconds being
    /// recomputed here straight from the economy and the even-spread RIG board; and buying CAPACITY levels alone (live RigState) moves no HP. Logs every world's DPS, tank seconds and HPs.
    /// </summary>
    public sealed class MV1671ToughnessByCapacityTests
    {
        private static WorldConfig Fixture(string cityName) => new WorldConfig
        {
            world = cityName,
            dials = new WorldDials { areaCount = 30 },
            areas = new[]
            {
                new WorldArea { id = "stub", role = "entry", origin = new WorldAreaOrigin { x = -2f, z = -6f }, size = new WorldAreaSize { w = 4f, d = 6f } },
                new WorldArea
                {
                    id = "a1", index = 1, role = "shed", hasShed = true,
                    origin = new WorldAreaOrigin { x = -15f, z = 0f }, size = new WorldAreaSize { w = 30f, d = 30f },
                    shedFittings = "laser", shedFittingCount = 1,
                    sheds = new[] { new WorldShed { x = 0f, z = 15f } },
                    pylons = new[] { new WorldPylon { id = "a1_pylon", x = 8f, z = 8f } },
                },
                new WorldArea
                {
                    id = "a30", index = 30, role = "shed", hasShed = true,
                    origin = new WorldAreaOrigin { x = -15f, z = 30f }, size = new WorldAreaSize { w = 30f, d = 30f },
                    shedFittings = "laser", shedFittingCount = 1,
                    sheds = new[] { new WorldShed { x = 0f, z = 45f } },
                    pylons = new[] { new WorldPylon { id = "a30_pylon", x = 8f, z = 38f } },
                },
            },
            gates = new[]
            {
                new WorldGate
                {
                    id = "g0", width = 3f, opensWith = "start",
                    from = new WorldGateEndpoint { area = "stub", wall = "N", pos = 0.5f },
                    to = new WorldGateEndpoint { area = "a1", wall = "S", pos = 0.5f },
                },
                new WorldGate
                {
                    id = "g1", width = 3f, opensWith = "all-sheds-destroyed",
                    from = new WorldGateEndpoint { area = "a1", wall = "N", pos = 0.5f },
                    to = new WorldGateEndpoint { area = "a30", wall = "S", pos = 0.5f },
                },
            },
        };

        [SetUp]
        public void SetUp() { DevTuning.Reset(); AreaThreat.ResetCache(); RigBoard.ResetForTests(); RigState.Reset(); }

        [TearDown]
        public void TearDown() { DevTuning.Reset(); AreaThreat.ResetCache(); RigBoard.ResetForTests(); RigState.Reset(); }

        // Independent of AreaThreat: economy -> even-spread RIG levels -> primary dps and tank seconds at the end of an area.
        private static void Model(int world, int area, out float dps, out float tank)
        {
            RigBoard.Selection live = RigBoard.CaptureSelection();
            try
            {
                WorldEconomyModel economy = WorldEconomyModel.Compute(world, toughnessBasis: true);   // MV-1704: robots are sized from the frozen toughness basis
                MaxPowerModel.BoardLevels(world, out string[] ids, out int[] start, out int[] max);
                float u = Mathf.Clamp01(economy.CumulativeThrough(area) / economy.FullUpgradeCost);
                Dictionary<string, int> levels = MaxPowerModel.LevelsAt(ids, start, max, u);
                dps = MaxPowerModel.PrimaryDamagePerSecond(world, levels);
                tank = MaxPowerModel.TankSeconds(world, levels);
            }
            finally { RigBoard.RestoreSelection(live); }
        }

        private static float Expected(float dps, float tank, float[] d, int area, int areaCount) =>
            dps * Mathf.Min(Mathf.Lerp(d[0], d[1], (area - 1f) / (areaCount - 1f)), d[2] * tank);

        [Test]
        public void RobotAndShedHealth_IsPrimaryDpsTimesSecondsToKill_InEveryWorld_AndCapacityDoesNotMoveIt()
        {
            for (int w = 0; w < WorldCatalog.Count; w++)
            {
                WorldDefinition row = WorldCatalog.Get(w);
                WorldConfig cfg = WorldLibrary.Load(row.ConfigKey);
                int n = cfg.dials.areaCount;
                ToughnessTtk ttk = cfg.dials.toughnessTtk;   // MV-1689: World 1 carries its own (higher) robot ttk rows
                Assert.IsTrue(WorldMapLoader.TryLoad(Fixture(cfg.world), out MapData map, out string why), why);
                Assert.AreEqual(w, map.worldIndex, $"{row.Id}: the fixture must resolve to its own world");

                var root = new GameObject("MV1678 Probe Root");
                try
                {
                    LogAssert.ignoreFailingMessages = true;
                    MapBuild built = MapRuntime.Build(map, root.transform);
                    var log = new List<string>();
                    foreach (int a in new[] { 1, 15, 30 })
                    {
                        Model(w, a, out float dps, out float tank);
                        Assert.Greater(dps, 0f, $"{row.Id} a{a}: primary dps");
                        Assert.Greater(tank, 0f, $"{row.Id} a{a}: tank seconds");
                        float bruiser = AreaThreat.Apply(EnemyArchetype.For(EnemyKind.Bruiser, cfg), cfg, w, a).MaxHealth;
                        float brute = AreaThreat.Apply(EnemyArchetype.For(EnemyKind.Brute, cfg), cfg, w, a).MaxHealth;
                        float shed = a != 1 && a != 30 ? 0f : built.Actors[$"a{a}_shed"].GetComponent<MowerHutch>().MaxHealth;
                        log.Add($"a{a}: DPS={dps:F1} TankSeconds={tank:F1} Bruiser={bruiser:F0} Brute={brute:F0} Shed={(a != 1 && a != 30 ? "-" : shed.ToString("F0"))}");
                        float rdps = AreaThreat.RobotPrimaryPowerAt(w, a);   // MV-1689: robots are sized to the world's toughnessPowerModel curve
                        float eb = Expected(rdps, tank, ttk.medium, a, n), er = Expected(rdps, tank, ttk.brute, a, n), es = Expected(dps, tank, ttk.shed, a, n);
                        Assert.AreEqual(eb, bruiser, eb * 0.01f, $"{row.Id} a{a} Bruiser");
                        Assert.AreEqual(er, brute, er * 0.01f, $"{row.Id} a{a} Brute");
                        if (a == 1 || a == 30)
                            Assert.AreEqual(es, shed, es * 0.01f, $"{row.Id} a{a} Shed");

                        // Buying CAPACITY alone: the player's live RIG levels (tank / drain) must not move any HP.
                        string cap = row.PrimaryWeapon == WeaponCatalog.PrimaryKind.Rcda ? "p_flw" : "p_cap";
                        RigState.RestoreSnapshot(new Dictionary<string, int> { { cap, 5 } }, new string[0]);
                        AreaThreat.ResetCache();
                        Assert.AreEqual(bruiser, AreaThreat.Apply(EnemyArchetype.For(EnemyKind.Bruiser, cfg), cfg, w, a).MaxHealth, 0.01f, $"{row.Id} a{a}: capacity must not change Bruiser HP");
                        Assert.AreEqual(brute, AreaThreat.Apply(EnemyArchetype.For(EnemyKind.Brute, cfg), cfg, w, a).MaxHealth, 0.01f, $"{row.Id} a{a}: capacity must not change Brute HP");
                        Assert.AreEqual(es, AreaThreat.TargetHealth(w, a, ToughnessClass.Shed), es * 0.01f, $"{row.Id} a{a}: capacity must not change shed HP");
                        RigState.Reset();
                    }
                    Debug.Log($"[MV-1678] {row.Id}: " + string.Join(" | ", log));
                }
                finally
                {
                    LogAssert.ignoreFailingMessages = false;
                    Object.DestroyImmediate(root);
                }
            }
        }
    }
}
