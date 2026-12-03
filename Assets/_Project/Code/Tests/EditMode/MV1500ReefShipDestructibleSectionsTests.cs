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
    /// longer than 2.05 m along its long axis, and the destructible box counts are 101 (Reef) / 63 (Mothership).
    /// </summary>
    public sealed class MV1500ReefShipDestructibleSectionsTests
    {
        private const float MaxSection = 2.05f;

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
                    float len = Mathf.Max(Mathf.Abs(box.size.x * s.x), Mathf.Abs(box.size.z * s.z));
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
