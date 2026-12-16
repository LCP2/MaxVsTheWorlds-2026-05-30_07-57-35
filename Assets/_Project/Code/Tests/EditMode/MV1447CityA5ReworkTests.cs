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
    /// MV-1447: City a5 reworked (each pylon behind its relay, relay fodder, 3 wedges banking onto the posted
    /// guns). One test (Rule 1), failing on the pre-change main (MV-1436's a5: 29 cover pieces, 8 wedges
    /// facing the wrong way, 8 robots). Tier 2: builds the real City through MapRuntime.Build, measures the
    /// BUILT cover colliders, the built wedge hypotenuse normals, and the robots the real garrison seeding
    /// path spawned.
    /// </summary>
    public sealed class MV1447CityA5ReworkTests
    {
        // "x z width depth", solid corner ("" for non-wedge)
        private static readonly string[][] Cover =
        {
            new[] { "16.5 78.5 7.0 5.0", "" },
            new[] { "25.75 78.5 6.5 5.0", "" },
            new[] { "34.25 78.5 5.5 5.0", "" },
            new[] { "15.0 87.25 4.0 3.5", "" },
            new[] { "29.5 91.75 1.0 2.5", "" },
            new[] { "4.0 84.6 1.2 1.2", "" },
            new[] { "3.6 99.2 1.2 1.2", "" },
            new[] { "29.5 76.5 1.0 1.0", "SW" },
            new[] { "30.0 93.5 10.0 1.0", "" },
            new[] { "19.0 97.0 4.0 2.0", "" },
            new[] { "17.0 93.5 8.0 1.0", "" },
            new[] { "9.5 84.0 1.0 4.0", "" },
            new[] { "15.0 94.5 4.0 1.0", "" },
            new[] { "13.5 91.0 1.0 4.0", "" },
            new[] { "4.0 90.0 6.0 8.0", "" },
            new[] { "23.5 94.5 13.0 1.0", "" },
            new[] { "22.0 103.0 6.0 2.0", "" },
            new[] { "-1.5 90.0 1.0 8.0", "" },
            new[] { "33.5 103.5 7.0 1.0", "" },
            new[] { "36.5 95.5 1.0 5.0", "" },
            new[] { "19.0 95.5 4.0 1.0", "" },
            new[] { "26.0 103.5 2.0 1.0", "" },
            new[] { "8.0 86.5 2.0 1.0", "" },
            new[] { "9.5 77.0 1.0 2.0", "" },
            new[] { "24.5 100.0 1.0 2.0", "" },
            new[] { "-4.5 97.5 1.0 1.0", "" },
            new[] { "36.5 102.5 1.0 1.0", "" },
            new[] { "35.5 93.5 1.0 1.0", "" },
            new[] { "9.5 80.5 1.0 1.0", "" },
            new[] { "-4.5 80.5 1.0 1.0", "SW" },
            new[] { "11.5 83.5 1.0 1.0", "SW" },
            new[] { "24.5 101.5 1.0 1.0", "" },
            new[] { "9.6 98.2 1.2 1.2", "" },
            new[] { "4.0 80.6 1.2 1.2", "" },
            new[] { "-0.4 97.2 1.2 1.2", "" },
            new[] { "34.0 88.0 6.0 4.0", "" },
            new[] { "22.5 88.0 5.0 4.0", "" },
            new[] { "24.5 83.5 1.0 5.0", "" },
            new[] { "9.5 79.0 1.0 2.0", "" },
            new[] { "25.5 83.5 1.0 1.0", "SW" },
        };

        // "kind x z P|- squad"
        private static readonly string[] Robots =
        {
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
            "bruiser 19.5 98.68 - ~",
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
        public void CityA5_BuildsTheReworkedCoverWedgesAndRobots()
        {
            WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsNotNull(city, "city_config.json failed to load");
            Assert.IsTrue(WorldMapLoader.TryLoad(city, out MapData map, out string loadReason), loadReason);
            Assert.IsTrue(MapValidation.Validate(map, out string valReason), valReason);

            _host = new GameObject("MV1447 Host");
            MapBuild built = MapRuntime.Build(map, _host.transform);
            Physics.SyncTransforms(); // EditMode: collider bounds read (0,0,0) until the transforms are pushed

            Rect area = city.Area("a5").Footprint;
            var inArea = built.Cover.Where(p => p.Body != null
                && area.Contains(new Vector2(p.Body.transform.position.x, p.Body.transform.position.z))).ToList();
            Assert.AreEqual(Cover.Length, inArea.Count, "a5 built cover collider count");

            foreach (string[] c in Cover)
            {
                string[] t = c[0].Split(' ');
                float x = F(t[0]), z = F(t[1]), w = F(t[2]), d = F(t[3]);
                int at = inArea.FindIndex(p =>
                {
                    Collider col = p.Body.GetComponent<Collider>();
                    if (col == null) return false;
                    Bounds b = col.bounds;
                    return Mathf.Abs(b.center.x - x) <= 0.05f && Mathf.Abs(b.center.z - z) <= 0.05f
                        && Mathf.Abs(b.size.x - w) <= 0.05f && Mathf.Abs(b.size.z - d) <= 0.05f;
                });
                Assert.GreaterOrEqual(at, 0, "no built cover collider matches " + c[0]);

                if (c[1] != "")
                {
                    // The hypotenuse is the one built face whose normal is diagonal in XZ; it must point into
                    // the quadrant opposite the solid corner (SW wedge -> NE).
                    GameObject body = inArea[at].Body;
                    Mesh mesh = body.GetComponent<MeshFilter>().sharedMesh;
                    Vector3 diag = mesh.normals.Select(n => body.transform.TransformDirection(n))
                        .FirstOrDefault(n => Mathf.Abs(n.y) < 0.01f && Mathf.Abs(n.x) > 0.5f && Mathf.Abs(n.z) > 0.5f);
                    Assert.AreNotEqual(Vector3.zero, diag, c[0] + " has no diagonal face");
                    float sx = c[1].EndsWith("W") ? -1f : 1f, sz = c[1].StartsWith("S") ? -1f : 1f;
                    Assert.Greater(diag.x * -sx, 0.5f, c[0] + " " + c[1] + " hypotenuse normal x " + diag);
                    Assert.Greater(diag.z * -sz, 0.5f, c[0] + " " + c[1] + " hypotenuse normal z " + diag);
                }
                inArea.RemoveAt(at);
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

            RobotEnemy[] spawned = Object.FindObjectsByType<RobotEnemy>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(x => x.AreaIndex == 5).ToArray();
            Assert.AreEqual(Robots.Length, spawned.Length, "a5 spawned robot count");
            var unmatched = spawned.ToList();
            foreach (string e in Robots)
            {
                string[] t = e.Split(' ');
                Vector2 at = new Vector2(F(t[1]), F(t[2]));
                bool post = t[3] == "P";
                RobotEnemy hit = unmatched.FirstOrDefault(rb =>
                    rb.Kind.ToString().ToLowerInvariant() == t[0]
                    && Vector2.Distance(new Vector2(rb.transform.position.x, rb.transform.position.z), at) <= 0.1f
                    && rb.SquadId == (t[4] == "~" ? null : t[4]) // MV-1490: "~" = no squad
                    && (bool)HasPostField.GetValue(rb) == post);
                Assert.IsNotNull(hit, "no spawned robot matches " + e);
                unmatched.Remove(hit);
            }
        }
    }
}
