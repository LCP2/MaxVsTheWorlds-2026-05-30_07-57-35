using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Player;
using MaxWorlds.UI;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1676: a HUD bar fill is exactly fraction x frame length at every frame length - the
    /// rounded end caps clip it instead of padding it to cap width (138/500 health drew ~75% full on a short bar).
    /// Resolved rect widths after Tick (Tier 2).</summary>
    public sealed class MV1676BarFillExactFractionTests
    {
        [Test]
        public void FillWidthIsExactlyFractionOfFrameLengthOnShortAndFullBars()
        {
            var root = new GameObject("MV-1676 root", typeof(RectTransform));
            var maxGo = new GameObject("Max", typeof(CharacterController), typeof(PlayerController));
            try
            {
                var health = maxGo.AddComponent<PlayerHealth>();
                health.Initialize();
                var bars = new MaxStatusBars((RectTransform)root.transform, (RectTransform)root.transform);
                foreach (float ratio in new[] { 0.25f, 1f })
                {
                    bars.SetBarRatios(ratio, ratio);
                    foreach (float f in new[] { 0.276f, 1f, 0.01f })
                    {
                        health.Initialize();
                        if (f < 1f) health.TakeDamage(new DamageInfo(health.Max * (1f - f), maxGo.transform.position, Vector3.forward, Team.Enemy));
                        bars.Tick(10f, 0f, health, f, Color.cyan);
                        AssertFraction(bars.HealthFill, bars.HealthRect, f, $"health {f} at ratio {ratio}");
                        AssertFraction(bars.WeaponFill, bars.WeaponRect, f, $"capacity {f} at ratio {ratio}");
                    }
                    bars.Tick(10f, 0f, health, 0.25f, Color.cyan);
                    AssertFraction(bars.WeaponFill, bars.WeaponRect, 0.25f, $"capacity 0.25 at ratio {ratio}");
                }
            }
            finally { Object.DestroyImmediate(maxGo); Object.DestroyImmediate(root); }
        }

        private static void AssertFraction(UnityEngine.UI.Image fill, RectTransform frame, float f, string what)
        {
            Assert.That(fill.enabled, Is.True, what + ": visible");
            float len = frame.rect.width;
            float w = fill.rectTransform.rect.width;
            Assert.That(w, Is.EqualTo(f * len).Within(2f), what + ": fill width vs fraction x " + len);
            if (f <= 0.01f) Assert.That(w, Is.LessThanOrEqualTo(0.03f * len), what + ": 1% stays tiny");
        }
    }
}
