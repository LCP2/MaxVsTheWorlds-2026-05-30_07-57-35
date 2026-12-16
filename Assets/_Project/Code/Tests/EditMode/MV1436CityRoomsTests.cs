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
                "11.5 8.5 9.0 1.0",
                "19.0 8.0 6.0 2.0",
                "28.0 8.5 10.0 1.0",
                "36.0 8.1 6.0 2.2",
                "41.0 8.5 4.0 1.0",
                "28.0 1.1 4.0 1.8",
                "13.0 6.6 0.4 0.4",
                "14.6 6.6 0.4 0.4",
                "46.0 1.2 0.3 0.3",
                "51.0 0.9 4.0 1.2",
                "50.5 20.6 4.0 1.2",
                "52.275 11.95 0.55 1.9",
                "40.0 11.2 4.0 1.2",
                "34.75 16.5 0.5 3.0",
                "29.0 19.5 3.0 1.4",
                "27.25 18.7 0.5 3.0",
                "20.5 11.45 1.0 0.9",
                "12.75 21.6 0.5 1.6",
                "26.5 15.5 1.0 1.0",
                "43.5 19.5 1.0 1.0",
                "32.0 22.5 2.0 1.0",
                "21.0 9.5 2.0 1.0",
                "9.5 16.5 1.0 1.0",
                "24.5 11.5 1.0 1.0",
                "21.5 11.5 1.0 1.0",
                "42.5 10.0 1.0 2.0",
                "42.5 12.0 1.0 2.0",
                "42.5 15.0 1.0 2.0",
                "42.5 17.0 1.0 2.0",
                "42.5 19.0 1.0 2.0",
                "42.5 21.0 1.0 2.0",
                "42.5 23.0 1.0 2.0",
                "42.5 26.0 1.0 2.0",
                "8.0 17.5 2.0 1.0",
                "10.0 17.5 2.0 1.0",
                "12.0 17.5 2.0 1.0",
                "15.0 17.5 2.0 1.0",
                "17.0 17.5 2.0 1.0",
                "19.0 17.5 2.0 1.0",
                "19.5 10.0 1.0 2.0",
                "19.5 12.0 1.0 2.0",
                "19.5 15.0 1.0 2.0",
                "19.5 16.5 1.0 1.0",
                "38.5 21.0 1.0 2.0",
                "38.5 23.0 1.0 2.0",
                "38.5 26.0 1.0 2.0",
                "22.5 8.5 1.0 1.0",
                "42.5 13.5 1.0 1.0",
                "42.5 24.5 1.0 1.0",
                "13.5 17.5 1.0 1.0",
                "19.5 13.5 1.0 1.0",
                "38.5 24.5 1.0 1.0",
                "48.0 6.9 4.0 1.2",
                "22.0 22.5 2.0 1.0",
                "47.5 15.0 1.0 2.0",
                "30.5 13.5 1.0 1.0",
                "16.75 22.6 0.5 1.6",
                "12.5 12.5 1.0 1.0",
                "41.0 3.5 4.0 1.0",
                "51.275 16.95 0.55 1.9",
                "22.5 3.5 1.0 1.0",
                "11.5 3.0 1.0 2.0",
                "15.5 3.0 1.0 2.0",
                "48.275 10.95 0.55 1.9"
            }, new[] {
                "bolter 14.0 26.5 P a1_w",
                "bruiser 16.6 25.1 - a1_w",
                "bruiser 35.9 24.3 - a1_e",
                "gunner 23.0 20.0 P a1_e",
                "rusher 20.0 3.2 - a1_s",
                "rusher 37.0 3.6 - a1_s",
                "launcher 37.18 26.4 - ~",
                "bolter 12.5 10.5 - a1_w"
            } },
            new object[] { "a2", new[] {
                "11.3 35.7 0.6 3.4",
                "11.875 35.35 0.55 1.9",
                "29.8 35.7 0.6 3.4",
                "29.175 35.35 0.55 1.9",
                "15.5 45.3 5.0 0.6",
                "14.15 46.475 1.9 0.55",
                "28.25 39.8 0.5 1.6",
                "33.3 40.25 1.6 0.5",
                "17.0 50.5 0.3 0.3",
                "29.0 53.5 0.3 0.3",
                "15.275 52.95 0.55 1.9",
                "25.0 52.0 0.6 0.6",
                "14.5 57.1 6.0 2.2",
                "21.5 57.1 6.0 2.2",
                "11.8 62.1 0.6 5.8",
                "28.5 59.0 1.0 2.0",
                "28.5 62.0 1.0 2.0",
                "28.5 64.0 1.0 2.0",
                "28.5 66.0 1.0 2.0",
                "28.5 69.0 1.0 2.0",
                "28.5 71.0 1.0 2.0",
                "29.5 71.5 1.0 1.0",
                "30.5 70.5 1.0 1.0",
                "32.5 69.5 1.0 1.0",
                "33.5 68.5 1.0 1.0",
                "34.5 66.5 1.0 1.0",
                "28.0 57.0 4.0 1.8",
                "18.0 57.1 1.0 2.2",
                "11.8 58.7 0.6 1.0",
                "28.5 60.5 1.0 1.0",
                "28.5 67.5 1.0 1.0",
                "20.175 35.35 0.55 1.9",
                "28.25 46.8 0.5 1.6",
                "17.0 66.1 1.0 2.2",
                "22.5 63.0 1.0 2.0",
                "16.875 39.35 0.55 1.9",
                "24.175 31.35 0.55 1.9",
                "16.875 31.35 0.55 1.9",
                "21.275 48.95 0.55 1.9",
                "24.175 36.35 0.55 1.9",
                "24.25 45.8 0.5 1.6",
                "28.175 30.35 0.55 1.9",
                "31.3 43.25 1.6 0.5",
                "15.8 61.7 0.6 1.0",
                "13.15 41.475 1.9 0.55",
                "20.25 39.8 0.5 1.6",
                "15.875 35.35 0.55 1.9"
            }, new[] {
                "rusher 20.0 46.5 - a2_r",
                "gunner 27.5 63.8 P a2_n",
                "turret 24.5 68.5 P a2_n",
                "bruiser 19.0 64.5 - a2_n",
                "gunner 12.5 69.5 P a2_n",
                "bolter 19.5 53.5 P a2_n",
                "rusher 11.5 43.5 - a2_r",
                "bolter 11.5 46.5 - a2_n"
            } },
            new object[] { "a3", new[] {
                "70.5 53.5 1.0 5.0",
                "71.5 58.5 1.0 1.0",
                "72.5 57.5 1.0 1.0",
                "51.5 38.5 1.0 3.0",
                "38.8 51.65 1.6 0.5",
                "50.5 49.3 3.0 0.6",
                "65.0 45.5 2.0 1.0",
                "47.5 56.5 1.0 1.0",
                "50.5 41.0 1.0 2.0",
                "50.5 43.0 1.0 2.0",
                "62.5 41.0 1.0 2.0",
                "51.5 40.5 1.0 1.0",
                "67.5 39.5 1.0 1.0",
                "39.5 56.5 1.0 1.0",
                "51.0 45.5 2.0 1.0",
                "62.5 43.0 1.0 2.0",
                "62.5 45.5 1.0 1.0",
                "50.5 44.5 1.0 1.0",
                "62.5 44.5 1.0 1.0",
                "39.8 46.65 1.6 0.5",
                "45.5 52.5 1.0 1.0",
                "49.5 53.5 1.0 1.0",
                "61.5 49.5 19.0 1.0",
                "38.5 60.0 7.0 2.0",
                "52.5 47.5 11.0 1.0",
                "59.0 58.5 2.0 5.0",
                "59.0 51.5 2.0 3.0",
                "35.5 56.5 1.0 5.0",
                "67.0 45.5 2.0 1.0",
                "48.0 49.5 2.0 1.0",
                "70.5 50.5 1.0 1.0",
                "51.5 46.5 1.0 1.0",
                "49.5 41.0 1.0 2.0",
                "49.5 43.0 1.0 2.0",
                "49.5 44.5 1.0 1.0",
                "51.5 42.0 1.0 2.0",
                "51.5 44.0 1.0 2.0",
                "46.5 48.0 1.0 2.0",
                "46.5 49.5 1.0 1.0",
                "62.5 38.0 1.0 2.0",
                "62.5 39.5 1.0 1.0",
                "62.5 47.0 1.0 2.0",
                "62.5 48.5 1.0 1.0",
                "38.5 55.5 1.0 1.0",
                "37.5 56.5 1.0 1.0",
                "38.5 57.5 1.0 1.0",
                "58.5 48.5 1.0 1.0",
                "65.5 40.5 1.0 1.0",
                "72.5 43.5 1.0 1.0",
                "58.5 40.5 1.0 1.0"
            }, new[] {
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
                "gunner 72.5 56.5 P ~"
            } },
            new object[] { "a4", new[] {
                "51.8 78.25 1.6 0.5",
                "50.75 80.5 0.5 1.0",
                "60.25 80.5 0.5 1.0",
                "57.2 85.85 1.6 0.5",
                "47.275 73.95 0.55 1.9",
                "63.275 73.95 0.55 1.9",
                "48.95 89.275 1.9 0.55",
                "55.85 71.0 0.6 0.6",
                "45.3 86.25 1.6 0.5",
                "62.55 64.25 1.1 0.5",
                "64.5 80.5 1.0 1.0",
                "64.5 85.5 1.0 1.0",
                "57.5 80.0 1.0 2.0",
                "57.5 82.0 1.0 2.0",
                "54.5 80.0 1.0 2.0",
                "54.5 82.0 1.0 2.0",
                "68.0 76.5 2.0 1.0",
                "69.5 76.5 1.0 1.0",
                "60.5 93.0 1.0 2.0",
                "60.5 94.5 1.0 1.0",
                "68.0 68.5 2.0 1.0",
                "69.5 68.5 1.0 1.0",
                "42.5 93.0 1.0 2.0",
                "42.5 94.5 1.0 1.0",
                "68.0 84.5 2.0 1.0",
                "69.5 84.5 1.0 1.0",
                "68.0 90.5 2.0 1.0",
                "69.5 90.5 1.0 1.0",
                "51.5 93.0 1.0 2.0",
                "51.5 94.5 1.0 1.0",
                "55.0 92.5 2.0 1.0",
                "56.0 79.5 2.0 1.0",
                "56.0 83.5 2.0 1.0",
                "54.5 93.5 1.0 1.0",
                "39.0 74.0 1.8 4.0",
                "39.0 65.0 1.8 4.0",
                "45.0 65.0 1.8 4.0",
                "45.0 74.0 1.8 4.0",
                "42.5 78.5 11.0 1.0",
                "60.0 78.5 2.0 1.0",
                "47.5 77.0 1.0 2.0",
                "56.5 70.0 1.0 2.0",
                "60.5 82.0 1.0 2.0",
                "50.5 79.0 1.0 2.0",
                "50.5 82.0 1.0 2.0",
                "60.5 79.5 1.0 1.0",
                "61.5 64.5 1.0 1.0",
                "58.5 85.5 1.0 1.0",
                "47.5 72.5 1.0 1.0",
                "66.5 79.5 0.2 25.0",
                "51.5 91.5 23.0 0.2",
                "40.5 88.0 0.2 4.0",
                "66.5 62.5 0.2 3.0",
                "38.5 86.5 3.0 0.2",
                "52.0 85.5 2.0 1.0",
                "51.5 66.0 1.0 2.0",
                "52.8 73.25 1.6 0.5",
                "57.5 65.5 1.0 1.0",
                "60.5 68.5 1.0 1.0",
                "59.275 74.95 0.55 1.9",
                "42.3 82.25 1.6 0.5",
                "46.5 82.0 1.0 2.0",
                "50.5 70.5 1.0 1.0",
                "40.5 90.5 1.0 0.2"
            }, new[] {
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
            } },
            new object[] { "a5", new[] {
                "16.5 78.5 7.0 5.0",
                "25.75 78.5 6.5 5.0",
                "34.25 78.5 5.5 5.0",
                "15.0 87.25 4.0 3.5",
                "29.5 91.75 1.0 2.5",
                "4.0 84.6 1.2 1.2",
                "3.6 99.2 1.2 1.2",
                "29.5 76.5 1.0 1.0",
                "30.0 93.5 10.0 1.0",
                "19.0 97.0 4.0 2.0",
                "17.0 93.5 8.0 1.0",
                "9.5 84.0 1.0 4.0",
                "15.0 94.5 4.0 1.0",
                "13.5 91.0 1.0 4.0",
                "4.0 90.0 6.0 8.0",
                "23.5 94.5 13.0 1.0",
                "22.0 103.0 6.0 2.0",
                "-1.5 90.0 1.0 8.0",
                "33.5 103.5 7.0 1.0",
                "36.5 95.5 1.0 5.0",
                "19.0 95.5 4.0 1.0",
                "26.0 103.5 2.0 1.0",
                "8.0 86.5 2.0 1.0",
                "9.5 77.0 1.0 2.0",
                "24.5 100.0 1.0 2.0",
                "-4.5 97.5 1.0 1.0",
                "36.5 102.5 1.0 1.0",
                "35.5 93.5 1.0 1.0",
                "9.5 80.5 1.0 1.0",
                "-4.5 80.5 1.0 1.0",
                "11.5 83.5 1.0 1.0",
                "24.5 101.5 1.0 1.0",
                "9.6 98.2 1.2 1.2",
                "4.0 80.6 1.2 1.2",
                "-0.4 97.2 1.2 1.2",
                "34.0 88.0 6.0 4.0",
                "22.5 88.0 5.0 4.0",
                "24.5 83.5 1.0 5.0",
                "9.5 79.0 1.0 2.0",
                "25.5 83.5 1.0 1.0"
            }, new[] {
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
                "bruiser 19.5 98.68 - ~",
                "launcher 7.5 76.5 P ~"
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
            int[] counts = { 8, 8, 20, 13, 15 }; // MV-1490: V11 garrisons; MV-1645: a3 is 20 in City V17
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
