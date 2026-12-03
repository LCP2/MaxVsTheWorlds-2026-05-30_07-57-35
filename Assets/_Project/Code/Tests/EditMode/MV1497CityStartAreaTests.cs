using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Rendering;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1497: the City's arrival stub had a bare floor and the ground outside the areas' walls
    /// was a ragged set of differently-textured slabs over voids. Builds the real City and asserts
    /// RESOLVED geometry from BUILT objects (Tier 2): the stub's floor coverage by tarmac/pavement
    /// renderers, that every large renderer outside the areas within 20 m of the stub is one shared
    /// dark roof material (never Pavement), and that the outside mass's tops leave no gap over 0.1 m
    /// inside one bounding rectangle with 6 m margin.
    /// </summary>
    public sealed class MV1497CityStartAreaTests
    {
        private const float Cell = 0.25f;

        [Test]
        public void CityStartIsAStreetFloorInsideOneUniformDarkMass()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsNotNull(cfg);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
            int cityIndex = WorldCatalog.IndexOf(WorldIds.City);
            WorldTransitions.ApplyExitDoorway(map, cfg, cityIndex);

            var host = new GameObject("MV1497 host").transform;
            try
            {
                MapBuild build = MapRuntime.Build(map, host);
                host.gameObject.AddComponent<WorldMaterials>().Apply(BiomePalette.City);
                CityDressing.Dress(host, map, cfg, build.Cover);

                float wt = map.wallThickness;
                var areaRects = new List<Rect>();
                foreach (MapZone z in map.zones)
                    if (z != null && z.level <= 0)
                        areaRects.Add(new Rect(z.XMin - wt, z.ZMin - wt, z.width + wt * 2f, z.depth + wt * 2f));

                WorldTransitionEntry arrivalEntry = WorldTransitions.For(WorldCatalog.IndexOf(WorldIds.Stormdrain));
                if (arrivalEntry != null) areaRects.Add(arrivalEntry.ArrivalFootprint(cfg, wt));

                WorldArea stub = cfg.Area("stub");
                Rect stubRect = stub.Footprint;
                Vector2 stubCentre = stubRect.center;

                MeshRenderer[] all = host.GetComponentsInChildren<MeshRenderer>(false)
                    .Where(r => r.enabled).ToArray();
                Material tarmac = MaterialLibrary.Tinted(SurfaceKind.Asphalt, CityKit.Asphalt);
                Material paving = MaterialLibrary.Tinted(SurfaceKind.Pavement, CityKit.Pavement);
                var failures = new List<string>();

                // ---- 1. stub floor: >= 90% covered by tarmac/pavement renderers lying on the floor
                int cells = 0, covered = 0;
                bool anyPavement = false;
                for (float x = stubRect.xMin + Cell * 0.5f; x < stubRect.xMax; x += Cell)
                    for (float z = stubRect.yMin + Cell * 0.5f; z < stubRect.yMax; z += Cell)
                    {
                        cells++;
                        foreach (MeshRenderer r in all)
                        {
                            Bounds b = r.bounds;
                            if (b.max.y > 0.1f) continue;   // floor-level only
                            if (r.sharedMaterial != tarmac && r.sharedMaterial != paving) continue;
                            if (x < b.min.x || x > b.max.x || z < b.min.z || z > b.max.z) continue;
                            covered++;
                            break;
                        }
                    }
                foreach (MeshRenderer r in all)
                    if (r.sharedMaterial == paving && r.bounds.max.y <= 0.1f
                        && r.bounds.max.x > stubRect.xMin && r.bounds.min.x < stubRect.xMax
                        && r.bounds.max.z > stubRect.yMin && r.bounds.min.z < stubRect.yMax)
                        anyPavement = true;
                float frac = cells == 0 ? 0f : covered / (float)cells;
                if (frac < 0.9f) failures.Add($"stub floor: only {frac:P0} of its footprint is covered by tarmac/pavement renderers at floor level");
                if (!anyPavement) failures.Add("stub floor: no pavement strip renderer inside the stub");

                // ---- 2. every large renderer outside every area within 20 m of the stub
                var offenders = new List<string>();
                Material roof = null;
                foreach (MeshRenderer r in all)
                {
                    Bounds b = r.bounds;
                    if (b.size.x * b.size.z < 4f || b.max.y < 0.5f) continue;
                    var c = new Vector2(b.center.x, b.center.z);
                    if (Vector2.Distance(c, stubCentre) > 20f) continue;
                    if (areaRects.Any(a => a.Contains(c))) continue;
                    if (r.transform.parent != null && r.transform.parent.parent != null && r.transform.parent.parent.name == "Walls") continue;
                    if (r.GetComponentInParent<StructuralWall>() != null || r.GetComponentInParent<StructuralFloor>() != null) continue;

                    string path = r.transform.parent != null ? r.transform.parent.name + "/" + r.name : r.name;
                    Material m = r.sharedMaterial;
                    if (m == paving) offenders.Add($"{path} uses the pavement material");
                    if (roof == null) roof = m;
                    else if (m != roof) offenders.Add($"{path} material {m?.name} differs from {roof?.name}");
                }
                if (roof == null) failures.Add("no outside mass renderer within 20 m of the stub");
                failures.AddRange(offenders);

                // ---- 3. tops of the outside mass + areas leave no gap > 0.1 m in one bounding rect
                Rect bounds = map.Bounds();
                var outer = new Rect(bounds.xMin - 6f, bounds.yMin - 6f, bounds.width + 12f, bounds.height + 12f);
                int gaps = 0; string firstGap = null;
                for (float x = outer.xMin + 0.05f; x < outer.xMax; x += 0.5f)
                    for (float z = outer.yMin + 0.05f; z < outer.yMax; z += 0.5f)
                    {
                        var p = new Vector2(x, z);
                        if (Vector2.Distance(p, stubCentre) > 20f) continue;
                        if (areaRects.Any(a => a.Contains(p))) continue;
                        bool top = all.Any(r =>
                        {
                            Bounds b = r.bounds;
                            return r.sharedMaterial == roof && roof != null && Mathf.Abs(b.max.y - map.wallHeight) < 0.05f
                                && x >= b.min.x - 0.05f && x <= b.max.x + 0.05f && z >= b.min.z - 0.05f && z <= b.max.z + 0.05f;
                        });
                        if (!top) { gaps++; firstGap = firstGap ?? $"({x:F2},{z:F2})"; }
                    }
                if (gaps > 0) failures.Add($"{gaps} sample points outside the areas are not under a wall-top roof face (first {firstGap})");

                Assert.IsTrue(failures.Count == 0, "MV-1497 City start failures:\n" + string.Join("\n", failures.Take(40)));
            }
            finally
            {
                Object.DestroyImmediate(host.gameObject);
            }
        }
    }
}
