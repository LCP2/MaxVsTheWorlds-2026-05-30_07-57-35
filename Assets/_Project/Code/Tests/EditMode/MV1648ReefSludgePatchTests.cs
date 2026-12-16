using System.Linq;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Rendering;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1648 AC1 (MV-465 Rule 1, one test): building the real Reef config yields exactly ONE sludge
    /// patch mesh object for area a2's connected sludge rects (16 authored rects; one cube each before
    /// this ticket), and that object's renderer resolves a body colour within 0.05 per channel of
    /// (0.133, 0.180, 0.055). Resolved material colour (Tier 2), never an authored constant.
    ///
    /// Fails to compile on the base commit (1a291a1): <c>ReefSludgePatch</c> does not exist there.
    /// </summary>
    public sealed class MV1648ReefSludgePatchTests
    {
        [Test]
        public void ReefA2_BuildsOneSludgePatchWithOilyBodyColour()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.Reef);
            Assert.IsNotNull(cfg);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);

            var host = new GameObject("MV1648 Reef Probe Root");
            try
            {
                MapRuntime.Build(map, host.transform);

                ReefSludgePatch[] a2 = host.GetComponentsInChildren<ReefSludgePatch>(true)
                    .Where(p => p.SourceIds.Any(id => id.StartsWith("a2_"))).ToArray();
                Assert.AreEqual(1, a2.Length, "area a2's connected sludge rects must merge into exactly one patch mesh object");

                Color body = a2[0].GetComponent<MeshRenderer>().sharedMaterial.color;
                Assert.AreEqual(0.133f, body.r, 0.05f, "body R");
                Assert.AreEqual(0.180f, body.g, 0.05f, "body G");
                Assert.AreEqual(0.055f, body.b, 0.05f, "body B");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
