using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Rendering;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1557: the W1->W2 exit segment C and the W2 arrival shell floor dressing must not
    /// stack coplanar (or &lt;0.01 m apart) surfaces, which z-fight when the camera moves.</summary>
    public sealed class MV1557FloorDressingZFightTests
    {
        [TearDown]
        public void TearDown()
        {
            WorldJoinDressing.Clear();
            StormdrainKit.Clear();
            MaterialLibrary.Clear();
        }

        [Test]
        public void FloorDressing_OverlappingSurfaces_AreAtLeast1cmApart()
        {
            var root = new GameObject("MV1557 root");
            try
            {
                var segC = new GameObject("SegC").transform; segC.SetParent(root.transform, false);
                var arrival = new GameObject("Arrival").transform; arrival.SetParent(root.transform, false);
                var mouth = new Vector2(10f, 20f);
                WorldJoinDressing.DressExit(null, null, segC, mouth, Wall.E, 4f, WorldTransitions.For(0));
                WorldJoinDressing.DressArrival(arrival, mouth, Wall.W, 4f, 12f);

                foreach (Transform host in new[] { segC, arrival })
                {
                    var flat = new List<Bounds>();
                    var names = new List<string>();
                    foreach (var r in host.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (r.bounds.max.y > 0.1f) continue; // flat floor dressing only (not lamps/pipe/collars)
                        flat.Add(r.bounds);
                        names.Add(r.name);
                    }
                    Assert.Greater(flat.Count, 8, "expected floor dressing pieces under " + host.name);

                    for (int i = 0; i < flat.Count; i++)
                    {
                        Assert.GreaterOrEqual(Mathf.Abs(flat[i].max.y), 0.01f, $"{names[i]} top is coplanar with the floor (y=0) in {host.name}");
                        for (int j = i + 1; j < flat.Count; j++)
                        {
                            Bounds a = flat[i], b = flat[j];
                            bool overlap = a.min.x < b.max.x - 1e-3f && b.min.x < a.max.x - 1e-3f
                                        && a.min.z < b.max.z - 1e-3f && b.min.z < a.max.z - 1e-3f;
                            if (!overlap) continue;
                            Assert.GreaterOrEqual(Mathf.Abs(a.max.y - b.max.y), 0.01f,
                                $"{names[i]} (top {a.max.y:0.000}) and {names[j]} (top {b.max.y:0.000}) z-fight in {host.name}");
                        }
                    }
                }
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
