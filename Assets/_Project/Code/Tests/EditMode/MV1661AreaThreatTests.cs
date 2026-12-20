using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1661: robot health/damage scale per area with Max's modelled power plus a 1.0 -> 1.5 challenge ramp, in all
    /// five worlds. ONE test: for each world's real config and board, healthMult(1) is neutral and the last area's
    /// health multiplier is exactly (power ratio x 1.5); a City Brute built through the director's real construction
    /// path in a late area (the City has none in a30 that is not elite) has max health 840 x 1.26 x healthMult; and the DevTuning ramp override retunes it live.
    /// "Last area" is each world's own areaCount (30, except Stormdrain's 31) so the ramp reads its full ceiling.
    /// </summary>
    public sealed class MV1661AreaThreatTests
    {
        private GameObject _directorGo, _playerGo;
        private Camera[] _suppressed;

        [SetUp]
        public void SetUp()
        {
            DevTuning.Reset();
            AreaThreat.ResetCache();
            RigBoard.ResetForTests();
            RobotEnemy.ResetRegistry();
            _suppressed = CameraTestUtil.SuppressAmbientMainCameras();
        }

        [TearDown]
        public void TearDown()
        {
            GameObject bodies = GameObject.Find("Area Robots");
            if (bodies != null) Object.DestroyImmediate(bodies);
            if (_directorGo != null) Object.DestroyImmediate(_directorGo);
            if (_playerGo != null) Object.DestroyImmediate(_playerGo);
            CameraTestUtil.RestoreAmbientMainCameras(_suppressed);
            RobotEnemy.ResetRegistry();
            AreaThreat.ResetCache();
            RigBoard.ResetForTests();
            DevTuning.Reset();
        }

        [Test]
        public void RobotHealthAndDamage_ScaleWithMaxsModelledPower_AndTheRamp_InEveryWorld()
        {
            for (int w = 0; w < WorldCatalog.Count; w++)
            {
                WorldDefinition row = WorldCatalog.Get(w);
                int last = WorldLibrary.Load(row.ConfigKey).dials.areaCount;
                float power1 = AreaThreat.PowerAt(w, 1), powerLast = AreaThreat.PowerAt(w, last);
                float ratio = powerLast / power1;
                Debug.Log($"[MV-1661] {row.Id}: power(1)={power1:F2} power({last})={powerLast:F2} " +
                          $"healthMult({last})={AreaThreat.HealthMultiplier(w, last):F3} damageMult({last})={AreaThreat.DamageMultiplier(w, last):F3} " +
                          $"effHealth(1)={AreaThreat.EffectiveHealthAt(w, 1):F1} effHealth({last})={AreaThreat.EffectiveHealthAt(w, last):F1}");

                Assert.Greater(power1, 0f, $"{row.Id}: Max must have a modelled damage output at area 1");
                Assert.AreEqual(1f, AreaThreat.HealthMultiplier(w, 1), 0.01f, $"{row.Id}: healthMult(1)");
                Assert.AreEqual(1.5f, AreaThreat.HealthMultiplier(w, last) / ratio, 0.01f, $"{row.Id}: healthMult(last)/(power ratio)");
            }

            // A City Brute built through the real construction path in the last area.
            int city = WorldCatalog.IndexOf(WorldIds.City);
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.City);
            int cityLast = cfg.dials.areaCount;
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string why), why);
            _directorGo = new GameObject("Area Accumulation");
            var director = _directorGo.AddComponent<AreaAccumulationDirector>();
            director.ConfigureWorld(cfg, city);
            director.Configure(map, System.Array.Empty<CoverPiece>());
            _playerGo = new GameObject("Max");
            typeof(AreaAccumulationDirector).GetField("_target", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(director, _playerGo.transform);
            for (int k = 2; k <= cityLast; k++) director.EnterArea(k);
            MapZone z = map.Zone($"area{cityLast}");
            _playerGo.transform.position = new Vector3(z.x, 0f, z.z);
            typeof(AreaAccumulationDirector).GetMethod("Update", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(director, null);

            // The highest-numbered area with a non-elite Brute (an elite carries its own extra multiplier).
            RobotEnemy brute = null;
            foreach (RobotEnemy r in RobotEnemy.All)
                if (r != null && r.IsAlive && r.Kind == EnemyKind.Brute && !r.IsElite && (brute == null || r.AreaIndex > brute.AreaIndex)) brute = r;
            Assert.IsNotNull(brute, "a non-elite City Brute must stand somewhere in the walked City");
            Assert.GreaterOrEqual(brute.AreaIndex, cityLast - 3, $"the Brute checked must be a late-world one (found a{brute.AreaIndex})");
            float hm = AreaThreat.HealthMultiplier(city, brute.AreaIndex);
            Assert.AreEqual(840f * EnemySpawner.DefaultRobotHealthMultiplier * hm, brute.MaxHealth, 1f, $"City Brute max health in a{brute.AreaIndex}");

            // Damage ramp: default dials keep damageMult at exactly Max's effective-health ratio; the dial retunes it live.
            float effRatio = AreaThreat.EffectiveHealthAt(city, cityLast) / AreaThreat.EffectiveHealthAt(city, 1);
            Assert.AreEqual(1f, AreaThreat.DamageMultiplier(city, cityLast) / effRatio, 0.01f, "City damageMult/(effHealth ratio), default dials");
            DevTuning.ThreatDamageRampEnd = 1.5f;
            Assert.AreEqual(1.5f, AreaThreat.DamageMultiplier(city, cityLast) / effRatio, 0.01f, "City damageMult/(effHealth ratio), ThreatDamageRampEnd = 1.5");
            DevTuning.ThreatDamageRampEnd = null;

            // The ramp dial retunes live: 2.0 doubles the ratio-free multiplier.
            DevTuning.ThreatRampEnd = 2f;
            float cityRatio = AreaThreat.PowerAt(city, cityLast) / AreaThreat.PowerAt(city, 1);
            Assert.AreEqual(2f, AreaThreat.HealthMultiplier(city, cityLast) / cityRatio, 0.01f, "City healthMult/(power ratio) with ThreatRampEnd = 2.0");
        }
    }
}
