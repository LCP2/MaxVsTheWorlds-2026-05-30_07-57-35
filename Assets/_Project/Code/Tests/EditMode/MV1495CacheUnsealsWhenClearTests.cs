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
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1495 - ONE test (MV-465 Rule 1), Tier 2 resolved values. Builds the real City, puts Max in a cache's area, parks one of
    /// that area's robots (what AreaAccumulationDirector does to resting robots out of reach), then kills every robot and the
    /// area's relay through the normal death paths. Asserts the parked robot is woken (active) by the cache's census while Max
    /// is in the area, that the cache reaches Unsealed within 0.5 s of the last death, and that no stray queue count remains.
    /// Fails on the base commit 1921a56: the parked robot stays deactivated, so it is never woken and never killed.
    /// </summary>
    public sealed class MV1495CacheUnsealsWhenClearTests
    {
        private static readonly BindingFlags NonPublicInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private GameObject _host, _areaGo;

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
            GameObject bodies = GameObject.Find("Area Robots");
            if (bodies != null) Object.DestroyImmediate(bodies);
            if (_areaGo != null) Object.DestroyImmediate(_areaGo);
            if (_host != null) Object.DestroyImmediate(_host);
            RobotEnemy.ResetRegistry();
        }

        [Test]
        public void ParkedRobotOfMaxsArea_IsWoken_AndCacheUnsealsWithin500ms_OfTheLastDeath()
        {
            int city = WorldCatalog.IndexOf(WorldIds.City);
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string why), why);
            _host = new GameObject("MV1495 Host");
            MapRuntime.Build(map, _host.transform);

            _areaGo = new GameObject("MV1495 Area Accumulation");
            var director = _areaGo.AddComponent<AreaAccumulationDirector>();
            director.ConfigureWorld(null, city);
            var filled = (HashSet<int>)typeof(AreaAccumulationDirector).GetField("_filledAreas", NonPublicInstance).GetValue(director);

            PartsCache cache = PartsCache.All.First(c => c.AreaIndex >= 2);
            int area = cache.AreaIndex;
            filled.Add(area);
            director.SetCurrentArea(area);   // Max is in the cache's area

            var relayGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            relayGo.transform.position = new Vector3(91234f, 0f, -48765f);
            relayGo.transform.SetParent(_host.transform, true);
            var relay = relayGo.AddComponent<Replicator>();
            relay.Build();
            relay.SetAreaIndex(area);

            EnemyArchetype archetype = EnemyArchetype.For(EnemyKind.Rusher, cfg);
            MethodInfo onEnable = typeof(RobotEnemy).GetMethod("OnEnable", NonPublicInstance);
            var robots = new List<RobotEnemy>();
            for (int i = 0; i < 3; i++)
            {
                RobotEnemy e = director.TakeForSplit(EnemyKind.Rusher, archetype);
                e.gameObject.SetActive(true);
                onEnable.Invoke(e, null);
                e.SetAreaIndex(area);
                robots.Add(e);
            }
            RobotEnemy parked = robots[0];
            parked.BeginDormant();
            parked.SetParked(true);
            Assert.IsFalse(parked.gameObject.activeSelf, "precondition: the robot is parked");

            cache.InvalidateCensus(); cache.Tick(0.2f);
            Assert.IsTrue(parked.gameObject.activeSelf, "the parked robot of Max's area must be woken by the cache census");
            Assert.AreEqual(PartsCache.CacheState.Sealed, cache.State);

            // normal death paths: every robot, then the relay
            foreach (RobotEnemy e in robots)
                e.TakeDamage(new DamageInfo(1_000_000f, e.transform.position, Vector3.forward, Team.Player));
            relay.TakeDamage(new DamageInfo(1_000_000f, relay.transform.position, Vector3.forward, Team.Player));

            for (int t = 0; t < 3; t++) cache.Tick(0.2f);   // 0.6 s of cache ticks; the census runs every 0.2 s
            Assert.AreEqual(PartsCache.CacheState.Unsealed, cache.State, "cache must be Unsealed within 0.5 s of the last death (robots left " + cache.RobotsLeft + ")");
            Assert.AreEqual(0, director.QueuedForArea(area), "no stray queue count may outlive the area's relay and robots");
        }
    }
}
