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
    /// MV-1431: City pilot a1-a5 - Lee's approved big-idea fights (a1-a5 robots/canisters re-pinned by MV-1436 to the V7 rooms) replace the old 18-24 robot garrisons.
    /// One test (Rule 1), failing on the pre-change main (old a1-a5 garrisons/canisters). Tier 2: runs the
    /// real garrison seeding path (the route walk, same idiom as MV1027) and measures the robots it
    /// actually spawned - count, kind, XZ, post flag, squad id - and the built canisters' positions.
    /// </summary>
    public sealed class MV1431CityPilotGarrisonTests
    {
        // area, "kind x z P|- squad" per spawned robot, "id x z" per canister
        private static readonly object[][] Pilot =
        {
            new object[] { "a1", new[] {
                "bolter 14.0 26.5 P a1_w",
                "bruiser 16.6 25.1 - a1_w",
                "bruiser 35.9 24.3 - a1_e",
                "gunner 23.0 20.0 P a1_e",
                "rusher 20.0 3.2 - a1_s",
                "rusher 37.0 3.6 - a1_s",
                "launcher 37.18 26.4 - ~",
                "bolter 12.5 10.5 - a1_w"
            }, new[] {
                "a1_canister1 18.2 25.9",
                "a1_v11can1 36.5 24.5"
            } },
            new object[] { "a2", new[] {
                "rusher 20.0 46.5 - a2_r",
                "gunner 27.5 63.8 P a2_n",
                "turret 24.5 68.5 P a2_n",
                "bruiser 19.0 64.5 - a2_n",
                "gunner 12.5 69.5 P a2_n",
                "bolter 19.5 53.5 P a2_n",
                "rusher 11.5 43.5 - a2_r",
                "bolter 11.5 46.5 - a2_n"
            }, new[] {
                "a2_canister1 13.4 54.6",
                "a2_v11can1 21.5 69.5",
                "a2_v11can2 25.5 69.5",
                "a2_v11can3 32.5 65.5"
            } },
            new object[] { "a3", new[] {
                "turret 72.3 51.45 P a3_k",
                "gunner 72.5 56.0 P a3_k",
                "launcher 71.0 47.0 P a3_k",
                "bruiser 66.0 42.0 - a3_k",
                "bruiser 70.17 45.35 - a3_k",
                "blinker 51.5 47.5 - ~",
                "gunner 51.5 51.5 - ~",
                "gunner 51.5 55.5 - ~",
                "blinker 54.5 47.5 - ~",
                "gunner 54.5 55.5 - ~",
                "bolter 61.5 55.5 - ~",
                "bolter 61.5 58.5 - ~",
                "blinker 63.5 44.5 - ~",
                "blinker 63.5 46.5 - ~",
                "bolter 67.5 55.5 - ~",
                "bolter 67.5 58.5 - ~"
            }, new[] {
                "a3_canister2 71.45 42.55",
                "a3_canister3 58.2 43.6",
                "a3_v11can1 40.5 55.5",
                "a3_v11can2 40.5 57.5",
                "a3_v11can3 42.5 55.5",
                "a3_v11can4 42.5 57.5",
                "a3_v11can5 56.5 53.5",
                "a3_v11can6 56.5 55.5",
                "a3_v11can7 57.5 53.5",
                "a3_v11can8 57.5 55.5",
                "a3_v11can9 66.5 46.5",
                "a3_v11can10 71.5 57.5",
                "a3_can12 64.5 42.5"
            } },
            new object[] { "a4", new[] {
                "bolter 59.5 84.0 P a4_e",
                "orbital 51.5 76.0 P a4_e",
                "bruiser 57.5 88.0 - a4_n",
                "bruiser 62.5 77.0 - a4_e",
                "arcstriker 38.5 88.5 - a4_n",
                "arcstriker 47.5 93.5 - a4_n",
                "blinker 55.5 85.5 - a4_e",
                "arcstriker 56.5 93.5 - a4_n",
                "arcstriker 67.5 93.5 - a4_n",
                "arcstriker 68.5 64.5 - a4_n",
                "arcstriker 68.5 71.5 - a4_n",
                "arcstriker 68.5 79.5 - a4_n",
                "arcstriker 68.5 87.5 - a4_n"
            }, new[] {
                "a4_canister2 61.6 88.4",
                "a4_v11can1 63.5 91.5",
                "a4_v11can2 65.5 91.5",
                "a4_v11can3 66.5 64.5",
                "a4_v11can4 66.5 66.5"
            } },
            new object[] { "a5", new[] {
                "launcher 7.1 76.53 P a5_s",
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
                "bruiser 19.5 98.68 - ~"
            }, new[] {
                "a5_canister2 27.75 92.2",
                "a5_canister3 -3.2 90.5",
                "a5_v11can1 0.5 86.5",
                "a5_v11can2 0.5 87.5",
                "a5_v11can3 0.5 88.5",
                "a5_v11can4 0.5 90.5",
                "a5_v11can5 0.5 91.5",
                "a5_v11can6 0.5 92.5",
                "a5_v11can7 0.5 93.5",
                "a5_v11can8 9.5 81.5",
                "a5_can33 -0.5 86.5",
                "a5_can34 -0.5 87.5",
                "a5_can35 -0.5 88.5",
                "a5_can36 -0.5 90.5",
                "a5_can37 -0.5 91.5",
                "a5_can38 -0.5 92.5",
                "a5_can39 -0.5 93.5",
                "a5_can40 9.5 78.5"
            } },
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
        public void CityA1ToA5_SeedExactlyTheApprovedPilotGarrisons()
        {
            WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsNotNull(city, "city_config.json failed to load");
            Assert.IsTrue(WorldMapLoader.TryLoad(city, out MapData map, out string loadReason), loadReason);
            Assert.IsTrue(MapValidation.Validate(map, out string valReason), valReason);

            _host = new GameObject("MV1431 Host");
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

            foreach (object[] row in Pilot)
            {
                string id = (string)row[0];
                int index = int.Parse(id.Substring(1));
                string[] expected = (string[])row[1];
                RobotEnemy[] spawned = all.Where(r => r.AreaIndex == index).ToArray();
                Assert.AreEqual(expected.Length, spawned.Length, id + " spawned robot count (no ring-filled extras)");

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

                foreach (string c in (string[])row[2])
                {
                    string[] t = c.Split(' ');
                    Assert.IsTrue(built.Actors.TryGetValue(t[0], out GameObject go) && go != null, id + " canister " + t[0] + " built");
                    Vector3 p = go.transform.position;
                    Assert.LessOrEqual(Vector2.Distance(new Vector2(p.x, p.z), new Vector2(F(t[1]), F(t[2]))), 0.1f, id + " canister " + t[0] + " position");
                }
            }
        }
    }
}
