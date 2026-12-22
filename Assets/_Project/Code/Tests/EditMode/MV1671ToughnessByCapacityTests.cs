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
    /// MV-1671: toughness by capacity. ONE test: in each of the five worlds a Bruiser and a Brute (built the way the directors
    /// build them, <c>EnemyArchetype.For</c> then <c>AreaThreat.Apply</c>) and a shed (built through <c>MapRuntime.Build</c>) at
    /// a1 and a30 have max HP == share x <c>MaxPowerModel.FullLoadoutDamage</c> (+-1%), the full-loadout damage being recomputed
    /// here straight from the economy and the RIG board; and retuning <c>dials.toughnessShares.medium</c> a30 to 24% moves the City
    /// a30 Bruiser to 24% of that world's full loadout.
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
        public void SetUp() { DevTuning.Reset(); AreaThreat.ResetCache(); RigBoard.ResetForTests(); }

        [TearDown]
        public void TearDown() { DevTuning.Reset(); AreaThreat.ResetCache(); RigBoard.ResetForTests(); }

        // Independent of AreaThreat: the economy -> RIG levels -> full-loadout damage at the end of an area.
        private static float FullLoadout(int world, int area)
        {
            RigBoard.Selection live = RigBoard.CaptureSelection();
            try
            {
                WorldEconomyModel economy = WorldEconomyModel.Compute(world);
                MaxPowerModel.BoardLevels(world, out string[] ids, out int[] start, out int[] max);
                // MV-1677: toughness is modelled on a FOCUSED build (greedy damage per Part), not the even spread.
                var focused = MaxPowerModel.FocusedLevelsByArea(world, economy, ids, start);
                MaxPowerModel.BoardLevels(world, out ids, out start, out max);
                return MaxPowerModel.FullLoadoutDamage(world, focused[area]);
            }
            finally { RigBoard.RestoreSelection(live); }
        }

        private static float Share(float s1, float s30, int area, int areaCount) => Mathf.Lerp(s1, s30, (area - 1f) / (areaCount - 1f));

        [Test]
        public void RobotAndShedHealth_IsAShareOfMaxsFullLoadout_InEveryWorld_AndTheSharesDialRetunesIt()
        {
            for (int w = 0; w < WorldCatalog.Count; w++)
            {
                WorldDefinition row = WorldCatalog.Get(w);
                WorldConfig cfg = WorldLibrary.Load(row.ConfigKey);
                int n = cfg.dials.areaCount;
                Assert.IsTrue(WorldMapLoader.TryLoad(Fixture(cfg.world), out MapData map, out string why), why);
                Assert.AreEqual(w, map.worldIndex, $"{row.Id}: the fixture must resolve to its own world");

                var root = new GameObject("MV1671 Probe Root");
                try
                {
                    LogAssert.ignoreFailingMessages = true;
                    MapBuild built = MapRuntime.Build(map, root.transform);
                    var log = new List<string>();
                    foreach (int a in new[] { 1, 15, 17, 30 })
                    {
                        float fdl = FullLoadout(w, a);
                        Assert.Greater(fdl, 0f, $"{row.Id} a{a}: full-loadout damage");
                        float bruiser = AreaThreat.Apply(EnemyArchetype.For(EnemyKind.Bruiser, cfg), cfg, w, a).MaxHealth;
                        float brute = AreaThreat.Apply(EnemyArchetype.For(EnemyKind.Brute, cfg), cfg, w, a).MaxHealth;
                        float shed = a != 1 && a != 30 ? 0f : built.Actors[$"a{a}_shed"].GetComponent<MowerHutch>().MaxHealth;
                        log.Add($"a{a}: FullLoadoutDamage={fdl:F0} Bruiser={bruiser:F0} Brute={brute:F0} Shed={(a != 1 && a != 30 ? "-" : shed.ToString("F0"))}");
                        Assert.AreEqual(Share(0.12f, 0.18f, a, n) * fdl, bruiser, Share(0.12f, 0.18f, a, n) * fdl * 0.01f, $"{row.Id} a{a} Bruiser");
                        Assert.AreEqual(Share(0.30f, 0.40f, a, n) * fdl, brute, Share(0.30f, 0.40f, a, n) * fdl * 0.01f, $"{row.Id} a{a} Brute");
                        if (a == 1 || a == 30)
                            Assert.AreEqual(Share(0.40f, 0.55f, a, n) * fdl, shed, Share(0.40f, 0.55f, a, n) * fdl * 0.01f, $"{row.Id} a{a} Shed");
                    }
                    Debug.Log($"[MV-1671] {row.Id}: " + string.Join(" | ", log));
                }
                finally
                {
                    LogAssert.ignoreFailingMessages = false;
                    Object.DestroyImmediate(root);
                }
            }

            int city = WorldCatalog.IndexOf(WorldIds.City);
            WorldConfig cityCfg = WorldLibrary.Load(WorldLibrary.City);
            float cityFdl = FullLoadout(city, cityCfg.dials.areaCount);
            AreaThreat.SharesFor(city).medium[1] = 0.24f;
            float retuned = AreaThreat.Apply(EnemyArchetype.For(EnemyKind.Bruiser, cityCfg), cityCfg, city, cityCfg.dials.areaCount).MaxHealth;
            Assert.AreEqual(0.24f * cityFdl, retuned, 0.24f * cityFdl * 0.01f, "City a30 Bruiser after medium a30 = 24%");
        }
    }
}
