using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1691: a World 1 shed's pylon lock dome is sized from the shed's RENDERED bounds (guns included), not its
    /// 2.25 m collider box - radius >= rendered horizontal half-extent + margin, top above the tallest renderer.
    /// The City relay (the reference look) keeps its legacy size: body half (1.0) + 1 m = 2.0 m.
    /// Fails on base c40927a/2e87ebb: <c>RelayDome.SizeFor</c> does not exist (CS0117); the old sizing gave the
    /// shed 2.13 m against rendered half-extent 2.33 m and a 2.13 m top against a 2.14 m laser dome.
    /// Tier 2 (resolved renderer bounds), one test. // Guards MV-1691
    /// </summary>
    public sealed class MV1691LockDomeSizingTests
    {
        private const float OriginX = 91000f;
        private const float OriginZ = 92000f;
        private GameObject _root;
        private Camera[] _suppressed;

        [SetUp] public void SetUp()
        {
            DevTuning.Reset(); EnemyNavigation.Reset();
            _suppressed = CameraTestUtil.SuppressAmbientMainCameras();
        }

        [TearDown] public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
            CameraTestUtil.RestoreAmbientMainCameras(_suppressed);
            EnemyNavigation.Reset(); DevTuning.Reset();
        }

        [Test]
        public void ShedLockDome_EnclosesRenderedBounds_CityRelayUnchanged_MV1691()
        {
            var cfg = new WorldConfig
            {
                world = "MV-1691 Test World",
                dials = new WorldDials { areaCount = 1, baseThreat = 0f, threatGrowth = 0f, pacingRhythm = new[] { 1f }, powerupCadence = 99 },
                areas = new[]
                {
                    new WorldArea { id = "stub", index = 0, role = "entry",
                        origin = new WorldAreaOrigin { x = OriginX - 2f, z = OriginZ - 6f }, size = new WorldAreaSize { w = 4f, d = 6f } },
                    new WorldArea { id = "a1", index = 1, role = "normal",
                        origin = new WorldAreaOrigin { x = OriginX - 15f, z = OriginZ }, size = new WorldAreaSize { w = 30f, d = 30f },
                        hasShed = true, shed = new WorldShed { id = "a1_shed", x = OriginX, z = OriginZ + 6f },
                        shedFittings = "laser", shedFittingCount = 4,
                        replicators = new[] { new WorldReplicator { id = "a1_rep", x = OriginX + 8f, z = OriginZ + 20f, capacity = 0 } } },
                },
                gates = new[] { new WorldGate { id = "g0", width = 3f, opensWith = "start",
                    from = new WorldGateEndpoint { area = "stub", wall = "N", pos = 0.5f },
                    to = new WorldGateEndpoint { area = "a1", wall = "S", pos = 0.5f } } },
            };
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string why), why);
            _root = new GameObject("MV-1691 Root");
            MapBuild built = MapRuntime.Build(map, _root.transform);
            Assert.AreEqual(1, built.Factories.Count, "setup failure: one shed");
            Assert.AreEqual(1, built.Replicators.Count, "setup failure: one replicator");

            MowerHutch shed = built.Factories[0];
            shed.Build();
            Assert.AreEqual(4, shed.Fittings.Count, "setup failure: four roof guns");

            // Independent measurement: every enabled renderer under the shed.
            Vector3 c = shed.transform.position;
            float half = 0f, top = float.MinValue;
            foreach (Renderer r in shed.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled) continue;
                Bounds b = r.bounds;
                half = Mathf.Max(half, b.max.x - c.x, c.x - b.min.x, b.max.z - c.z, c.z - b.min.z);
                top = Mathf.Max(top, b.max.y);
            }

            RelayDome.SizeFor(shed.transform, shed.Fittings, false, out _, out float groundY,
                out float radius, out float height);
            Assert.GreaterOrEqual(radius, half + RelayDome.RenderedMargin - 1e-3f,
                $"shed dome radius {radius:0.00} must enclose rendered half-extent {half:0.00} + margin");
            Assert.GreaterOrEqual(groundY + height, top + 0.5f - 1e-3f,
                $"shed dome top {groundY + height:0.00} must clear the tallest renderer {top:0.00} by 0.5 m");

            // AC4: the City relay keeps its original size (body half 1.0 + 1 m) and the colour constants are untouched.
            Replicator relay = built.Replicators[0];
            relay.Build();
            relay.ApplyCityRelaySkin();
            RelayDome.SizeFor(relay.transform, relay.Fittings, true, out _, out _, out float cityRadius, out float cityHeight);
            Assert.AreEqual(2.0f, cityRadius, 1e-3f, "City relay dome radius must stay 2.0 m");
            Assert.AreEqual(cityRadius, cityHeight, 1e-3f, "City relay dome stays a uniform sphere");
        }
    }
}
