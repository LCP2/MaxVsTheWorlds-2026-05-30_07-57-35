using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Player;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1667: HEALTH / CAPACITY captions and bars are 2x their pre-ticket size and the top strip stays clear.
    /// Resolved values only: the caption's font-resolved preferred height against a 16 px reference Text (the pre-ticket
    /// size), the bar's laid-out rect height against 24 (its pre-ticket height), and rect gaps in canvas px at 2556x1179.</summary>
    public sealed class MV1667HudBarsTwiceAsLargeTests
    {
        private GameObject _maxGo, _hudGo;

        [TearDown]
        public void TearDown()
        {
            if (_hudGo != null)
            {
                typeof(HudController).GetMethod("OnDestroy", BindingFlags.NonPublic | BindingFlags.Instance)?
                    .Invoke(_hudGo.GetComponent<HudController>(), null);
                Object.DestroyImmediate(_hudGo);
            }
            if (_maxGo != null) Object.DestroyImmediate(_maxGo);
        }

        private static Rect Local(RectTransform r, RectTransform space)
        {
            var c = new Vector3[4];
            r.GetWorldCorners(c);
            var a = space.InverseTransformPoint(c[0]); var b = space.InverseTransformPoint(c[2]);
            return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        }

        private static Rect Shift(Rect r, float dx) => new Rect(r.x + dx, r.y, r.width, r.height);

        private static RectTransform Find(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<RectTransform>(true))
                if (t.name == name) return t;
            Assert.Fail("no '" + name + "' in the HUD");
            return null;
        }

        private static Rect CaptionRect(Text t, RectTransform space)
        {
            var holder = (RectTransform)t.transform.parent;
            var o = Local(holder, space);
            float x = holder.pivot.x >= 1f ? o.xMax - t.preferredWidth : o.xMin;   // right-aligned captions hang left of their anchor
            return new Rect(x, o.yMin, t.preferredWidth, t.preferredHeight);
        }

        [Test]
        public void CaptionsAndBarsAreTwiceAsLargeAndClearOfTheTopStrip()
        {
            WeaponSystemState.Reset();
            _maxGo = new GameObject("Max", typeof(CharacterController), typeof(PlayerController));
            var health = _maxGo.AddComponent<PlayerHealth>();
            health.Initialize();
            _hudGo = new GameObject("HUD");
            var hud = _hudGo.AddComponent<HudController>();
            typeof(HudController).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(hud, null);
            var bars = hud.MaxStatusView;
            bars.SetSecondary(new MaxStatusBars.SecondaryState { Owned = true, Fraction = 1f, Color = Color.white, Glyph = "R", Ammo = 23 });
            bars.Tick(0.016f, 1f, health, 1f, Color.cyan);
            LayoutRebuilder.ForceRebuildLayoutImmediate(bars.HealthRect);

            var refText = new GameObject("ref", typeof(RectTransform)).AddComponent<Text>();
            try
            {
                refText.font = bars.HealthCaption.font;
                refText.fontStyle = bars.HealthCaption.fontStyle;
                refText.fontSize = 16;                                  // the pre-ticket caption size
                refText.horizontalOverflow = HorizontalWrapMode.Overflow;
                refText.text = bars.HealthCaption.text;
                Assert.That(bars.HealthCaption.preferredWidth / refText.preferredWidth, Is.EqualTo(2f).Within(0.1f), "caption text size 2x (glyph advance; line height is integer-quantised, 36 vs 17 px)");
            }
            finally { Object.DestroyImmediate(refText.gameObject); }
            Assert.That(bars.HealthRect.rect.height / 24f, Is.EqualTo(2f).Within(0.1f), "health bar height 2x");
            Assert.That(bars.WeaponRect.rect.height / 24f, Is.EqualTo(2f).Within(0.1f), "capacity bar height 2x");

            // Canvas px at 2556x1179 under the HUD's 1920x1080 / match 0.5 scaler: one ref px = scale screen px.
            float scale = Mathf.Pow(2f, 0.5f * Mathf.Log(2556f / 1920f, 2f) + 0.5f * Mathf.Log(1179f / 1080f, 2f));
            float gap = 8f / scale;
            var space = (RectTransform)bars.HealthRect.parent;

            // Edge-anchored controls sit relative to the canvas edge; the EditMode canvas is not 2556 px wide,
            // so move left-anchored ones / right-anchored ones to where a 2556x1179 canvas would put them.
            float shift = (2556f / scale - space.rect.width) * 0.5f;

            var cluster = new[]
            {
                Local(bars.HealthRect, space), Local(bars.WeaponRect, space),
                CaptionRect(bars.HealthCaption, space), CaptionRect(bars.WeaponCaption, space),
            };
            var others = new[]
            {
                ("badge", Local(bars.BadgeRect, space)),
                ("ammo readout", Local(bars.SecondaryRect, space)),
                ("home", Shift(Local(Find(hud.transform, "Home Button"), space), -shift)),
                ("map", Shift(Local(Find(hud.transform, "Map Button"), space), -shift)),
                ("rig", Shift(Local(Find(hud.transform, "Weapons Button"), space), shift)),
                ("parts", Shift(Local(Find(hud.transform, "Parts"), space), shift)),
            };
            Assert.That(Rect.MinMaxRect(cluster[2].xMin - gap, cluster[2].yMin, cluster[2].xMax + gap, cluster[2].yMax).Overlaps(cluster[3]),
                Is.False, "HEALTH caption " + cluster[2] + " within 8 px of CAPACITY caption " + cluster[3]);
            foreach (var c in cluster)
                foreach (var (name, o) in others)
                {
                    var grown = Rect.MinMaxRect(c.xMin - gap, c.yMin - gap, c.xMax + gap, c.yMax + gap);
                    Assert.That(grown.Overlaps(o), Is.False, "bar/caption " + c + " within 8 px of " + name + " " + o);
                }
        }
    }
}
