using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Factories;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;
using MaxWorlds.CameraRig;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1624 (the one new test): in the real World 1 map, every tether's draped cable vertex is visible from the play camera
    /// (shipped pitch and distance, Max standing at the tower): no static-scenery renderer bounds (the shed's body and platform
    /// included; ground, pickups, Max and the tether's own tower/shield excluded) intersects the ray from the camera before the
    /// vertex. Tier 2: resolved positions and renderer bounds.
    /// </summary>
    public sealed class MV1624TetherCableVisibleTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp()
        {
            RigState.Reset(); DeathRunState.Reset(); FactoryCensus.Reset();
            foreach (var d in Object.FindObjectsByType<PickupDirector>(FindObjectsSortMode.None))
                Object.DestroyImmediate(d.gameObject);
        }

        [TearDown]
        public void TearDown()
        {
            ShedDeviceTethers.Reset();
            foreach (var p in Object.FindObjectsByType<Pickup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(p.gameObject);
            foreach (var d in Object.FindObjectsByType<PickupDirector>(FindObjectsSortMode.None))
                Object.DestroyImmediate(d.gameObject);
            if (_root != null) Object.DestroyImmediate(_root);
            RigBoard.UseWorld(0); RigBoard.ResetForTests();
            RigState.Reset(); DeathRunState.Reset(); FactoryCensus.Reset();
        }

        private static string GetPath(Transform t) => t.parent == null ? t.name : (t.parent.parent != null ? t.parent.parent.name + "/" : "") + t.parent.name + "/" + t.name;

        [Test]
        public void World1_EveryTetherCableVertex_IsVisibleFromThePlayCamera()
        {
            RigBoard.UseWorld(0);
            RigState.Reset();
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World1);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
            MapRuntime.WorldStartBoosterThinning = null;
            MapRuntime.WorldStartLockedFamilies = -1;
            _root = new GameObject("MV1624 root");
            MapBuild built = MapRuntime.Build(map, _root.transform);
            foreach (MowerHutch h in built.Factories) h.Build();
            foreach (ShedDeviceTether t in ShedDeviceTethers.All)
                if (t.Line != null) ShedDeviceTethers.EnableSurfaceDrape(t, syncTransforms: true);

            var sheds = new HashSet<Transform>(ShedDeviceTethers.All.Where(t => t.Shed != null).Select(t => t.Shed));
            var blockers = new List<Bounds>();
            var names = new List<string>();
            foreach (Renderer r in Object.FindObjectsByType<Renderer>())
            {
                if (!r.gameObject.activeInHierarchy || r is LineRenderer || r is ParticleSystemRenderer || r is TrailRenderer) continue;
                Bounds b = r.bounds;
                if (b.max.y <= 0.2f || b.size.x > 30f || b.size.z > 30f) continue;   // ground / backdrop
                if (r.GetComponentInParent<Pickup>() != null || r.GetComponentInParent<MaxWorlds.Player.PlayerController>() != null) continue;
                IDamageable dmg = r.GetComponentInParent<IDamageable>();
                if (dmg != null && !sheds.Contains(((Component)dmg).transform)) continue;   // robots yes-excluded, sheds stay scenery
                // Solid cover (a collider outside any shed) is already climbed by the collider drape; a wall casting a view shadow
                // over a cable beside it is the camera's geometry, not a buried cable. Sheds, platforms and dressing have none.
                if (r.GetComponentInParent<Collider>() != null && !sheds.Any(sh => r.transform.IsChildOf(sh))) continue;
                if (ShedDeviceTethers.All.Any(t => t.Root != null && r.transform.IsChildOf(t.Root.transform))) continue;
                blockers.Add(b); names.Add(GetPath(r.transform) + " " + b);
            }

            var failures = new List<string>();
            int vertices = 0;
            foreach (ShedDeviceTether t in ShedDeviceTethers.All)
            {
                if (t.Line == null || t.DrapedPoints == null) continue;
                Vector3 target = t.Root.transform.position;   // Max beside his tower
                Vector3 cam = target + FixedAngleCameraRig.ComputeOffset(FixedAngleCameraRig.DesktopDefaultDistance, 60f);
                int hidden = 0; Vector3 firstHidden = default; string by = "";
                foreach (Vector3 v in t.DrapedPoints)
                {
                    vertices++;
                    Vector3 d = v - cam; float dist = d.magnitude;
                    var ray = new Ray(cam, d / dist);
                    for (int bi = 0; bi < blockers.Count; bi++)
                        if (blockers[bi].IntersectRay(ray, out float hit) && hit < dist - 0.01f) { if (hidden++ == 0) { firstHidden = v; by = names[bi]; } break; }
                }
                if (hidden > 0) failures.Add(t.ShedId + ": " + hidden + "/" + t.DrapedPoints.Length + " cable vertices hidden, first at " + firstHidden + " behind " + by);
            }
            TestContext.Out.WriteLine("MV1624 vertices checked = " + vertices);
            Assert.Greater(vertices, 0, "no tether cable was built");
            Assert.IsEmpty(failures, string.Join("\n", failures.Take(40)));
        }
    }
}
