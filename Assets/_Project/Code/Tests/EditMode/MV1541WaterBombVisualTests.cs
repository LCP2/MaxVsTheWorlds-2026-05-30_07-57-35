using NUnit.Framework;
using UnityEngine;
using MaxWorlds.VFX;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1541: the Water Bomb must be readable at the play camera and never mistakable for
    /// the hose, and its impact telegraph must be sized to the live splash radius.</summary>
    public sealed class MV1541WaterBombVisualTests
    {
        [Test]
        public void WaterBomb_IsBigNavyAndItsImpactIsSizedToTheLiveRadius()
        {
            // --- projectile: resolved renderer bounds and material colour ---
            var throwVfx = WaterBalloonThrowVfx.Fire(Vector3.zero, new Vector3(0f, 0f, 4f), 1f);
            try
            {
                throwVfx.ApplyProgress(0f);
                var body = throwVfx.transform.Find("Body").GetComponent<MeshRenderer>();
                Assert.That(body.bounds.size.x, Is.EqualTo(0.55f).Within(0.03f),
                    "bomb body diameter (resolved renderer bounds)");

                Color c = body.sharedMaterial.HasProperty("_BaseColor")
                    ? body.sharedMaterial.GetColor("_BaseColor") : body.sharedMaterial.color;
                Color w = WaterVfx.DefaultWaterColor;
                float dist = Mathf.Sqrt((c.r - w.r) * (c.r - w.r) + (c.g - w.g) * (c.g - w.g) + (c.b - w.b) * (c.b - w.b));
                Assert.That(dist, Is.GreaterThan(0.3f), "bomb colour must differ from the hose water colour");
            }
            finally { Object.DestroyImmediate(throwVfx.gameObject); }

            // --- impact: ring holds at exactly R, wet patch lasts the halt duration ---
            foreach (float radius in new[] { 1.10f, 2.20f })
            {
                var go = new GameObject("mv1541-splash");
                try
                {
                    var vfx = go.AddComponent<WaterBalloonSplashVfx>();
                    vfx.Init(radius);
                    vfx.Play(Vector3.zero);
                    vfx.Tick(0.45f);   // MV-1576: the sheet reaches exactly R at 0.45 s
                    Assert.That(vfx.CurrentRingRadius, Is.EqualTo(radius).Within(0.05f),
                        $"ring radius at its hold point for R={radius}");

                    vfx.Tick(1.05f);   // t = 1.4 s
                    Assert.IsTrue(vfx.WetPatchVisible, $"wet patch still visible at 1.4 s (R={radius})");
                    vfx.Tick(0.4f);    // t = 1.8 s
                    Assert.IsFalse(vfx.WetPatchVisible, $"wet patch gone by 1.8 s (R={radius})");
                }
                finally { Object.DestroyImmediate(go); }
            }
        }
    }
}
