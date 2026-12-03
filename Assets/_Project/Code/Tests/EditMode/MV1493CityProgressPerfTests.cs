using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;
using MaxWorlds.Pickups;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1493 - ONE test (MV-465 Rule 1), Tier 2 resolved values. Soak: the real City is built through MapRuntime.Build, then
    /// areas a1..a18 are entered and cleared in order - robots drawn from the director's own pool, stamped to the area, and
    /// killed through the normal death path (RobotEnemy.TakeDamage -> Die -> pooled). After each area the harness simulates
    /// one second of every Parts Cache's Tick (each area also holds a live relay, so its cache stays sealed and keeps polling) (5 x 0.2 s, the census interval) and samples (a) the scene-wide scans made in
    /// that second (SceneScan.Count) and (b) every GameObject in the scene including inactive.
    ///   - scene-wide scans per simulated second after a18 are &lt;= those after a1;
    ///   - total GameObjects (inactive included) after a18 are &lt;= 1.15x those after a3.
    /// Fails on the base commit 65abea2: SceneScan does not exist (the test does not compile); the base census made three
    /// scene-wide scans per sealed populated cache per 0.2 s, so after a18 it ran ~3 x 18 scans/census-tick vs 3 after a1.
    /// </summary>
    public sealed class MV1493CityProgressPerfTests
    {
        private static readonly BindingFlags NonPublicInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private const int Areas = 18;
        private const int RobotsPerArea = 8;

        private GameObject _host, _areaGo;
        private AreaAccumulationDirector _area;

        [SetUp]
        public void SetUp()
        {
            LogAssert.ignoreFailingMessages = true;
            RobotEnemy.ResetRegistry();
            foreach (var a in Object.FindObjectsByType<AreaAccumulationDirector>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(a.gameObject);
            foreach (var r in Object.FindObjectsByType<RobotEnemy>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(r.gameObject);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var r in Object.FindObjectsByType<RobotEnemy>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(r.gameObject);
            GameObject bodies = GameObject.Find("Area Robots");   // the director's pool root is not its child; a later fixture's Find must not hit ours
            if (bodies != null) Object.DestroyImmediate(bodies);
            if (_areaGo != null) Object.DestroyImmediate(_areaGo);
            if (_host != null) Object.DestroyImmediate(_host);
            RobotEnemy.ResetRegistry();
        }

        private static int SceneObjectCount() =>
            Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;

        [Test]
        public void CitySoak_A1ToA18_ScansPerSecondAndObjectCountDoNotGrowWithProgress()
        {
            int city = WorldCatalog.IndexOf(WorldIds.City);
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string why), why);
            _host = new GameObject("MV1493 Host");
            MapRuntime.Build(map, _host.transform);

            _areaGo = new GameObject("MV1493 Area Accumulation");
            _area = _areaGo.AddComponent<AreaAccumulationDirector>();
            _area.ConfigureWorld(null, city);
            var filled = (HashSet<int>)typeof(AreaAccumulationDirector).GetField("_filledAreas", NonPublicInstance).GetValue(_area);
            EnemyArchetype archetype = EnemyArchetype.For(EnemyKind.Rusher, cfg);
            MethodInfo onEnable = typeof(RobotEnemy).GetMethod("OnEnable", NonPublicInstance);

            // One live producer (a relay) per area, built up front so the object count is not the harness's doing: it keeps that
            // area's Parts Cache SEALED for the rest of the soak, which is what a cache that never unseals does in a real run.
            for (int area = 1; area <= Areas; area++)
            {
                var relayGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                relayGo.transform.position = new Vector3(91234f + area * 6f, 0f, -48765f);
                relayGo.transform.localScale = new Vector3(2f, 1.5f, 2f);
                relayGo.transform.SetParent(_host.transform, true);
                var relay = relayGo.AddComponent<Replicator>();
                relay.Build();
                relay.SetAreaIndex(area);
            }

            var scans = new List<int>();
            var objects = new List<int>();
            var live = new List<int>();
            PartsCache[] caches = PartsCache.All.ToArray();

            for (int area = 1; area <= Areas; area++)
            {
                filled.Add(area);
                var robots = new List<RobotEnemy>();
                for (int i = 0; i < RobotsPerArea; i++)
                {
                    RobotEnemy e = _area.TakeForSplit(EnemyKind.Rusher, archetype);
                    e.gameObject.SetActive(true);
                    onEnable.Invoke(e, null);
                    e.SetAreaIndex(area);
                    robots.Add(e);
                }
                foreach (PartsCache c in caches) { c.InvalidateCensus(); c.Tick(0.2f); }   // populated, robots alive: sealed

                // clear the area through the normal death path
                foreach (RobotEnemy e in robots)
                    e.TakeDamage(new DamageInfo(1_000_000f, e.transform.position, Vector3.forward, Team.Player));

                // one simulated second of the world's caches + the director's per-area count
                SceneScan.ResetCount();
                for (int t = 0; t < 5; t++)
                {
                    foreach (PartsCache c in caches) { c.InvalidateCensus(); c.Tick(0.2f); }
                    _area.ActiveCountForArea(area);
                }
                scans.Add(SceneScan.Count);
                objects.Add(SceneObjectCount());
                live.Add(RobotEnemy.Active.Count(r => r != null && r.IsAlive));
            }

            TestContext.Out.WriteLine("area, scans/s, gameObjects, liveRobots");
            for (int i = 0; i < Areas; i++) TestContext.Out.WriteLine($"a{i + 1}, {scans[i]}, {objects[i]}, {live[i]}");

            Assert.LessOrEqual(scans[Areas - 1], scans[0], $"scene-wide scans per simulated second: a18 {scans[Areas - 1]} vs a1 {scans[0]}");
            Assert.LessOrEqual(objects[Areas - 1], objects[2] * 1.15f, $"GameObjects incl. inactive: a18 {objects[Areas - 1]} vs a3 {objects[2]} x1.15");
        }
    }
}
