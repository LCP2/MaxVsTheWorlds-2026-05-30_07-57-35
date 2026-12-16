using System.Globalization;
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
    /// MV-1432: the City has no Charger. Tier 2: runs the real garrison seeding path (route walk, same idiom
    /// as MV1431CityPilotGarrisonTests) and measures the robots actually spawned in a2, a3 and a5 against the
    /// data file entry for entry, and that no area's garrison or composition names a charger.
    /// </summary>
    public sealed class MV1432CityNoChargerTests
    {
        // area, "kind x z P|- squad" per spawned robot
        private static readonly object[][] Expected =
        {
            new object[] { "a2", new[] {
                "rusher 20.0 46.5 - a2_r",
                "gunner 27.5 63.8 P a2_n",
                "turret 24.5 68.5 P a2_n",
                "bruiser 19.0 64.5 - a2_n",
                "gunner 12.5 69.5 P a2_n",
                "bolter 19.5 53.5 P a2_n",
                "rusher 11.5 43.5 - a2_r",
                "bolter 11.5 46.5 - a2_n" } },
            new object[] { "a3", new[] {
                "turret 72.3 51.45 P a3_k",
                "bruiser 66.0 42.0 - a3_k",
                "bruiser 70.17 45.35 - a3_k",
                "gunner 51.5 51.5 - ~",
                "gunner 51.5 55.5 - ~",
                "gunner 54.5 55.5 - ~",
                "blinker 63.5 44.5 - ~",
                "blinker 63.5 46.5 - ~",
                "bolter 67.5 55.5 - ~",
                "bolter 67.5 58.5 - ~",
                "blinker 55.5 41.5 - ~",
                "blinker 55.5 43.5 - ~",
                "bolter 59.5 39.5 - ~",
                "bolter 59.5 41.5 - ~",
                "bolter 59.5 43.5 - ~",
                "bolter 59.5 45.5 - ~",
                "bolter 63.5 55.5 - ~",
                "bolter 63.5 58.5 - ~",
                "launcher 71.5 47.5 P ~",
                "gunner 72.5 56.5 P ~" } },
            new object[] { "a5", new[] {
                "launcher 7.5 76.5 P ~",
                "gunner 2.0 102.0 P a5_n",
                "rusher 2.9 83.6 - a5_s",
                "rusher -3.3 81.8 - a5_s",
                "rusher 6.6 96.2 - a5_n",
                "rusher 12.0 96.6 - a5_n",
                "bruiser 30.5 77.6 - a5_h",
                "bruiser 27.75 91.05 - a5_h",
                "blinker 15.6 91.8 - a5_h",
                "blinker 10.5 101.5 - ~",
                "bruiser 13.5 101.5 - ~",
                "bruiser 16.5 98.5 - ~",
                "bruiser 17.5 101.5 - ~",
                "orbital 18.5 91.5 - ~",
                "bruiser 19.5 98.68 - ~" } },
        };

        private static readonly FieldInfo HasPostField =
            typeof(RobotEnemy).GetField("_hasPost", BindingFlags.NonPublic | BindingFlags.Instance);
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

        private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        [Test]
        public void City_HasNoCharger_AndA2A3A5SeedTheDataFileRobots()
        {
            WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsNotNull(city, "city_config.json failed to load");
            string raw = Resources.Load<TextAsset>("Worlds/city_config").text;
            // enemyOverrides legitimately keeps a charger HP entry; only areas[].garrison / composition are cut.
            string areasText = raw.Substring(raw.IndexOf("\"areas\"", System.StringComparison.Ordinal));
            Assert.IsFalse(areasText.Contains("\"charger\""), "a City area's garrison or composition still names a charger");

            Assert.IsTrue(WorldMapLoader.TryLoad(city, out MapData map, out string loadReason), loadReason);
            _host = new GameObject("MV1432 Host");
            MapBuild built = MapRuntime.Build(map, _host.transform);

            DevTuning.MaxActiveRobots = 1f;
            _areaGo = new GameObject("Area Accumulation");
            var director = _areaGo.AddComponent<AreaAccumulationDirector>();
            director.ConfigureWorld(city);
            director.Configure(map, built.Cover);

            _playerGo = new GameObject("Player") { tag = "Player" };
            _playerGo.transform.position = new Vector3(map.Zone("area1").x, 0.5f, map.Zone("area1").z);
            UpdateMethod.Invoke(director, null);
            for (int index = 2; index <= 5; index++)
            {
                MapZone z = map.Zone("area" + index);
                _playerGo.transform.position = new Vector3(z.x, 0.5f, z.z);
                UpdateMethod.Invoke(director, null);
                director.EnterArea(index);
            }
            Object.DestroyImmediate(_playerGo);
            _playerGo = null;

            RobotEnemy[] all = Object.FindObjectsByType<RobotEnemy>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            Assert.IsFalse(all.Any(r => r.Kind.ToString().ToLowerInvariant() == "charger"), "a spawned robot is a Charger");

            foreach (object[] row in Expected)
            {
                string id = (string)row[0];
                int index = int.Parse(id.Substring(1));
                string[] expected = (string[])row[1];
                RobotEnemy[] spawned = all.Where(r => r.AreaIndex == index).ToArray();
                Assert.AreEqual(expected.Length, spawned.Length, id + " spawned robot count");

                var unmatched = spawned.ToList();
                foreach (string e in expected)
                {
                    string[] t = e.Split(' ');
                    float x = F(t[1]), z = F(t[2]);
                    bool post = t[3] == "P";
                    RobotEnemy hit = unmatched.FirstOrDefault(r =>
                        r.Kind.ToString().ToLowerInvariant() == t[0]
                        && Vector2.Distance(new Vector2(r.transform.position.x, r.transform.position.z), new Vector2(x, z)) <= 0.1f
                        && r.SquadId == (t[4] == "~" ? null : t[4]) // MV-1490: "~" = no squad
                        && (bool)HasPostField.GetValue(r) == post);
                    Assert.IsNotNull(hit, id + " no spawned robot matches " + e);
                    unmatched.Remove(hit);
                }
            }
        }
    }
}
