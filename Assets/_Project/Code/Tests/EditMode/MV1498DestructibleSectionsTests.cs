using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1498: City destructible cover is authored in 2 m sections so shooting a row opens a gap of one
    /// section, not the whole row. Builds the City and asserts from the built objects: no non-secret
    /// destructible collider is longer than 2.05 m along its long axis, and breaking the a2 section at
    /// (25.5, 55.0) leaves the sections at (25.5, 53.0) and (25.5, 57.0) standing.
    /// </summary>
    public sealed class MV1498DestructibleSectionsTests
    {
        private const float MaxSection = 2.05f;

        [Test]
        public void CityDestructibleCoverIsInTwoMetreSections_AndABreakOpensOnlyOne()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsNotNull(cfg);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);

            var secretIds = new HashSet<string>();
            foreach (MapEntity e in map.entities)
                if (e != null && e.secret) secretIds.Add(e.id);

            var host = new GameObject("MV1498 host");
            try
            {
                MapRuntime.Build(map, host.transform);
                DestructibleCover[] covers = host.GetComponentsInChildren<DestructibleCover>(true);
                Assert.Greater(covers.Length, 0, "setup failure: the City must build destructible cover");

                var tooLong = new List<string>();
                DestructibleCover mid = null, south = null, north = null;
                foreach (DestructibleCover c in covers)
                {
                    c.Build();
                    Vector3 p = c.transform.position;
                    if (Near(p, 25.5f, 55.0f)) mid = c;
                    else if (Near(p, 25.5f, 53.0f)) south = c;
                    else if (Near(p, 25.5f, 57.0f)) north = c;

                    if (secretIds.Contains(c.Id)) continue;
                    Collider col = c.GetComponent<Collider>();
                    if (col == null) continue;
                    float len;
                    if (col is BoxCollider box)
                    {
                        Vector3 s = box.transform.lossyScale;
                        len = Mathf.Max(Mathf.Abs(box.size.x * s.x), Mathf.Abs(box.size.z * s.z));
                    }
                    else len = Mathf.Max(col.bounds.size.x, col.bounds.size.z);
                    if (len > MaxSection) tooLong.Add($"{c.Id} {len:F2} m");
                }

                Assert.IsEmpty(tooLong, $"{tooLong.Count} destructible colliders longer than {MaxSection} m: " +
                    string.Join(", ", tooLong.GetRange(0, Mathf.Min(8, tooLong.Count))));

                Assert.IsNotNull(mid, "no destructible section at (25.5, 55.0)");
                Assert.IsNotNull(south, "no destructible section at (25.5, 53.0)");
                Assert.IsNotNull(north, "no destructible section at (25.5, 57.0)");

                mid.TakeDamage(new DamageInfo(100000f, mid.transform.position + Vector3.up * 3f, Vector3.down, Team.Player));

                Assert.IsTrue(mid.IsBroken, "the hit section must break");
                Assert.IsFalse(south.IsBroken, "the neighbouring section at (25.5, 53.0) must still stand");
                Assert.IsFalse(north.IsBroken, "the neighbouring section at (25.5, 57.0) must still stand");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        private static bool Near(Vector3 p, float x, float z) =>
            Mathf.Abs(p.x - x) < 0.1f && Mathf.Abs(p.z - z) < 0.1f;
    }
}
