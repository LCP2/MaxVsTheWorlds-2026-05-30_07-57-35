using System.Linq;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Rendering;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1499: a City car is a detailed low-poly car, not a box with a dark block on top. Asserts the
    /// BUILT hierarchy (Tier 2): distinct glass/light/bumper/mirror/tyre parts, emissive (unlit) lights
    /// whose palette texel is the right colour, the triangle and material budget, and that the footprint
    /// still equals the authored 4 x 1.8 x 1.2 (the collider is the map's own; the kit builds none, so
    /// the renderers' union is what is compared with it).
    /// </summary>
    public sealed class MV1499CityCarDetailTests
    {
        [Test]
        public void CityCarHasGlassLightsBumpersMirrorsTyresWithinBudgetAndFootprint()
        {
            var host = new GameObject("MV1499 Host").transform;
            try
            {
                var size = new Vector3(4f, 1.2f, 1.8f); // authored width x height x depth
                GameObject car = CityKit.BuildCar(host, new Vector3(10f, 0f, 20f), size);
                Transform[] parts = car.GetComponentsInChildren<Transform>(true).Where(t => t != car.transform).ToArray();

                int Count(string prefix) => parts.Count(t => t.name.StartsWith(prefix) && t.GetComponent<MeshRenderer>() != null);
                Assert.AreEqual(1, Count("Windscreen"), "windscreen parts");
                Assert.AreEqual(1, Count("RearWindow"), "rear window parts");
                Assert.GreaterOrEqual(Count("SideWindow"), 2, "side window parts");
                Assert.AreEqual(2, Count("Headlight"), "headlight parts");
                Assert.AreEqual(2, Count("TailLight"), "tail light parts");
                Assert.AreEqual(2, Count("Bumper"), "bumper parts");
                Assert.AreEqual(2, Count("Mirror"), "mirror parts");
                Assert.AreEqual(4, Count("Tyre"), "tyre parts");

                // Lights are emissive (unlit) and their palette texel is the right colour.
                foreach (string prefix in new[] { "Headlight", "TailLight" })
                foreach (Transform t in parts.Where(p => p.name.StartsWith(prefix)))
                {
                    var rend = t.GetComponent<MeshRenderer>();
                    Assert.IsTrue(rend.sharedMaterial.shader.name.Contains("Unlit"),
                        $"{t.name} must be an unlit (emissive) material, was {rend.sharedMaterial.shader.name}");
                    var tex = (Texture2D)(rend.sharedMaterial.HasProperty("_BaseMap")
                        ? rend.sharedMaterial.GetTexture("_BaseMap") : rend.sharedMaterial.mainTexture);
                    Vector2 uv = t.GetComponent<MeshFilter>().sharedMesh.uv[0];
                    Color texel = tex.GetPixel(Mathf.FloorToInt(uv.x * tex.width), 0);
                    if (prefix == "TailLight")
                        Assert.That(texel.r > 0.7f && texel.g < 0.3f && texel.b < 0.3f, $"{t.name} texel {texel} must be red");
                    else
                        Assert.That(texel.r > 0.9f && texel.g > 0.8f && texel.b > 0.6f, $"{t.name} texel {texel} must be warm white");
                }

                // Budget: <= 700 triangles, <= 3 materials.
                int tris = parts.Select(t => t.GetComponent<MeshFilter>()).Where(f => f != null)
                    .Sum(f => f.sharedMesh.triangles.Length / 3);
                Assert.LessOrEqual(tris, 700, $"car triangle count {tris}");
                int mats = car.GetComponentsInChildren<Renderer>(true).Select(r => r.sharedMaterial).Distinct().Count();
                Assert.LessOrEqual(mats, 3, $"car material count {mats}");

                // Footprint: the authored 4 x 1.8 (+/- 0.01), standing no taller than 1.2 and at least 90% of it.
                Renderer[] rs = car.GetComponentsInChildren<Renderer>(true);
                Bounds b = rs[0].bounds;
                foreach (Renderer r in rs) b.Encapsulate(r.bounds);
                Assert.AreEqual(4f, b.size.x, 0.01f, "footprint X");
                Assert.AreEqual(1.8f, b.size.z, 0.01f, "footprint Z");
                Assert.LessOrEqual(b.size.y, 1.2f + 0.01f, "height");
                Assert.GreaterOrEqual(b.size.y, 1.2f * 0.9f, "height");
            }
            finally
            {
                Object.DestroyImmediate(host.gameObject);
            }
        }
    }
}
