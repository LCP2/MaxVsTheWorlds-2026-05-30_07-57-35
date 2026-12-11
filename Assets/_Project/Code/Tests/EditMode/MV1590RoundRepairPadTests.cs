using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1590: the repair pad is a true circle whose rim IS the recharge ring. Tier 2: resolved mesh
    /// readouts. Fails on the base commit (quad ring renderers; arc radii 0.80/0.92 x bay radius).
    /// </summary>
    public sealed class MV1590RoundRepairPadTests
    {
        private GameObject _go;

        [SetUp]
        public void SetUp() { RepairBay.ResetRegistry(); }

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
            RepairBay.ResetRegistry();
        }

        [Test]
        public void PadIsRadial_ArcIsTheRim_AndHalfProgressSweeps180()
        {
            _go = new GameObject("MV-1590 Bay");
            RepairBay bay = _go.AddComponent<RepairBay>();
            bay.SetId("mv1590");
            bay.Build();
            RepairBay.ApplyCheckpointStates(new[] { "mv1590" }, new[] { RepairBay.RechargeSeconds * 0.5f }, null);
            Assert.AreEqual(0.5f, bay.Progress, 0.01f);

            int count = 0;
            foreach (MeshRenderer r in bay.PadRenderers())
            {
                count++;
                Mesh m = r.GetComponent<MeshFilter>().sharedMesh;
                Assert.Greater(m.vertexCount, 8, $"{r.name} is a quad/box footprint ({m.vertexCount} verts)");
            }
            Assert.Greater(count, 0);

            Assert.AreEqual(1.80f, bay.ArcInnerRadius, 0.02f, "arc inner radius (m)");
            Assert.AreEqual(2.00f, bay.ArcOuterRadius, 0.02f, "arc outer radius (m)");
            Assert.AreEqual(180f, bay.ArcSweepDegrees, 3f, "arc sweep at Progress 0.5 (deg)");
        }
    }
}
