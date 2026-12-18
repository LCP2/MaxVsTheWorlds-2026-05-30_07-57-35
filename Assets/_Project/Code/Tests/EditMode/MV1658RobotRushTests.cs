using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1658: robot rush. City a4 (V17): the fast tier (Rusher/Gunner/Bruiser) stands on the movable
    /// positions nearest the a4 entry gate and the slow tier on the farthest; a gate break wakes fast at t=0,
    /// medium at 2 s, slow at 4 s; City Rusher speed resolves to 2.8 m/s. Tier 2 (resolved values).</summary>
    public sealed class MV1658RobotRushTests
    {
        private GameObject _directorGo;
        private Camera[] _suppressed;

        [SetUp]
        public void SetUp()
        {
            DevTuning.Reset();
            DifficultyDirector.Reset();
            RobotEnemy.ResetRegistry();
            _suppressed = CameraTestUtil.SuppressAmbientMainCameras();
        }

        [TearDown]
        public void TearDown()
        {
            GameObject bodies = GameObject.Find("Area Robots");
            if (bodies != null) Object.DestroyImmediate(bodies);
            if (_directorGo != null) Object.DestroyImmediate(_directorGo);
            CameraTestUtil.RestoreAmbientMainCameras(_suppressed);
            RobotEnemy.ResetRegistry();
            DifficultyDirector.Reset();
            DevTuning.Reset();
        }

        [Test]
        public void CityA4_FastTierNearestTheGate_WakesInThreeWaves_AndCityRusherRuns2Point8()
        {
            WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
            Assert.AreEqual(2.8f, EnemyArchetype.For(EnemyKind.Rusher, city).MoveSpeed, 0.01f, "City Rusher speed");

            Assert.IsTrue(WorldMapLoader.TryLoad(city, out MapData map, out string why), why);
            _directorGo = new GameObject("Area Accumulation");
            var director = _directorGo.AddComponent<AreaAccumulationDirector>();
            director.ConfigureWorld(city);
            director.Configure(map, System.Array.Empty<CoverPiece>());
            director.EnterArea(2);
            director.EnterArea(3);   // pre-places a4's garrison, dormant

            MapEntity gate = map.Entity("g3");
            Assert.IsNotNull(gate, "a4's entry gate g3");
            var movable = new List<(RobotEnemy r, Garrison.Tier tier, float dist)>();
            var all = new List<RobotEnemy>();
            foreach (RobotEnemy r in RobotEnemy.All)
            {
                if (r == null || !r.IsAlive || r.AreaIndex != 4) continue;
                all.Add(r);
                Garrison.Tier t = Garrison.TierOf(r.Kind);
                if (r.HasPost || t == Garrison.Tier.Fixed) continue;
                Vector3 p = r.transform.position;
                movable.Add((r, t, Vector2.Distance(new Vector2(p.x, p.z), new Vector2(gate.x, gate.z))));
            }
            Assert.Greater(movable.Count, 0);

            float Max(Garrison.Tier t) { float m = float.MinValue; foreach (var x in movable) if (x.tier == t && x.dist > m) m = x.dist; return m; }
            float Min(Garrison.Tier t) { float m = float.MaxValue; foreach (var x in movable) if (x.tier == t && x.dist < m) m = x.dist; return m; }
            Assert.LessOrEqual(Max(Garrison.Tier.Fast), Min(Garrison.Tier.Medium), "fast tier nearer the gate than medium");
            Assert.LessOrEqual(Max(Garrison.Tier.Medium), Min(Garrison.Tier.Slow), "medium tier nearer the gate than slow");

            foreach (RobotEnemy r in all)
                Assert.AreEqual(RobotEnemy.State.Dormant, r.Current, "dormant before the gate breaks");

            director.EnterArea(4);   // a4's gate breaks
            bool Awake(Garrison.Tier t) { foreach (var x in movable) if (x.tier == t && x.r.IsDormant) return false; return true; }
            bool Asleep(Garrison.Tier t) { foreach (var x in movable) if (x.tier == t && !x.r.IsDormant) return false; return true; }

            Assert.IsTrue(Awake(Garrison.Tier.Fast), "fast awake at t=0");
            Assert.IsTrue(Asleep(Garrison.Tier.Medium), "medium dormant at t=0");
            director.TickWaves(1.9f);
            Assert.IsTrue(Asleep(Garrison.Tier.Medium), "medium dormant at t=1.9");
            director.TickWaves(0.2f);
            Assert.IsTrue(Awake(Garrison.Tier.Medium), "medium awake at t=2.1");
            director.TickWaves(2.0f);
            Assert.IsTrue(Awake(Garrison.Tier.Slow), "slow awake at t=4.1");
        }
    }
}
