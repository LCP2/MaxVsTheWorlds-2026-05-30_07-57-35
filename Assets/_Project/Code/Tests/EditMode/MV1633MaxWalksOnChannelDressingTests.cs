using System.Linq;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1633: Lee, 14 Dec, staging -- in World 2 Max looks to sink INTO the paving kerbs and crossing
    /// boards bordering the sludge channels. Max's controller does step onto them (stepOffset 0.3), but a
    /// 0.2 m kerb still reads as swallowing his legs from the 72-degree camera, so the ticket's own
    /// fallback applies: every walkable channel-dressing surface is flat (resolved world top &lt;= 0.03 m
    /// over the floor datum y = 0). Asserts the RESOLVED collider top of each StructuralFloor box the
    /// channel kit builds in World 2 (Tier 2: world-space bounds after the dressing is built).
    /// </summary>
    public sealed class MV1633MaxWalksOnChannelDressingTests
    {
        private const float MaxTop = 0.03f;

        [Test]
        public void EveryWalkableChannelKerbAndCrossingDeck_IsFlushWithTheFloor()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World2);
            Assert.IsNotNull(cfg);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);

            var root = new GameObject("MV1633 Root").transform;
            try
            {
                MapBuild built = MapRuntime.Build(map, root);
                StormdrainDressing.Dress(root, map, built.Cover);
                Physics.SyncTransforms();

                var dressing = root.GetComponentsInChildren<StructuralFloor>(true)
                    .Where(f => f.GetComponent<BoxCollider>() != null
                                && (f.name.StartsWith("Channel Kerb") || f.name.StartsWith("Crossing")))
                    .ToList();
                Assert.Greater(dressing.Count, 0, "World 2 must build channel kerbs / crossings for this test to mean anything");

                var bad = dressing
                    .Where(f => f.GetComponent<BoxCollider>().bounds.max.y > MaxTop + 0.001f)
                    .Select(f => $"{f.name} top y {f.GetComponent<BoxCollider>().bounds.max.y:F3}")
                    .Distinct().ToList();
                Assert.IsEmpty(bad, $"walkable channel dressing taller than {MaxTop} m swallows Max's feet: {string.Join("; ", bad)}");
            }
            finally
            {
                Object.DestroyImmediate(root.gameObject);
            }
        }
    }
}
