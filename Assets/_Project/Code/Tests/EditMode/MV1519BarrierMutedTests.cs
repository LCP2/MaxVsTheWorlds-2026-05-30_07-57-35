using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Rendering;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1519 (the one new test): the City C barrier is a muted, unified block design - 6 full-height
    /// blocks, no hazard cap/stripes/lamps/reflector, resolved colours not bright.</summary>
    public sealed class MV1519BarrierMutedTests
    {
        private GameObject _root;

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        /// <summary>What the lit City material draws: mean of the baked albedo texture times the base tint.</summary>
        private static Color ResolvedLit(Renderer r)
        {
            Material m = r.sharedMaterial;
            var tex = (m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : m.mainTexture) as Texture2D;
            Assert.IsNotNull(tex, "block must wear a baked albedo");
            double rr = 0, gg = 0, bb = 0;
            Color32[] px = tex.GetPixels32();
            foreach (Color32 p in px) { rr += p.r; gg += p.g; bb += p.b; }
            float n = px.Length * 255f;
            Color mean = new Color((float)(rr / n), (float)(gg / n), (float)(bb / n));
            Color tint = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
            return mean * tint;
        }

        [Test]
        public void Barrier_IsSixMutedFullHeightBlocks_WithNoHazardParts()
        {
            LogAssert.ignoreFailingMessages = true;
            _root = new GameObject("MV1519 Root");
            GameObject barrier = CityKit.BuildConcreteBarrier(_root.transform, new Vector3(0f, 0f, 20f), new Vector3(6f, 1.5f, 1f));
            var failures = new List<string>();

            Transform[] all = barrier.GetComponentsInChildren<Transform>(true);
            Transform[] blocks = all.Where(t => t.name.StartsWith("Block")).ToArray();
            if (blocks.Length != 6) failures.Add($"expected 6 Block children, found {blocks.Length}");
            foreach (Transform t in all)
                if (t.name == "Top Cap" || t.name == "Hazard Stripes" || t.name == "Reflector" || t.name.StartsWith("Lamp"))
                    failures.Add($"barrier still has {t.name}");

            float fullH = 1.5f * 0.94f;
            foreach (Transform b in blocks)
            {
                var r = b.GetComponent<Renderer>();
                if (r.bounds.min.y > 0.01f || r.bounds.max.y < fullH - 0.01f)
                    failures.Add($"{b.name} does not span full height (y {r.bounds.min.y:F2}..{r.bounds.max.y:F2})");
                Color c = ResolvedLit(r);
                Color.RGBToHSV(c, out _, out float s, out float v);
                if (s > 0.65f || v > 0.75f) failures.Add($"{b.name} resolved {c} sat {s:F2} val {v:F2} too bright");
            }
            Assert.IsEmpty(failures, string.Join("; ", failures));
        }
    }
}
