using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Pickups;
using MaxWorlds.Player;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1509 — Max's status moved from a floating bar to two fixed HUD bars. For health fractions
    /// 0.5 / 0.3 / 0.1 the state the HUD actually draws from (<see cref="HudController.MaxStatus"/>,
    /// set by the same Tick the frame loop runs) must be Normal / Low / Critical, and the critical
    /// vignette Image must be enabled only for Critical.
    /// </summary>
    public sealed class MV1509MaxStatusBarsTests
    {
        private GameObject _maxGo, _hudGo;

        [TearDown]
        public void TearDown()
        {
            if (_hudGo != null)
            {
                typeof(HudController).GetMethod("OnDisable", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(_hudGo.GetComponent<HudController>(), null);
                Object.DestroyImmediate(_hudGo);
            }
            if (_maxGo != null) Object.DestroyImmediate(_maxGo);
            WeaponSystemState.Reset();
        }

        [TestCase(0.5f, MaxStatusState.Normal, false)]
        [TestCase(0.3f, MaxStatusState.Low, false)]
        [TestCase(0.1f, MaxStatusState.Critical, true)]
        public void StatusStateAndVignetteFollowHealth(float fraction, MaxStatusState expected, bool vignette)
        {
            WeaponSystemState.Reset();
            _maxGo = new GameObject("Max", typeof(CharacterController), typeof(PlayerController));
            var health = _maxGo.AddComponent<PlayerHealth>();
            health.Initialize();
            health.TakeDamage(new DamageInfo(health.Max * (1f - fraction), _maxGo.transform.position,
                                             Vector3.forward, Team.Enemy));
            Assert.That(health.Normalized, Is.EqualTo(fraction).Within(0.001f), "fixture: Max's real HP fraction");

            _hudGo = new GameObject("HUD");
            var hud = _hudGo.AddComponent<HudController>();
            typeof(HudController).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(hud, null);

            hud.TickMaxStatus(0.016f, 1f);

            Assert.That(hud.MaxStatus, Is.EqualTo(expected));
            Assert.That(hud.CriticalVignetteEnabled, Is.EqualTo(vignette));
        }

        // MV-1517: resolved view values - 24 px bars, both fills left-anchored at fraction x track width,
        // track alpha 0.45 / fill alpha 0.85 (MV-1523).
        [Test]
        public void BarsAreThinLeftAnchoredAndTranslucent()
        {
            WeaponSystemState.Reset();
            _maxGo = new GameObject("Max", typeof(CharacterController), typeof(PlayerController));
            var health = _maxGo.AddComponent<PlayerHealth>();
            health.Initialize();
            health.TakeDamage(new DamageInfo(health.Max * 0.5f, _maxGo.transform.position,
                                             Vector3.forward, Team.Enemy));

            _hudGo = new GameObject("HUD");
            var hud = _hudGo.AddComponent<HudController>();
            typeof(HudController).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(hud, null);
            var bars = hud.MaxStatusView;
            bars.ApplyLayout(true);
            bars.Tick(0.016f, 1f, health, 0.5f, Color.cyan);

            Assert.That(bars.HealthRect.rect.height, Is.EqualTo(48f).Within(0.01f), "bar height");
            Assert.That(bars.WeaponRect.rect.height, Is.EqualTo(48f).Within(0.01f), "bar height");
            AssertFill(bars.HealthRect, Img(bars.HealthRect, "Health Fill"), 0.5f);
            AssertFill(bars.WeaponRect, Img(bars.WeaponRect, "Weapon Fill"), 0.5f);
            Assert.That(Img(bars.HealthRect, "BG").color.a, Is.EqualTo(0.45f).Within(0.01f), "track alpha");
            Assert.That(Img(bars.WeaponRect, "BG").color.a, Is.EqualTo(0.45f).Within(0.01f), "track alpha");
            Assert.That(Img(bars.HealthRect, "Health Fill").color.a, Is.EqualTo(0.85f).Within(0.01f), "fill alpha");
            Assert.That(Img(bars.WeaponRect, "Weapon Fill").color.a, Is.EqualTo(0.85f).Within(0.01f), "fill alpha");
        }

        // MV-1518: Low/Critical warn by blinking the fill's brightness only; the bar never changes size or position.
        [TestCase(0.30f)]
        [TestCase(0.10f)]
        public void LowHealthBlinksFillColourWithoutMovingOrScalingBar(float fraction)
        {
            WeaponSystemState.Reset();
            _maxGo = new GameObject("Max", typeof(CharacterController), typeof(PlayerController));
            var health = _maxGo.AddComponent<PlayerHealth>();
            health.Initialize();
            health.TakeDamage(new DamageInfo(health.Max * (1f - fraction), _maxGo.transform.position,
                                             Vector3.forward, Team.Enemy));

            _hudGo = new GameObject("HUD");
            var hud = _hudGo.AddComponent<HudController>();
            typeof(HudController).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(hud, null);
            var bars = hud.MaxStatusView;
            bars.ApplyLayout(true);
            bars.Tick(0.016f, 0f, health, 0.5f, Color.cyan);
            Vector2 basePos = bars.HealthRect.anchoredPosition;
            var fill = Img(bars.HealthRect, "Health Fill");

            float minB = float.MaxValue, maxB = float.MinValue;
            for (int i = 0; i <= 60; i++)
            {
                bars.Tick(1f / 60f, i / 60f, health, 0.5f, Color.cyan);
                Assert.That(bars.HealthRect.localScale, Is.EqualTo(Vector3.one), "scale at tick " + i);
                Assert.That(bars.HealthRect.anchoredPosition, Is.EqualTo(basePos), "position at tick " + i);
                Color c = fill.color;
                float b = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                minB = Mathf.Min(minB, b);
                maxB = Mathf.Max(maxB, b);
            }
            Assert.That(maxB - minB, Is.GreaterThan(0.1f), "fill brightness varies over 1 s");
        }

        // MV-1523: the HUD v2 top cluster - 260x48 pills (MV-1667) mirrored about the centre, shield badge between,
        // booster capsule only while a booster is active, and no HEALTH/WEAPON text.
        [Test]
        public void TopClusterIsTwoMirroredPillsWithShieldBadgeAndCapsule()
        {
            WeaponSystemState.Reset();
            BoosterState.Clear();
            _maxGo = new GameObject("Max", typeof(CharacterController), typeof(PlayerController));
            var health = _maxGo.AddComponent<PlayerHealth>();
            health.Initialize();

            _hudGo = new GameObject("HUD");
            var hud = _hudGo.AddComponent<HudController>();
            typeof(HudController).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(hud, null);
            var bars = hud.MaxStatusView;
            bars.Tick(0.016f, 1f, health, 0.5f, Color.cyan);
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(bars.HealthRect);

            Assert.That(bars.HealthRect.rect.size.x, Is.EqualTo(260f).Within(0.01f), "health width");
            Assert.That(bars.HealthRect.rect.size.y, Is.EqualTo(48f).Within(0.01f), "health height");
            Assert.That(bars.WeaponRect.rect.size.x, Is.EqualTo(260f).Within(0.01f), "weapon width");
            Assert.That(bars.WeaponRect.rect.size.y, Is.EqualTo(48f).Within(0.01f), "weapon height");
            Assert.That(bars.HealthRect.anchoredPosition.x, Is.EqualTo(-bars.WeaponRect.anchoredPosition.x - 260f).Within(0.01f), "mirror x (bars are left-anchored, MV-1537)");
            Assert.That(bars.HealthRect.anchoredPosition.y, Is.EqualTo(bars.WeaponRect.anchoredPosition.y).Within(0.01f), "same y");
            Assert.That(bars.HealthRect.anchoredPosition.x + 260f, Is.EqualTo(-60f).Within(0.01f), "health full-width right edge at centre-60");
            Assert.That(bars.BadgeRect.anchoredPosition.x, Is.EqualTo(0f).Within(0.01f), "badge centred");
            Assert.That(bars.BadgeRect.rect.size.x, Is.EqualTo(80f).Within(0.01f), "badge width");
            Assert.That(bars.BadgeRect.rect.size.y, Is.EqualTo(84f).Within(0.01f), "badge height");

            bars.SetForceFieldBadge(true, 0.62f);
            bars.Tick(0.016f, 1f, health, 0.5f, Color.cyan);
            Assert.That(bars.BadgeFill.fillAmount, Is.EqualTo(0.62f).Within(0.001f), "badge fill");
            Assert.That(bars.BadgeNumber.text, Is.EqualTo("62"));
            bars.SetForceFieldBadge(false, 0f);
            bars.Tick(0.016f, 1f, health, 0.5f, Color.cyan);
            Assert.That(bars.BadgeNumber.text, Is.Empty, "no number while the shield is down");

            Assert.That(bars.BoosterVisible, Is.False, "capsule hidden with no booster");
            BoosterState.Collect(BoosterKind.Overdrive); BoosterState.Use(BoosterKind.Overdrive);
            try
            {
                bars.Tick(0.016f, 1f, health, 0.5f, Color.cyan);
                Assert.That(bars.BoosterVisible, Is.True, "capsule shown while a booster is active");
            }
            finally { BoosterState.Clear(); }
            bars.Tick(0.016f, 1f, health, 0.5f, Color.cyan);
            Assert.That(bars.BoosterVisible, Is.False, "capsule hidden again");

            foreach (var root in new[] { bars.HealthRect, bars.WeaponRect })
                foreach (var t in root.GetComponentsInChildren<UnityEngine.UI.Text>(true))
                    Assert.That(t.text, Does.Not.Contain("HEALTH").And.Not.Contain("WEAPON"), "no label text on the bars");
        }

        private static UnityEngine.UI.Image Img(RectTransform bar, string child) =>
            bar.Find(child).GetComponent<UnityEngine.UI.Image>();

        private static void AssertFill(RectTransform track, UnityEngine.UI.Image fill, float fraction)
        {
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(track);
            var corners = new Vector3[4];
            var tc = new Vector3[4];
            track.GetLocalCorners(tc);
            fill.rectTransform.GetWorldCorners(corners);
            for (int i = 0; i < 4; i++) corners[i] = track.InverseTransformPoint(corners[i]);
            Assert.That(corners[0].x, Is.EqualTo(tc[0].x).Within(0.01f), "fill left edge == track left edge");
            Assert.That(corners[2].x - corners[0].x, Is.EqualTo(fraction * track.rect.width).Within(0.5f), "fill width");
        }
    }
}
