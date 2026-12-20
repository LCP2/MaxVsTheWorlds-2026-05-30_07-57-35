using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1662: devices scale per area like robots. ONE test: a hand-built map that names the real City world (the City authors no
    /// shed, so the fixture stands one shed with a Laser fitting and one pylon in a1 and in a30) is built through
    /// <c>MapRuntime.Build</c>; each device's resolved max health equals its authored health x <c>AreaThreat.HealthMultiplier</c>
    /// for its own area (a1 = authored), and the a30 Laser fitting's resolved DPS equals 18 x <c>AreaThreat.DamageMultiplier(a30)</c>.
    /// </summary>
    public sealed class MV1662DeviceThreatTests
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

        [Test]
        public void ShedLaserFittingAndPylon_ScaleWithTheirAreasThreat_AndLaserDpsWithDamageMult()
        {
            int city = WorldCatalog.IndexOf(WorldIds.City);
            string cityName = WorldLibrary.Load(WorldLibrary.City).world;
            Assert.IsTrue(WorldMapLoader.TryLoad(Fixture(cityName), out MapData map, out string why), why);
            Assert.AreEqual(city, map.worldIndex, "the fixture must resolve to the City world");

            // City's default damageMult is ~1 (Max's effective health barely grows there), so run the live damage-ramp dial at 1.5
            // to make the a30 Laser DPS differ from authored.
            DevTuning.ThreatDamageRampEnd = 1.5f;
            var root = new GameObject("MV1662 Probe Root");
            try
            {
                LogAssert.ignoreFailingMessages = true;
                MapBuild built = MapRuntime.Build(map, root.transform);

                float hm30 = AreaThreat.HealthMultiplier(city, 30), dm30 = AreaThreat.DamageMultiplier(city, 30);
                Assert.Greater(hm30, 2f, "the City a30 health multiplier must be well above 1 or the test proves nothing");

                foreach (int area in new[] { 1, 30 })
                {
                    float hm = AreaThreat.HealthMultiplier(city, area);
                    MowerHutch shed = built.Actors[$"a{area}_shed"].GetComponent<MowerHutch>();
                    Pylon pylon = built.Actors[$"a{area}_pylon"].GetComponent<Pylon>();
                    ShedFitting laser = built.Actors[$"a{area}_shed"].GetComponentInChildren<ShedFitting>();
                    Assert.IsNotNull(laser, $"a{area} Laser fitting");
                    Debug.Log($"[MV-1662] a{area}: healthMult={hm:F3} shed={shed.MaxHealth:F1} laser={laser.MaxHealth:F1} " +
                              $"pylon={pylon.MaxHealth:F1} laserDps={laser.LaserDpsResolved:F2}");

                    Assert.AreEqual(shed.AuthoredMax * hm, shed.MaxHealth, 1f, $"a{area} shed max health");
                    Assert.AreEqual(ShedFitting.StatsFor(ShedFittingKind.Laser).Hp * hm, laser.MaxHealth, 1f, $"a{area} Laser fitting max health");
                    Assert.AreEqual(240f * hm, pylon.MaxHealth, 1f, $"a{area} pylon max health");
                    float dm = AreaThreat.DamageMultiplier(city, area);
                    Assert.AreEqual(18f * dm, laser.LaserDpsResolved, 0.1f, $"a{area} Laser DPS");
                    if (area == 1)
                    {
                        Assert.AreEqual(474.75f, shed.MaxHealth, 1f, "a1 shed is the authored value");
                        Assert.AreEqual(180f, laser.MaxHealth, 1f, "a1 Laser fitting is the authored value");
                        Assert.AreEqual(240f, pylon.MaxHealth, 1f, "a1 pylon is the authored value");
                        Assert.AreEqual(18f, laser.LaserDpsResolved, 0.1f, "a1 Laser DPS is the authored value");
                    }
                }
                Assert.Greater(dm30, 1.4f, "a30 damage multiplier must be above 1 with the damage ramp dial at 1.5");
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
                Object.DestroyImmediate(root);
            }
        }
    }
}
