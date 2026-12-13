using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using MaxWorlds.VFX;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1617: the Water Bomb splash is depth-tested (robots and props hide it) and has no spokes.</summary>
    public sealed class MV1617SplashDepthTests
    {
        [Test]
        public void Splash_IsDepthTested_AndHasNoSpokes()
        {
            var go = new GameObject("mv1617-splash");
            try
            {
                var vfx = go.AddComponent<WaterBalloonSplashVfx>();
                vfx.Init(1.65f);
                vfx.Play(Vector3.zero);
                vfx.Tick(0.2f);
                var renderers = go.GetComponentsInChildren<Renderer>(true);
                Assert.That(renderers.Length, Is.GreaterThan(0));
                foreach (var r in renderers)
                {
                    StringAssert.DoesNotContain("Spoke", r.name);
                    var m = r.sharedMaterial;
                    Assert.IsNotNull(m, r.name);
                    Assert.That(m.renderQueue, Is.LessThan((int)RenderQueue.Overlay), r.name + " queue");
                    if (m.HasProperty("_ZTest"))
                        Assert.That(m.GetFloat("_ZTest"), Is.EqualTo((float)CompareFunction.LessEqual), r.name + " ZTest");
                }
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
