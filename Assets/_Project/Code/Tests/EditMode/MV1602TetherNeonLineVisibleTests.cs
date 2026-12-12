using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Factories;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1602 (the one new test): in every world, every booster tether's neon line is drawn after (sortingOrder) and above
    /// (every point) its dark under-stroke, matches the tether's cable path, and no static surface rises above the line
    /// anywhere along its path. Tier 2: resolved sorting order, positions and physics hits.
    /// </summary>
    public sealed class MV1602TetherNeonLineVisibleTests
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

        // Same ground position as the path point, at or above its height (a vertex beside a cover is lifted over it).
        private static bool OnPath(Vector3 v, Vector3 p) => Mathf.Abs(v.x - p.x) < 0.001f && Mathf.Abs(v.z - p.z) < 0.001f && v.y >= p.y - 0.001f;

        [Test]
        public void EveryTetherInEveryWorld_NeonLineDrawsOverUnderStrokeAndNothingCoversIt()
        {
            string[] worlds = { WorldLibrary.World1, WorldLibrary.World2, WorldLibrary.City, WorldLibrary.Reef, WorldLibrary.Mothership };
            var failures = new List<string>();
            for (int w = 0; w < worlds.Length; w++)
            {
                ShedDeviceTethers.Reset();
                if (_root != null) Object.DestroyImmediate(_root);
                RigBoard.UseWorld(w);
                RigState.Reset();
                WorldConfig cfg = WorldLibrary.Load(worlds[w]);
                if (!WorldMapLoader.TryLoad(cfg, out MapData map, out string reason)) { failures.Add(worlds[w] + ": map load failed: " + reason); continue; }
                MapRuntime.WorldStartBoosterThinning = null;
                MapRuntime.WorldStartLockedFamilies = -1;
                _root = new GameObject("MV1602 root " + worlds[w]);
                MapBuild built = MapRuntime.Build(map, _root.transform);

                int checkedCount = 0;
                foreach (ShedDeviceTether t in ShedDeviceTethers.All)
                {
                    if (t.Line == null) continue;   // no booster: draws nothing
                    ShedDeviceTethers.EnableSurfaceDrape(t, syncTransforms: true);   // what the first live tick does
                    checkedCount++;
                    string id = worlds[w] + "/" + t.ShedId;
                    if (!t.Line.enabled || t.Line.positionCount < 3) { failures.Add(id + ": neon line disabled or under 3 points"); continue; }
                    Vector3[] neon = new Vector3[t.Line.positionCount], under = new Vector3[t.LineUnder.positionCount];
                    t.Line.GetPositions(neon); t.LineUnder.GetPositions(under);
                    if (under.Length != neon.Length) { failures.Add(id + ": under-stroke vertex count differs"); continue; }
                    Vector3[] path = { t.CablePathStart, t.CablePathBend, t.CablePathEnd };
                    // The line is the cable path draped over surfaces: it starts and ends on the path, and has a vertex at the bend.
                    if (!OnPath(neon[0], path[0])) failures.Add(id + ": neon does not start at CablePathStart");
                    if (!OnPath(neon[neon.Length - 1], path[2])) failures.Add(id + ": neon does not end at CablePathEnd");
                    if (!neon.Any(v => Mathf.Abs(v.x - path[1].x) < 0.001f && Mathf.Abs(v.z - path[1].z) < 0.001f)) failures.Add(id + ": neon has no vertex at CablePathBend");
                    for (int i = 0; i < neon.Length; i++)
                        if (!(neon[i].y > under[i].y)) { failures.Add(id + ": neon point " + i + " y " + neon[i].y + " not above under-stroke " + under[i].y); break; }
                    if (!(t.Line.sortingOrder > t.LineUnder.sortingOrder))
                        failures.Add(id + ": neon sortingOrder " + t.Line.sortingOrder + " not above under-stroke " + t.LineUnder.sortingOrder);

                    for (int s = 0; s < 10; s++)
                    {
                        float f = s / 9f;
                        Vector3 p = f < 0.5f ? Vector3.Lerp(path[0], path[1], f * 2f) : Vector3.Lerp(path[1], path[2], (f - 0.5f) * 2f);
                        float lineY = neon.OrderBy(v => (v.x - p.x) * (v.x - p.x) + (v.z - p.z) * (v.z - p.z)).First().y;   // the line vertex under this sample
                        RaycastHit[] hits = Physics.RaycastAll(p + Vector3.up * 1f, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore);
                        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
                        foreach (RaycastHit h in hits)
                        {
                            Transform ht = h.collider.transform;
                            if (ht.IsChildOf(t.Root.transform) || (t.Shed != null && (ht.IsChildOf(t.Shed) || t.Shed.IsChildOf(ht)))) continue;
                            if (h.collider.GetComponentInParent<Pickup>() != null) continue;
                            if (h.collider.GetComponentInParent<IDamageable>() != null) continue;   // machines, robots: not static geometry
                            if (h.point.y > lineY + 0.001f)
                                failures.Add(id + ": '" + ht.name + "' rises to y " + h.point.y.ToString("F3") + " above line y " + lineY.ToString("F3") + " at sample " + s);
                            break;   // first static hit only
                        }
                    }
                }
                TestContext.Out.WriteLine("MV1602 " + worlds[w] + ": tethers checked = " + checkedCount);
                if (checkedCount == 0) failures.Add(worlds[w] + ": no booster tethers were built");
            }
            Assert.IsEmpty(failures, string.Join("\n", failures.Take(40)));
        }
    }
}
