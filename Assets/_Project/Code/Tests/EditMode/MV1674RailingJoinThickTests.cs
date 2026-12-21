using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Rendering;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1674 - ONE test (MV-465 Rule 1), Tier 2 resolved values: railing ends 0.6 m apart join into one
    /// corner, 0.9 m apart stay separate, and the built rail cross-section is 1.5x the MV-1502 size.</summary>
    public sealed class MV1674RailingJoinThickTests
    {
        [Test]
        public void RailEnds_06mApartJoin_09mApartDont_AndPostIs15xThicker()
        {
            // 6 m run along X ending at x=6; a 4 m run along Z starting 0.6 m beyond (x=6.6): ends 0.6 m apart.
            var near = RailingJunctions.Resolve(new List<(Vector3, Vector3)>
            {
                (new Vector3(3f, 0f, 4f), new Vector3(6f, 1.1f, 0.2f)),
                (new Vector3(6.6f, 0f, 2f), new Vector3(0.2f, 1.1f, 4f)),
            });
            Assert.AreEqual(1, near.JunctionPosts.Count, "0.6 m apart: one joined corner");
            Assert.AreEqual(near.Runs[0].EndPoint.x, near.JunctionPosts[0].x, 0.02f, "run0 rail reaches the corner (gap <= 0.02)");
            Assert.AreEqual(near.Runs[1].StartPoint.z, near.JunctionPosts[0].z, 0.02f, "run1 rail reaches the corner (gap <= 0.02)");

            var far = RailingJunctions.Resolve(new List<(Vector3, Vector3)>
            {
                (new Vector3(3f, 0f, 4f), new Vector3(6f, 1.1f, 0.2f)),
                (new Vector3(6.9f, 0f, 2f), new Vector3(0.2f, 1.1f, 4f)),
            });
            Assert.AreEqual(0, far.JunctionPosts.Count, "0.9 m apart: stay separate");

            // Built post cross-section: base MV-1502 post was 0.09 m square; the mesh's across-run extent is the post width.
            GameObject host = new GameObject("MV1674 host");
            try
            {
                GameObject rail = CityKit.BuildRailing(host.transform, Vector3.zero, new Vector3(6f, 1.1f, 0.2f));
                Mesh m = rail.GetComponentInChildren<MeshFilter>().sharedMesh;
                Assert.AreEqual(0.09f * 1.5f, m.bounds.size.z, 0.09f * 1.5f * 0.05f, "post width 1.5x base 0.09 m");
            }
            finally { Object.DestroyImmediate(host); }
        }
    }
}
