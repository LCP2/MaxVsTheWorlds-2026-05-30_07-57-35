using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1615 (the one new test): the top-bar AMMO readout is one line, its icon sits inside its parent, and nothing overlaps at 1920x1080 and 852x393.</summary>
    public sealed class MV1615AmmoReadoutOneLineTests
    {
        [TearDown] public void TearDown() { WeaponSystemState.Reset(); PickupWallet.Reset(); }

        private static void Invoke(Object c, string m) =>
            c.GetType().GetMethod(m, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(c, null);

        private static RectTransform Find(GameObject go, string name)
        {
            foreach (var t in go.GetComponentsInChildren<RectTransform>(true)) if (t.name == name) return t;
            return null;
        }

        private static Rect InRoot(RectTransform root, RectTransform r)
        {
            var c = new Vector3[4];
            r.GetWorldCorners(c);
            Vector3 lo = root.InverseTransformPoint(c[0]), hi = root.InverseTransformPoint(c[2]);
            return Rect.MinMaxRect(lo.x - root.rect.xMin, lo.y - root.rect.yMin, hi.x - root.rect.xMin, hi.y - root.rect.yMin);
        }

        [Test]
        public void AmmoReadoutIsOneLineIconInsideParentAndClearAtBothSizes_MV1615()
        {
            foreach (var size in new[] { new Vector2(1920f, 1080f), new Vector2(852f, 393f) })
                Check(size.x, size.y);
        }

        private static void Check(float w, float h)
        {
            WeaponSystemState.Reset(); PickupWallet.Reset();
            PickupWallet.SetRocketCapacity(999);
            PickupWallet.SetPowerCellSecondary(999);
            var hudGo = new GameObject("HUD");
            var camGo = new GameObject("MV1615 Cam", typeof(Camera));
            RenderTexture rt = null;
            HudController hud = null;
            try
            {
                hud = hudGo.AddComponent<HudController>();
                Invoke(hud, "Awake"); Invoke(hud, "OnEnable");

                float scale = Mathf.Pow(2f, Mathf.Lerp(Mathf.Log(w / 1920f, 2f), Mathf.Log(h / 1080f, 2f), 0.5f));
                float cw = w / scale, ch = h / scale;
                var canvas = hudGo.GetComponentInChildren<Canvas>();
                hudGo.GetComponentInChildren<CanvasScaler>().enabled = false;
                canvas.scaleFactor = 1f;
                rt = new RenderTexture(Mathf.RoundToInt(cw), Mathf.RoundToInt(ch), 16);
                var cam = camGo.GetComponent<Camera>();
                cam.targetTexture = rt; cam.aspect = cw / ch;
                canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = cam; canvas.planeDistance = 1f;

                var bars = hud.MaxStatusView;
                var st = SecondaryHudResolver.Resolve(null, null);
                st.Owned = true; st.Ammo = 999;
                bars.SetSecondary(st);
                bars.Tick(0.016f, 0f, null, 1f, Color.cyan);
                Canvas.ForceUpdateCanvases();

                var safe = Find(hudGo, "Safe Area");
                string at = $"{w}x{h}";
                foreach (var t in new[] { bars.SecondaryAmmoText, bars.SecondaryCaptionText })
                {
                    t.cachedTextGenerator.Populate(t.text, t.GetGenerationSettings(t.rectTransform.rect.size));
                    Assert.That(t.cachedTextGenerator.lineCount, Is.EqualTo(1), $"'{t.text}' one line at {at}");
                }
                var count = InRoot(safe, bars.SecondaryAmmoText.rectTransform);
                var cap = InRoot(safe, bars.SecondaryCaptionText.rectTransform);
                Assert.That(Mathf.Abs(count.center.y - cap.center.y), Is.LessThan(2f), $"count and AMMO share a line at {at}");
                Assert.That(bars.SecondaryCaptionText.preferredWidth, Is.LessThanOrEqualTo(bars.SecondaryCaptionText.rectTransform.rect.width + 0.5f), "caption fits its box");

                var ring = bars.SecondaryRect;
                foreach (var img in ring.GetComponentsInChildren<Image>(true))
                {
                    var ir = InRoot(safe, img.rectTransform);
                    var pr = InRoot(safe, ring);
                    Assert.That(ir.xMin >= pr.xMin - 0.5f && ir.xMax <= pr.xMax + 0.5f && ir.yMin >= pr.yMin - 0.5f && ir.yMax <= pr.yMax + 0.5f, Is.True,
                        $"icon layer {img.name} {ir} inside its parent {pr} at {at}");
                }
                Assert.That(ring.GetComponentsInParent<Mask>().Length + ring.GetComponentsInParent<RectMask2D>().Length, Is.EqualTo(0), "icon not masked");

                var readout = InRoot(safe, ring);
                foreach (var r in new[] { count, cap }) readout = Rect.MinMaxRect(Mathf.Min(readout.xMin, r.xMin), Mathf.Min(readout.yMin, r.yMin), Mathf.Max(readout.xMax, r.xMax), Mathf.Max(readout.yMax, r.yMax));
                Assert.That(readout.xMax <= cw + 0.5f && readout.yMax <= ch + 0.5f, Is.True, $"readout {readout} on screen at {at}");
                foreach (var other in new[] { "Weapons Button", "Parts" })
                {
                    var o = Find(hudGo, other);
                    Assert.That(o, Is.Not.Null, other);
                    Assert.That(readout.Overlaps(InRoot(safe, o)), Is.False, $"readout {readout} overlaps {other} at {at}");
                }
                Assert.That(readout.Overlaps(InRoot(safe, bars.HealthRect)), Is.False, $"readout overlaps health bar at {at}");
            }
            finally
            {
                if (hud != null) Invoke(hud, "OnDisable");
                Object.DestroyImmediate(camGo);
                if (rt != null) { rt.Release(); Object.DestroyImmediate(rt); }
                Object.DestroyImmediate(hudGo);
            }
        }
    }
}
