using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1490: Lee's V11 sheet is the City master map (a1-a8 re-authored). One test (Rule 1), failing on
    /// the pre-change main af239d1. Tier 2: loads and validates the real City, builds it through
    /// MapRuntime.Build and measures BUILT objects (cover colliders, relay, repair bays, canisters) plus the
    /// robots the real garrison seeding path spawned in a8.
    /// </summary>
    public sealed class MV1490CityV11A1toA8Tests
    {
        private static readonly MethodInfo UpdateMethod =
            typeof(AreaAccumulationDirector).GetMethod("Update", BindingFlags.NonPublic | BindingFlags.Instance);

        private GameObject _host, _areaGo, _playerGo;
        private Camera[] _suppressed;

        [SetUp]
        public void SetUp()
        {
            DevTuning.Reset();
            RobotEnemy.ResetRegistry();
            FactoryExitZones.ResetForTests();
            DormantWakeScheduler.ResetForTests();
            _suppressed = CameraTestUtil.SuppressAmbientMainCameras();
        }

        [TearDown]
        public void TearDown()
        {
            GameObject bodies = GameObject.Find("Area Robots");
            if (bodies != null) Object.DestroyImmediate(bodies);
            if (_playerGo != null) Object.DestroyImmediate(_playerGo);
            if (_areaGo != null) Object.DestroyImmediate(_areaGo);
            if (_host != null) Object.DestroyImmediate(_host);
            CameraTestUtil.RestoreAmbientMainCameras(_suppressed);
            RobotEnemy.ResetRegistry();
            FactoryExitZones.ResetForTests();
            DormantWakeScheduler.ResetForTests();
            DevTuning.Reset();
        }

        private static bool Near(Vector3 p, float x, float z) =>
            Mathf.Abs(p.x - x) <= 0.05f && Mathf.Abs(p.z - z) <= 0.05f;

        [Test]
        public void CityV11_BuildsTheReauthoredA1toA8()
        {
            WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsNotNull(city, "city_config.json failed to load");
            Assert.IsTrue(WorldMapLoader.TryLoad(city, out MapData map, out string loadReason), loadReason);
            Assert.IsTrue(MapValidation.Validate(map, out string valReason), valReason);

            _host = new GameObject("MV1490 Host");
            MapBuild built = MapRuntime.Build(map, _host.transform);
            Physics.SyncTransforms();

            // a2: the breakable wall at x=25 (two 1x6 m pieces).
            Rect a2 = city.Area("a2").Footprint;
            var a2Breakable = built.Cover.Where(p => p.Body != null && p.Body.GetComponent<DestructibleCover>() != null
                && a2.Contains(new Vector2(p.Body.transform.position.x, p.Body.transform.position.z))).ToList();
            foreach (float z in new[] { 62.0f, 69.0f })
                Assert.IsTrue(a2Breakable.Any(p =>
                {
                    Collider c = p.Body.GetComponent<Collider>();
                    return c != null && Near(c.bounds.center, 28.5f, z);
                }), "no a2 breakable cover collider centred on (28.5, " + z + ")");

            Assert.IsTrue(built.Replicators.Any(r => r.name.Contains("a4_rep1") && Near(r.transform.position, 54f, 88f)),
                "a4 relay not built at (54, 88)");
            Assert.IsTrue(built.RepairBays.Any(b => Near(b.transform.position, 28.5f, 98.5f)), "no repair bay at (28.5, 98.5)");
            Assert.IsTrue(built.RepairBays.Any(b => Near(b.transform.position, 55.5f, 177.5f)), "no repair bay at (55.5, 177.5)");

            Rect a3 = city.Area("a3").Footprint;
            Assert.AreEqual(16, built.Canisters.Count(c => // MV-1645: City V17 a3
                a3.Contains(new Vector2(c.transform.position.x, c.transform.position.z))), "a3 built canister count");

            DevTuning.MaxActiveRobots = 1f;
            _areaGo = new GameObject("Area Accumulation");
            var director = _areaGo.AddComponent<AreaAccumulationDirector>();
            director.ConfigureWorld(city);
            director.Configure(map, built.Cover);

            _playerGo = new GameObject("Player") { tag = "Player" };
            _playerGo.transform.position = new Vector3(map.Zone("area1").x, 0.5f, map.Zone("area1").z);
            UpdateMethod.Invoke(director, null);
            for (int index = 2; index <= 8; index++)
            {
                MapZone z = map.Zone("area" + index);
                _playerGo.transform.position = new Vector3(z.x, 0.5f, z.z);
                UpdateMethod.Invoke(director, null);
                director.EnterArea(index);
            }
            Object.DestroyImmediate(_playerGo);
            _playerGo = null;

            // MV-1658: gate-side placement re-deals WHICH robot stands on each authored position, so the 8 authored
            // ArcStriker positions in x<50, z>170 are each held by some robot, and a8 still fields 8 ArcStrikers.
            RobotEnemy[] a8 = Object.FindObjectsByType<RobotEnemy>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(r => r.AreaIndex == 8).ToArray();
            Assert.AreEqual(8, a8.Count(r => r.transform.position.x < 50f && r.transform.position.z > 170f),
                "a8 robots in x<50, z>170");
            Assert.AreEqual(8, a8.Count(r => r.Kind == EnemyKind.ArcStriker), "a8 ArcStriker robots");
        }
    }
}
