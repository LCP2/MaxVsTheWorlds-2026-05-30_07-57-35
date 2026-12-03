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
    /// MV-1506: every City car gets a solid 0.1 m parking line along each long side, 0.3 m outside the
    /// footprint, car length + 0.5 m long (shorter only where clipped to the floor or cut by cover/walls).
    /// Asserts the BUILT line renderers' resolved bounds (Tier 2).
    /// </summary>
    public sealed class MV1506CarParkingLinesTests
    {
        [Test]
        public void EveryCityCarHasTwoSolidParkingLinesAlongItsLongSides()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
            var host = new GameObject("MV1506 Probe Root");
            try
            {
                MapBuild build = MapRuntime.Build(map, host.transform);
                host.AddComponent<WorldMaterials>().Apply(BiomePalette.City);
                CityDressing.Dress(host.transform, map, cfg, build.Cover);

                Transform bays = host.GetComponentsInChildren<Transform>(true).First(t => t.name == "Car Bays");
                var cars = build.Cover.Select(p => p.Cover).Where(c => c.Dressing == CoverDressing.Car).ToList();
                Assert.AreEqual(35, cars.Count, "the City has 35 cars");

                foreach (ArenaCover car in cars)
                {
                    Transform set = bays.Find($"Bays {car.Name}");
                    Assert.IsNotNull(set, $"{car.Name}: parking lines built");
                    Renderer[] rs = set.GetComponentsInChildren<Renderer>(true);
                    bool alongX = car.Size.x >= car.Size.z;
                    float half = (alongX ? car.Size.z : car.Size.x) * 0.5f;
                    float len = (alongX ? car.Size.x : car.Size.z) + 0.5f;
                    float cCross = alongX ? car.CenterXz.y : car.CenterXz.x;
                    var total = new Dictionary<int, float>();
                    var count = new Dictionary<int, int>();
                    foreach (Renderer r in rs)
                    {
                        Bounds b = r.bounds;
                        float cross = alongX ? b.center.z : b.center.x;
                        float width = alongX ? b.size.z : b.size.x;
                        float length = alongX ? b.size.x : b.size.z;
                        int side = cross > cCross ? 1 : -1;
                        Assert.AreEqual(half + 0.3f, Mathf.Abs(cross - cCross), 0.02f, $"{car.Name}: line offset");
                        Assert.AreEqual(0.1f, width, 0.005f, $"{car.Name}: line width");
                        Assert.LessOrEqual(length, len + 0.01f, $"{car.Name}: line length");
                        total[side] = (total.TryGetValue(side, out float t) ? t : 0f) + length;
                        count[side] = (count.TryGetValue(side, out int n) ? n : 0) + 1;
                    }
                    foreach (int side in count.Keys)
                        if (total[side] >= len - 0.01f)
                            Assert.AreEqual(1, count[side], $"{car.Name}: an unclipped side is one solid line");
                }

                // Most cars stand clear: exactly two lines, full length.
                int full = cars.Count(c => bays.Find($"Bays {c.Name}").GetComponentsInChildren<Renderer>(true).Length == 2);
                Assert.GreaterOrEqual(full, cars.Count / 2, "most cars carry exactly two lines");

                ArenaCover k6 = cars.First(c => c.Name.Contains("a1_k6"));
                Renderer[] k6r = bays.Find($"Bays {k6.Name}").GetComponentsInChildren<Renderer>(true);
                Assert.AreEqual(2, k6r.Length, "a1_k6: two lines");
                var zs = k6r.Select(r => r.bounds.center.z).OrderBy(z => z).ToArray();
                // z 1.1 - (0.9 + 0.3) = -0.1: hard against a1's south wall (the ticket's "z ~ 0.0").
                Assert.AreEqual(-0.1f, zs[0], 0.02f, "a1_k6 near line z");
                Assert.AreEqual(2.3f, zs[1], 0.02f, "a1_k6 far line z");
            }
            finally { Object.DestroyImmediate(host); }
        }
    }
}
