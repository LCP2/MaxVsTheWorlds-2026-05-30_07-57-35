using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1500: Reef and Mothership destructible cover is authored in 2 m sections (as the City, MV-1498).
    /// Builds both worlds and asserts from the built objects: no non-secret destructible box collider is
    /// longer than 2.05 m along its long axis (for the 28 sections of the 14 square 3 x 3 pieces: along its shorter axis), and the destructible box counts are 101 (Reef) / 63 (Mothership).
    /// </summary>
    public sealed class MV1500ReefShipDestructibleSectionsTests
    {
        private const float MaxSection = 2.05f;

        // The 14 square 3 x 3 Mothership pieces are split along one axis only (1.5 x 3 sections): a block, not a row.
        private static readonly string[] SquarePieces =
        {
            "a1_crate1", "a5_cover2", "a5_cover5", "a5_cover7", "a6_cover3", "a6_cover8", "a6_cover12",
            "a13_cover3", "a13_cover9", "a13_cover10", "a21_cover5", "a21_cover9", "a27_cover4", "a27_cover9",
        };

        private static bool IsSquareSection(string id)
        {
            foreach (string p in SquarePieces)
                if (id == p + "_1" || id == p + "_2") return true;
            return false;
        }

        [TestCase(WorldLibrary.World3, 101)]
        [TestCase(WorldLibrary.Mothership, 63)]
        public void DestructibleCoverIsInTwoMetreSections(string key, int expectedBoxes)
        {
            WorldConfig cfg = WorldLibrary.Load(key);
            Assert.IsNotNull(cfg);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);

            var secretIds = new HashSet<string>();
            foreach (MapEntity e in map.entities)
                if (e != null && e.secret) secretIds.Add(e.id);

            var host = new GameObject("MV1500 host");
            try
            {
                MapRuntime.Build(map, host.transform);
                DestructibleCover[] covers = host.GetComponentsInChildren<DestructibleCover>(true);

                var tooLong = new List<string>();
                int boxes = 0;
                foreach (DestructibleCover c in covers)
                {
                    c.Build();
                    if (secretIds.Contains(c.Id)) continue;
                    if (!(c.GetComponent<Collider>() is BoxCollider box)) continue;
                    boxes++;
                    Vector3 s = box.transform.lossyScale;
                    float ax = Mathf.Abs(box.size.x * s.x), az = Mathf.Abs(box.size.z * s.z);
                    float len = IsSquareSection(c.Id) ? Mathf.Min(ax, az) : Mathf.Max(ax, az);
                    if (len > MaxSection) tooLong.Add($"{c.Id} {len:F2} m");
                }

                Assert.IsEmpty(tooLong, $"{key}: {tooLong.Count} destructible box colliders longer than {MaxSection} m: " +
                    string.Join(", ", tooLong.GetRange(0, Mathf.Min(8, tooLong.Count))));
                Assert.AreEqual(expectedBoxes, boxes, $"{key}: destructible box count");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
