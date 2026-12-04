using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Arena;
using MaxWorlds.Rendering;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1515 (the one new test, Rule 1): City C barriers and ricochet wedges read as hazard furniture.
    /// Tier 2 - the RESOLVED colour of each yellow piece (the colour its material actually draws), the built
    /// child structure, and the unchanged colliders. Fails on its own base commit: the barrier still has
    /// Stripe0..2 and no Block/Reflector/Top Cap/Lamp children, and the wedge has no Top Plate.
    /// </summary>
    public sealed class MV1515CoverHazardLookTests
    {
        private GameObject _root;

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        private static Transform Child(Transform root, string name) =>
            root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

        private static void AssertYellow(Transform t, string what, List<string> failures)
        {
            if (t == null) { failures.Add($"{what} missing"); return; }
            Color c = FlatColorMaterial.ResolvedColor(t.GetComponent<Renderer>());
            Color.RGBToHSV(c, out float h, out float s, out float v);
            float deg = h * 360f;
            if (deg < 44f || deg > 56f || s < 0.75f || v < 0.75f)
                failures.Add($"{what} resolved colour {c} (hue {deg:F0}, sat {s:F2}, val {v:F2}) does not read yellow");
        }

        [Test]
        public void BarrierAndWedge_WearTheHazardLook_WithUnchangedColliders()
        {
            LogAssert.ignoreFailingMessages = true;
            _root = new GameObject("MV1515 Root");
            var failures = new List<string>();

            GameObject barrier = CityKit.BuildConcreteBarrier(_root.transform, new Vector3(0f, 0f, 20f), new Vector3(6f, 1.5f, 1f));
            Transform[] blocks = Enumerable.Range(0, 6).Select(i => Child(barrier.transform, $"Block{i}")).ToArray();
            if (blocks.Any(b => b == null)) failures.Add("barrier does not have Block0..5");
            else
            {
                Color red = FlatColorMaterial.ResolvedColor(blocks[0].GetComponent<Renderer>());
                Color white = FlatColorMaterial.ResolvedColor(blocks[1].GetComponent<Renderer>());
                if (!(red.r > 0.7f && red.g < 0.3f)) failures.Add($"Block0 resolved {red} is not safety red");
                if (!(white.r > 0.85f && white.g > 0.85f)) failures.Add($"Block1 resolved {white} is not white");
                for (int i = 2; i < 6; i++)
                {
                    Color want = i % 2 == 0 ? red : white;
                    if (FlatColorMaterial.ResolvedColor(blocks[i].GetComponent<Renderer>()) != want) failures.Add($"Block{i} does not alternate");
                }
            }
            if (Child(barrier.transform, "Block6") != null) failures.Add("barrier has more than 6 blocks");
            foreach (string n in new[] { "Reflector", "Top Cap", "Hazard Stripes", "Lamp0", "Lamp1" })
                if (Child(barrier.transform, n) == null) failures.Add($"barrier has no {n}");
            if (Child(barrier.transform, "Stripe0") != null) failures.Add("barrier still has Stripe0");
            AssertYellow(Child(barrier.transform, "Top Cap"), "Top Cap", failures);

            var wedgeRoot = new GameObject("Wedges").transform;
            wedgeRoot.SetParent(_root.transform, false);
            CoverPiece piece = MapRuntime.BuildCover(wedgeRoot, new MapEntity
            {
                id = "w", kind = "cover", shape = "wedge", corner = "NE",
                x = 0f, z = 0f, width = 3f, depth = 3f, height = 1.8f,
            });
            Transform w = piece.Body.transform;
            foreach (string n in new[] { "Chevrons", "Top Plate", "Bounce Arrow", "Corner Stud" })
                if (Child(w, n) == null) failures.Add($"wedge has no {n}");
            AssertYellow(Child(w, "Chevrons"), "Chevrons", failures);
            AssertYellow(Child(w, "Top Plate"), "Top Plate", failures);
            Transform plate = Child(w, "Top Plate");
            if (plate != null && plate.GetComponent<Renderer>().bounds.min.y < w.GetComponent<Renderer>().bounds.max.y - 1e-4f)
                failures.Add("Top Plate sits below the wedge top");

            MeshCollider[] mcs = w.GetComponents<MeshCollider>();
            if (mcs.Length != 1 || !mcs[0].convex || mcs[0].sharedMesh == null || mcs[0].sharedMesh.name != "Wedge")
                failures.Add("wedge no longer has exactly one convex MeshCollider from the Wedge mesh");

            CoverPiece box = MapRuntime.BuildCover(wedgeRoot, new MapEntity
            {
                id = "b", kind = "cover", shape = "box", x = 10f, z = 0f, width = 6f, depth = 1f, height = 1.5f,
            });
            BoxCollider bc = box.Body.GetComponent<BoxCollider>();
            if (bc == null || bc.size != new Vector3(6f, 1.5f, 1f)) failures.Add($"barrier collider size changed: {(bc == null ? "none" : bc.size.ToString())}");

            Assert.IsEmpty(failures, string.Join("; ", failures));
        }
    }
}
