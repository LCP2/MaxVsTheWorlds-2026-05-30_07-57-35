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
    /// MV-1436: City a1-a5 rooms rebuilt around their big ideas (Lee's approved V7 map, 24 Nov). One test
    /// (Rule 1), failing on the pre-change main (old a1-a5 cover). Tier 2: builds the real City through
    /// MapRuntime.Build and measures the BUILT cover colliders (centre and footprint, and that no other
    /// cover collider stands in the area), and runs the
    /// real garrison seeding path to measure the robots it spawned (kind, XZ, post, squad).
    /// </summary>
    public sealed class MV1436CityRoomsTests
    {
        // area, "x z width depth" per cover piece, "kind x z P|- squad" per spawned robot
        private static readonly object[][] Rooms =
        {
            new object[] { "a1", new[] {
                "10.0 7.5 8.0 1.0",
                "17.0 7.0 6.0 2.0",
                "24.5 7.5 9.0 1.0",
                "32.0 7.1 6.0 2.2",
                "36.5 7.5 3.0 1.0",
                "25.0 1.1 4.0 1.8",
                "11.0 5.6 0.4 0.4",
                "12.6 5.6 0.4 0.4",
                "41.0 1.2 0.3 0.3",
                "45.5 0.9 3.0 1.2",
                "45.0 18.6 3.0 1.2",
                "46.275 10.95 0.55 1.9",
                "35.5 10.2 3.0 1.2",
                "30.75 14.5 0.5 3.0",
                "26.0 17.5 3.0 1.4",
                "24.25 16.7 0.5 3.0",
                "18.5 10.45 1.0 0.9",
                "10.75 19.6 0.5 1.6",
                "23.5 13.5 1.0 1.0",
                "38.5 17.5 1.0 1.0",
                "29.0 20.5 2.0 1.0",
                "19.0 8.5 2.0 1.0",
                "8.5 14.5 1.0 1.0",
                "21.5 10.5 1.0 1.0",
                "19.5 10.5 1.0 1.0",
                "37.5 9.0 1.0 2.0",
                "37.5 11.0 1.0 2.0",
                "37.5 13.0 1.0 2.0",
                "37.5 15.0 1.0 2.0",
                "37.5 17.0 1.0 2.0",
                "37.5 19.0 1.0 2.0",
                "37.5 21.0 1.0 2.0",
                "37.5 23.0 1.0 2.0",
                "7.0 15.5 2.0 1.0",
                "9.0 15.5 2.0 1.0",
                "11.0 15.5 2.0 1.0",
                "13.0 15.5 2.0 1.0",
                "15.0 15.5 2.0 1.0",
                "17.0 15.5 2.0 1.0",
                "17.5 9.0 1.0 2.0",
                "17.5 11.0 1.0 2.0",
                "17.5 13.0 1.0 2.0",
                "17.5 14.5 1.0 1.0",
                "34.5 19.0 1.0 2.0",
                "34.5 21.0 1.0 2.0",
                "34.5 23.0 1.0 2.0"
            }, new[] {
                "bolter 12.0 23.5 P a1_w",
                "bruiser 14.6 22.1 - a1_w",
                "bruiser 31.9 21.3 - a1_e",
                "gunner 20.0 18.0 P a1_e",
                "rusher 18.0 3.2 - a1_s",
                "rusher 33.0 3.6 - a1_s",
                "launcher 33.41 23.5 - ~",
                "bolter 10.5 9.5 - a1_w"
            } },
            new object[] { "a2", new[] {
                "10.3 31.7 0.6 3.4",
                "10.875 31.35 0.55 1.9",
                "26.8 31.7 0.6 3.4",
                "26.175 31.35 0.55 1.9",
                "14.0 40.3 4.0 0.6",
                "13.15 41.475 1.9 0.55",
                "25.25 35.8 0.5 1.6",
                "29.3 36.25 1.6 0.5",
                "15.0 44.5 0.3 0.3",
                "26.0 47.5 0.3 0.3",
                "13.275 46.95 0.55 1.9",
                "22.0 46.0 0.6 0.6",
                "13.5 51.1 6.0 2.2",
                "19.5 51.1 6.0 2.2",
                "10.8 55.1 0.6 5.8",
                "25.5 53.0 1.0 2.0",
                "25.5 55.0 1.0 2.0",
                "25.5 57.0 1.0 2.0",
                "25.5 59.0 1.0 2.0",
                "25.5 61.0 1.0 2.0",
                "25.5 63.0 1.0 2.0",
                "26.5 63.5 1.0 1.0",
                "27.5 62.5 1.0 1.0",
                "28.5 61.5 1.0 1.0",
                "29.5 60.5 1.0 1.0",
                "30.5 59.5 1.0 1.0",
                "25.0 51.0 4.0 1.8"
            }, new[] {
                "rusher 18.0 41.5 - a2_r",
                "gunner 24.5 56.8 P a2_n",
                "turret 21.5 60.5 P a2_n",
                "bruiser 17.0 57.5 - a2_n",
                "gunner 11.5 61.5 P a2_n",
                "bolter 17.5 47.5 P a2_n",
                "rusher 10.5 38.5 - a2_r",
                "bolter 10.5 41.5 - a2_n"
            } },
            new object[] { "a3", new[] {
                "53.0 43.95 6.0 2.1",
                "57.0 44.0 1.2 1.2",
                "61.0 44.0 1.2 1.2",
                "62.25 44.0 1.2 1.2",
                "59.0 44.0 2.0 2.0",
                "62.5 48.0 1.0 4.0",
                "63.5 52.5 1.0 1.0",
                "64.5 51.5 1.0 1.0",
                "49.1 35.6 1.2 1.2",
                "52.0 40.7 2.0 1.0",
                "45.5 34.5 1.0 3.0",
                "34.8 46.65 1.6 0.5",
                "45.0 44.3 3.0 0.6",
                "36.0 54.0 6.0 2.0",
                "51.0 52.5 2.0 5.0",
                "51.0 46.5 2.0 3.0",
                "33.5 51.0 1.0 4.0",
                "58.0 40.5 2.0 1.0",
                "42.5 50.5 1.0 1.0",
                "44.5 37.0 1.0 2.0",
                "44.5 39.0 1.0 2.0",
                "55.5 37.0 1.0 2.0",
                "45.5 36.5 1.0 1.0",
                "36.5 51.5 1.0 1.0",
                "37.5 50.5 1.0 1.0",
                "36.5 49.5 1.0 1.0",
                "60.5 35.5 1.0 1.0",
                "35.5 50.5 1.0 1.0",
                "63.5 37.5 1.0 1.0",
                "64.5 38.5 1.0 1.0",
                "45.0 40.5 2.0 1.0",
                "55.5 39.0 1.0 2.0",
                "55.5 40.5 1.0 1.0"
            }, new[] {
                "turret 64.3 46.45 P a3_k",
                "gunner 64.5 50.0 P a3_k",
                "launcher 63.0 42.0 P a3_k",
                "bruiser 59.0 38.0 - a3_k",
                "bruiser 62.17 40.35 - a3_k",
                "blinker 45.5 42.5 - ~",
                "gunner 45.5 46.5 - ~",
                "gunner 45.5 49.5 - ~",
                "blinker 48.5 42.5 - ~",
                "gunner 48.5 49.5 - ~",
                "bolter 54.5 49.5 - ~",
                "bolter 54.5 52.5 - ~",
                "blinker 56.5 39.5 - ~",
                "blinker 56.5 41.5 - ~",
                "bolter 60.5 49.5 - ~",
                "bolter 60.5 52.5 - ~"
            } },
            new object[] { "a4", new[] {
                "46.8 70.25 1.6 0.5",
                "45.75 72.5 0.5 1.0",
                "54.25 72.5 0.5 1.0",
                "51.2 76.85 1.6 0.5",
                "42.275 66.95 0.55 1.9",
                "57.275 66.95 0.55 1.9",
                "43.95 80.275 1.9 0.55",
                "49.85 64.0 0.6 0.6",
                "40.3 77.25 1.6 0.5",
                "56.55 58.25 1.1 0.5",
                "58.5 72.5 1.0 1.0",
                "58.5 76.5 1.0 1.0",
                "51.5 72.0 1.0 2.0",
                "51.5 74.0 1.0 2.0",
                "48.5 72.0 1.0 2.0",
                "48.5 74.0 1.0 2.0",
                "61.0 68.5 2.0 1.0",
                "62.5 68.5 1.0 1.0",
                "54.5 83.0 1.0 2.0",
                "54.5 84.5 1.0 1.0",
                "61.0 61.5 2.0 1.0",
                "62.5 61.5 1.0 1.0",
                "38.5 83.0 1.0 2.0",
                "38.5 84.5 1.0 1.0",
                "61.0 75.5 2.0 1.0",
                "62.5 75.5 1.0 1.0",
                "61.0 81.5 2.0 1.0",
                "62.5 81.5 1.0 1.0",
                "46.5 83.0 1.0 2.0",
                "46.5 84.5 1.0 1.0",
                "49.0 82.5 2.0 1.0",
                "50.0 71.5 2.0 1.0",
                "50.0 74.5 2.0 1.0",
                "48.5 83.5 1.0 1.0",
                "35.0 67.0 1.8 4.0",
                "35.0 59.0 1.8 4.0",
                "40.0 59.0 1.8 4.0",
                "40.0 67.0 1.8 4.0",
                "38.0 70.5 10.0 1.0",
                "54.0 70.5 2.0 1.0",
                "42.5 69.0 1.0 2.0",
                "50.5 63.0 1.0 2.0",
                "54.5 74.0 1.0 2.0",
                "45.5 71.0 1.0 2.0",
                "45.5 74.0 1.0 2.0",
                "54.5 71.5 1.0 1.0",
                "55.5 58.5 1.0 1.0",
                "52.5 76.5 1.0 1.0",
                "42.5 65.5 1.0 1.0",
                "59.5 71.0 0.2 22.0",
                "46.5 81.5 21.0 0.2",
                "36.5 79.0 0.2 4.0",
                "59.5 56.5 0.2 3.0",
                "34.5 77.5 3.0 0.2",
                "47.0 76.5 2.0 1.0"
            }, new[] {
                "bolter 53.5 75.0 P a4_e",
                "orbital 46.5 68.0 P a4_e",
                "bruiser 51.5 79.0 - a4_n",
                "bruiser 56.5 69.0 - a4_e",
                "arcstriker 34.5 79.5 - a4_n",
                "arcstriker 42.5 83.5 - a4_n",
                "blinker 49.5 76.5 - a4_e",
                "arcstriker 50.5 83.5 - a4_n",
                "arcstriker 60.5 83.5 - a4_n",
                "arcstriker 61.5 58.5 - a4_n",
                "arcstriker 61.5 64.5 - a4_n",
                "arcstriker 61.5 71.5 - a4_n",
                "arcstriker 61.5 78.5 - a4_n"
            } },
            new object[] { "a5", new[] {
                "15.0 69.9 6.0 4.2",
                "23.25 69.9 5.5 4.2",
                "30.75 69.9 4.5 4.2",
                "13.5 78.25 3.0 3.5",
                "20.5 78.5 6.0 4.0",
                "28.75 78.75 5.5 3.5",
                "22.5 74.25 1.0 4.5",
                "26.5 81.75 1.0 2.5",
                "4.0 75.6 1.2 1.2",
                "3.6 89.2 1.2 1.2",
                "26.5 68.5 1.0 1.0",
                "26.5 83.5 9.0 1.0",
                "17.0 87.0 4.0 2.0",
                "15.5 83.5 7.0 1.0",
                "8.5 75.0 1.0 4.0",
                "13.5 84.5 3.0 1.0",
                "12.5 81.5 1.0 3.0",
                "24.5 74.5 1.0 1.0",
                "3.5 80.5 5.0 7.0",
                "21.0 84.5 12.0 1.0",
                "19.5 92.0 5.0 2.0",
                "-1.5 80.5 1.0 7.0",
                "30.0 92.5 6.0 1.0",
                "32.5 85.5 1.0 5.0",
                "17.0 85.5 4.0 1.0",
                "23.0 92.5 2.0 1.0",
                "7.0 77.5 2.0 1.0",
                "8.5 69.0 1.0 2.0",
                "21.5 90.0 1.0 2.0",
                "-3.5 87.5 1.0 1.0",
                "32.5 91.5 1.0 1.0",
                "31.5 83.5 1.0 1.0",
                "8.5 71.5 1.0 1.0",
                "-3.5 71.5 1.0 1.0",
                "10.5 74.5 1.0 1.0"
            }, new[] {
                "launcher 6.0 68.3 P a5_s",
                "gunner 2.0 91.0 P a5_n",
                "rusher 2.9 74.6 - a5_s",
                "rusher -3.3 72.8 - a5_s",
                "rusher 5.6 86.2 - a5_n",
                "rusher 11.0 86.6 - a5_n",
                "bruiser 27.5 69.6 - a5_h",
                "bruiser 24.75 81.05 - a5_h",
                "blinker 13.6 81.8 - a5_h",
                "blinker 9.5 90.5 - ~",
                "bruiser 12.5 90.5 - ~",
                "bruiser 14.5 88.5 - ~",
                "bruiser 15.5 90.5 - ~",
                "orbital 16.5 81.5 - ~",
                "bruiser 17.5 88.68 - ~"
            } }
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
        public void CityA1ToA5_BuildTheApprovedRoomsAndSeedTheirRobots()
        {
            WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsNotNull(city, "city_config.json failed to load");
            Assert.IsTrue(WorldMapLoader.TryLoad(city, out MapData map, out string loadReason), loadReason);
            Assert.IsTrue(MapValidation.Validate(map, out string valReason), valReason);

            _host = new GameObject("MV1436 Host");
            MapBuild built = MapRuntime.Build(map, _host.transform);

            Physics.SyncTransforms(); // EditMode: collider bounds read (0,0,0) until the transforms are pushed to the physics scene

            foreach (object[] row in Rooms)
            {
                string id = (string)row[0];
                Rect area = city.Area(id).Footprint;
                string[] cover = (string[])row[1];

                var inArea = built.Cover.Where(p => p.Body != null
                    && area.Contains(new Vector2(p.Body.transform.position.x, p.Body.transform.position.z))).ToList();
                Assert.AreEqual(cover.Length, inArea.Count, id + " built cover collider count (no other cover colliders)");

                var unmatched = inArea.ToList();
                foreach (string c in cover)
                {
                    string[] t = c.Split(' ');
                    float x = F(t[0]), z = F(t[1]), w = F(t[2]), d = F(t[3]);
                    int at = unmatched.FindIndex(p =>
                    {
                        Collider col = p.Body.GetComponent<Collider>();
                        if (col == null) return false;
                        Bounds b = col.bounds;
                        return Mathf.Abs(b.center.x - x) <= 0.05f && Mathf.Abs(b.center.z - z) <= 0.05f
                            && Mathf.Abs(b.size.x - w) <= 0.05f && Mathf.Abs(b.size.z - d) <= 0.05f;
                    });
                    Assert.GreaterOrEqual(at, 0, id + " no built cover collider matches " + c + " :: " + string.Join(" | ", unmatched.Take(4).Select(p => p.Body.name + " " + (p.Body.GetComponent<Collider>() == null ? "nocol" : p.Body.GetComponent<Collider>().bounds.ToString()))));
                    unmatched.RemoveAt(at);
                }
            }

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
            int[] counts = { 8, 8, 16, 13, 15 }; // MV-1490: V11 garrisons
            for (int r = 0; r < Rooms.Length; r++)
            {
                string id = (string)Rooms[r][0];
                string[] expected = (string[])Rooms[r][2];
                Assert.AreEqual(counts[r], expected.Length, id + " authored robot count");
                RobotEnemy[] spawned = all.Where(x => x.AreaIndex == int.Parse(id.Substring(1))).ToArray();
                Assert.AreEqual(expected.Length, spawned.Length, id + " spawned robot count");

                var unmatched = spawned.ToList();
                foreach (string e in expected)
                {
                    string[] t = e.Split(' ');
                    float x = F(t[1]), z = F(t[2]);
                    bool post = t[3] == "P";
                    RobotEnemy hit = unmatched.FirstOrDefault(rb =>
                        rb.Kind.ToString().ToLowerInvariant() == t[0]
                        && Vector2.Distance(new Vector2(rb.transform.position.x, rb.transform.position.z), new Vector2(x, z)) <= 0.1f
                        && rb.SquadId == (t[4] == "~" ? null : t[4]) // MV-1490: "~" = a robot with no squad
                        && (bool)HasPostField.GetValue(rb) == post);
                    Assert.IsNotNull(hit, id + " no spawned robot matches " + e);
                    unmatched.Remove(hit);
                }
            }
        }
    }
}
