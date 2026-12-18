using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1657 - ONE test (MV-465 Rule 1), Tier 2 resolved values: the built LineRenderer positions of every
    /// shipped City pylon cable. A cross-area pylon's cable must stay inside area rectangles (or within 1.5 m of a
    /// doorway centre) so it never hides in a wall or crosses an area off its gate chain, and must show at least
    /// 3 m of line inside the target's area; a same-area pylon keeps the exact 3-point L.
    /// // Guards MV-1657
    /// </summary>
    public sealed class MV1657CrossAreaPylonCableTests
    {
        private GameObject _root;
        private Camera[] _suppressedAmbientCameras;

        [SetUp]
        public void SetUp()
        {
            DevTuning.Reset();
            EnemyNavigation.Reset();
            _suppressedAmbientCameras = CameraTestUtil.SuppressAmbientMainCameras();
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
            CameraTestUtil.RestoreAmbientMainCameras(_suppressedAmbientCameras);
            EnemyNavigation.Reset();
            DevTuning.Reset();
        }

        [Test]
        public void CityPylonCables_CrossAreaRoutesStayInsideAreasAndShowAStubInTheTargetArea()
        {
            WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsNotNull(city);
            Assert.IsTrue(WorldMapLoader.TryLoad(city, out MapData map, out string why), why);

            _root = new GameObject("MV-1657 Root");
            MapBuild built = MapRuntime.Build(map, _root.transform);
            Assert.Greater(built.Pylons.Count, 0, "setup failure: no pylons built");
            foreach (Replicator r in built.Replicators) r.Build();

            var gateCentres = new List<Vector3>();
            foreach (MapLink l in map.links)
            {
                if (l == null || !MapGeometry.Doorway(map, l, out bool alongX, out float coord, out Span hole)) continue;
                gateCentres.Add(alongX ? new Vector3(hole.Mid, 0f, coord) : new Vector3(coord, 0f, hole.Mid));
            }

            int crossArea = 0;
            foreach (Pylon pylon in built.Pylons)
            {
                pylon.Build();
                Assert.IsTrue(built.Actors.TryGetValue(pylon.Feeds, out GameObject targetGo) && targetGo != null,
                    $"setup failure: {pylon.Id} feeds unknown target {pylon.Feeds}");
                Transform cable = pylon.transform.parent.Find(pylon.Id + "_Cable");
                Assert.IsNotNull(cable, $"{pylon.Id} built no cable");
                var line = cable.GetComponent<LineRenderer>();
                var pts = new Vector3[line.positionCount];
                line.GetPositions(pts);

                Vector3 p0 = pylon.transform.position, t = targetGo.transform.position;
                MapZone from = map.ZoneAt(p0.x, p0.z), to = map.ZoneAt(t.x, t.z);

                if (from == to)
                {
                    Assert.AreEqual(3, pts.Length, $"{pylon.Id} (same area) must keep the 3-point L");
                    Assert.AreEqual(new Vector3(t.x, pts[0].y, p0.z), pts[1], $"{pylon.Id} bend moved");
                    continue;
                }

                crossArea++;
                float inTarget = 0f;
                for (int i = 1; i < pts.Length; i++)
                {
                    Vector3 a = pts[i - 1], b = pts[i];
                    int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a, b) / 0.25f));
                    for (int s = 0; s <= steps; s++)
                    {
                        Vector3 q = Vector3.Lerp(a, b, (float)s / steps);
                        bool inArea = false;
                        foreach (MapZone z in map.zones) if (z != null && z.level == 0 && z.Contains(q.x, q.z)) { inArea = true; break; }
                        bool nearGate = false;
                        foreach (Vector3 g in gateCentres)
                            if (Mathf.Abs(g.x - q.x) <= 1.5f && Mathf.Abs(g.z - q.z) <= 1.5f) { nearGate = true; break; }
                        Assert.IsTrue(inArea || nearGate, $"{pylon.Id} cable sample ({q.x:0.0},{q.z:0.0}) is outside every area and gate");
                        if (s > 0 && to.Contains(q.x, q.z)) inTarget += Vector3.Distance(a, b) / steps;
                    }
                }

                Vector3 lastGate = pts[pts.Length - 3];
                float gateToTarget = Mathf.Abs(t.x - lastGate.x) + Mathf.Abs(t.z - lastGate.z);
                Assert.GreaterOrEqual(inTarget, Mathf.Min(3f, gateToTarget) - 0.3f,
                    $"{pylon.Id}: only {inTarget:0.0} m of cable inside target area {to.id}");
            }
            Assert.Greater(crossArea, 0, "setup failure: City has no cross-area pylons");
        }
    }
}
