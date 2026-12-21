using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1666: garrison robots stand on Lee's authored positions - no tier re-dealing (MV-1658 step 2
    /// removed). World 1 a4 and City a4: every authored slot is occupied by a robot of its authored kind at its
    /// authored position (+-0.01 m), and the three-wave gate wake still holds. Tier 2 (resolved values).</summary>
    public sealed class MV1666AuthoredGarrisonPlacementTests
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
            DestroyAllRobotRoots();
            if (_directorGo != null) Object.DestroyImmediate(_directorGo);
            CameraTestUtil.RestoreAmbientMainCameras(_suppressed);
            RobotEnemy.ResetRegistry();
            DifficultyDirector.Reset();
            DevTuning.Reset();
        }

        // Place() builds two directors in one test; each makes its own top-level "Area Robots" root, and
        // GameObject.Find returns only one, so the other's robots outlived the test and polluted MV363 (MV-1670).
        private static void DestroyAllRobotRoots()
        {
            GameObject bodies;
            while ((bodies = GameObject.Find("Area Robots")) != null) Object.DestroyImmediate(bodies);
            // Belt and braces: a robot parented anywhere else must not outlive the test either.
            foreach (RobotEnemy r in Object.FindObjectsByType<RobotEnemy>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (r != null) Object.DestroyImmediate(r.gameObject);
        }

        private AreaAccumulationDirector Place(string world, out WorldConfig cfg)
        {
            cfg = WorldLibrary.Load(world);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string why), why);
            if (_directorGo != null) Object.DestroyImmediate(_directorGo);
            DestroyAllRobotRoots();
            RobotEnemy.ResetRegistry();
            _directorGo = new GameObject("Area Accumulation");
            var director = _directorGo.AddComponent<AreaAccumulationDirector>();
            director.ConfigureWorld(cfg);
            director.Configure(map, System.Array.Empty<CoverPiece>());
            director.EnterArea(2);
            director.EnterArea(3);   // pre-places a4's garrison, dormant
            return director;
        }

        private static void AssertAuthored(WorldConfig cfg, string label)
        {
            WorldArea area = cfg.AreaByIndex(4);
            Garrison.Seed[] slots = Garrison.SeedSlots(area, Garrison.SeedCount(4, cfg), cfg);
            var robots = new List<RobotEnemy>();
            foreach (RobotEnemy r in RobotEnemy.All)
                if (r != null && r.IsAlive && r.AreaIndex == 4) robots.Add(r);
            Assert.AreEqual(slots.Length, robots.Count, label + " robot count");

            for (int i = 0; i < slots.Length; i++)
            {
                RobotEnemy at = null;
                foreach (RobotEnemy r in robots)
                {
                    Vector3 p = r.transform.position;
                    if (Mathf.Abs(p.x - slots[i].Position.x) <= 0.01f && Mathf.Abs(p.z - slots[i].Position.z) <= 0.01f) { at = r; break; }
                }
                Assert.IsNotNull(at, $"{label} slot {i} unoccupied at ({slots[i].Position.x}, {slots[i].Position.z})");
                if (slots[i].Kind.HasValue)
                    Assert.AreEqual(slots[i].Kind.Value, at.Kind, $"{label} slot {i} kind at ({slots[i].Position.x}, {slots[i].Position.z})");
            }
        }

        [Test]
        public void World1AndCityA4_RobotsStandOnAuthoredSlots_AndWavesStillWake()
        {
            Place(WorldLibrary.World1, out WorldConfig w1);
            AssertAuthored(w1, "World1 a4");

            AreaAccumulationDirector director = Place(WorldLibrary.City, out WorldConfig city);
            AssertAuthored(city, "City a4");

            var fast = new List<RobotEnemy>();
            var medium = new List<RobotEnemy>();
            foreach (RobotEnemy r in RobotEnemy.All)
            {
                if (r == null || !r.IsAlive || r.AreaIndex != 4 || r.HasPost) continue;
                Garrison.Tier t = Garrison.TierOf(r.Kind);
                if (t == Garrison.Tier.Fast) fast.Add(r);
                else if (t == Garrison.Tier.Medium) medium.Add(r);
            }
            Assert.Greater(fast.Count, 0, "City a4 has movable fast-tier robots");
            Assert.Greater(medium.Count, 0, "City a4 has movable medium-tier robots");

            director.EnterArea(4);   // a4's gate breaks
            foreach (RobotEnemy r in fast) Assert.IsFalse(r.IsDormant, "fast awake at t=0");
            director.TickWaves(1.9f);
            foreach (RobotEnemy r in medium) Assert.IsTrue(r.IsDormant, "medium dormant at t=1.9");
            director.TickWaves(0.2f);
            foreach (RobotEnemy r in medium) Assert.IsFalse(r.IsDormant, "medium awake at t=2.1");
        }
    }
}
