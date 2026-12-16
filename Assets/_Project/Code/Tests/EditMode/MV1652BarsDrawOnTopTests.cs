using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using MaxWorlds.Core;
using MaxWorlds.UI;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1652 AC1: every graphic on the shared enemy bar canvas draws with a material whose ZTest resolves
    /// to Always, so Reef geometry in front of a bar can never cut through it. Tier 2: reads the resolved
    /// material value. Guards MV-1652.
    /// </summary>
    public sealed class MV1652BarsDrawOnTopTests
    {
        private sealed class Stub : IHealthReadout
        {
            public float HealthNormalized => 0.5f;
            public float HealthCurrent => 5f;
            public string ReadoutName => "CLAM";
            public bool IsAlive => true;
        }

        [Test]
        public void EnemyBarGraphics_ResolveZTestAlways()
        {
            var go = new GameObject("MV1652Unit");
            try
            {
                var bar = WorldHealthBar.Attach(go, new Stub(), 1.1f, 1.5f, alwaysShow: true);
                var graphics = bar.BarRectTransform.GetComponentsInChildren<Graphic>(true);
                Assert.Greater(graphics.Length, 0, "setup failure: the bar has no graphics");
                foreach (var g in graphics)
                {
                    Material m = g.material;
                    Assert.IsTrue(m != null && m.HasProperty("_ZTest"),
                        $"{g.name}: bar graphic must use a material with a ZTest setting, got '{(m != null ? m.shader.name : "null")}'");
                    Assert.AreEqual((float)CompareFunction.Always, m.GetFloat("_ZTest"),
                        $"{g.name}: bar graphic ZTest must resolve to Always");
                }
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
