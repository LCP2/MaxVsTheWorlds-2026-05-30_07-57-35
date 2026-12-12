using System.Linq;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.VFX;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1576: the Water Bomb splash is flat water on the ground, never a camera-facing
    /// white disc standing over the robots. Resolved values only (renderer mode, particle start size,
    /// world y, property-block colour).</summary>
    public sealed class MV1576WaterBombSplashV2Tests
    {
        [Test]
        public void Splash_IsFlatTranslucentWater_NoCameraFacingDisc()
        {
            const float R = 1.65f;
            var impact = new Vector3(4f, 0.7f, -2f);   // non-zero ground y, so "on the ground" is a real check
            var go = new GameObject("mv1576-splash");
            try
            {
                var vfx = go.AddComponent<WaterBalloonSplashVfx>();
                vfx.Init(R);
                vfx.Play(impact);

                // No big camera-facing disc: every particle renderer that billboards must be small.
                // (Burst/column systems are unparented, so search the scene by name.)
                var systems = Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None)
                    .Where(ps => ps.name.StartsWith("WaterBalloon")).ToArray();
                foreach (var ps in systems)
                {
                    var r = ps.GetComponent<ParticleSystemRenderer>();
                    if (r.renderMode != ParticleSystemRenderMode.Billboard) continue;
                    Assert.That(ps.main.startSize.constantMax, Is.LessThanOrEqualTo(0.3f),
                        $"'{ps.name}' is a Billboard with startSize {ps.main.startSize.constantMax} m - a camera-facing disc");
                }

                // Sheet reaches exactly R at 0.45 s.
                vfx.Tick(0.3f);
                var groundRings = go.GetComponentsInChildren<GroundRing>(false);
                Assert.That(groundRings.Length, Is.GreaterThan(0), "no ground layers visible at 0.3 s");
                foreach (var g in groundRings)
                    Assert.That(g.transform.position.y, Is.EqualTo(impact.y).Within(0.05f),
                        $"ground layer '{g.name}' world y must sit on the ground");
                vfx.Tick(0.15f);
                Assert.That(vfx.CurrentRingRadius, Is.EqualTo(R).Within(0.05f), "sheet radius at 0.45 s");

                // Wet patch: visible at 1.4 s, gone by 1.8 s, and a glossy teal - not black/navy.
                vfx.Tick(0.95f);
                Assert.IsTrue(vfx.WetPatchVisible, "wet patch visible at 1.4 s");
                var patch = go.GetComponentsInChildren<MeshRenderer>(false).First(m => m.name == "SplashWetPatch");
                var mpb = new MaterialPropertyBlock();
                patch.GetPropertyBlock(mpb);
                Color c = mpb.GetColor("_BaseColor");
                Assert.That(c.r, Is.GreaterThan(0.1f), $"wet patch R ({c})");
                Assert.That(c.g, Is.GreaterThan(0.1f), $"wet patch G ({c})");
                Assert.That(c.b, Is.GreaterThan(0.1f), $"wet patch B ({c})");
                vfx.Tick(0.4f);
                Assert.IsFalse(vfx.WetPatchVisible, "wet patch gone by 1.8 s");
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
