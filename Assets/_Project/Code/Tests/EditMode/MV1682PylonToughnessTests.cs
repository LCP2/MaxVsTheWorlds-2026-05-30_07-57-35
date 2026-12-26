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
    /// MV-1682: a pylon's built HP comes from its own toughness row (5 s at area 1, 6.5 s at area 30, capped at 35% of a tank),
    /// not the gun row. A map naming the real World 1 stands one pylon in a1 and one in a30; each is built through
    /// <c>MapRuntime.Build</c> and its <c>Pylon.MaxHealth</c> is compared with primary dps x min(ttk, 0.35 x tank seconds).
    /// </summary>
    public sealed class MV1682PylonToughnessTests
    {
        private static WorldConfig Fixture(string worldName) => new WorldConfig
        {
            world = worldName,
            dials = new WorldDials { areaCount = 30 },
            areas = new[]
            {
                new WorldArea { id = "stub", role = "entry", origin = new WorldAreaOrigin { x = -2f, z = -6f }, size = new WorldAreaSize { w = 4f, d = 6f } },
                new WorldArea
                {
                    id = "a1", index = 1, role = "shed", hasShed = true,
                    origin = new WorldAreaOrigin { x = -15f, z = 0f }, size = new WorldAreaSize { w = 30f, d = 30f },
                    sheds = new[] { new WorldShed { x = 0f, z = 15f } },
                    pylons = new[] { new WorldPylon { id = "a1_pylon", x = 8f, z = 8f } },
                },
                new WorldArea
                {
                    id = "a30", index = 30, role = "shed", hasShed = true,
                    origin = new WorldAreaOrigin { x = -15f, z = 30f }, size = new WorldAreaSize { w = 30f, d = 30f },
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
        public void BuiltPylonHealth_FollowsThePylonRow_AtAreas1And30_AndHonoursTheTankCap()
        {
            int w1 = WorldCatalog.IndexOf(WorldIds.Backyard);
            string name = WorldLibrary.Load(WorldLibrary.World1).world;
            Assert.IsTrue(WorldMapLoader.TryLoad(Fixture(name), out MapData map, out string why), why);
            Assert.AreEqual(w1, map.worldIndex, "the fixture must resolve to World 1");

            var root = new GameObject("MV1682 Probe Root");
            try
            {
                LogAssert.ignoreFailingMessages = true;
                MapBuild built = MapRuntime.Build(map, root.transform);
                foreach ((int area, float ttk) in new[] { (1, 5.0f), (30, 6.5f) })
                {
                    Pylon pylon = built.Actors[$"a{area}_pylon"].GetComponent<Pylon>();
                    float dps = AreaThreat.PrimaryPowerAt(w1, area);
                    float tank = AreaThreat.TankSecondsAt(w1, area);
                    float expected = dps * Mathf.Min(ttk, 0.35f * tank);
                    Debug.Log($"[MV-1682] a{area}: pylon={pylon.MaxHealth:F1} expected={expected:F1} dps={dps:F2} tank={tank:F2}");
                    Assert.AreEqual(expected, pylon.MaxHealth, 0.5f, $"a{area} pylon max health");
                    Assert.LessOrEqual(pylon.MaxHealth, dps * 0.35f * tank + 0.5f, $"a{area} tank cap holds");
                }
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
                Object.DestroyImmediate(root);
            }
        }
    }
}
