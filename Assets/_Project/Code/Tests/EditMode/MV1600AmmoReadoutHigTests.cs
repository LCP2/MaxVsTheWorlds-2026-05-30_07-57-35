using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1600 (the one new test): every text in the AMMO readout resolves to at least 32 ref px (Apple's 11 pt
    /// on the iPhone SE) and the readout stays on screen and clear of the RIG hex and PARTS readout at 1334x750.</summary>
    public sealed class MV1600AmmoReadoutHigTests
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
        public void AmmoReadoutMeetsAppleTextFloorAndStaysClearAtPhoneSize_MV1600()
        {
            WeaponSystemState.Reset(); PickupWallet.Reset();
            PickupWallet.SetRocketCapacity(20);
            PickupWallet.SetPowerCellSecondary(12);
            var hudGo = new GameObject("HUD");
            var camGo = new GameObject("MV1600 Cam", typeof(Camera));
            RenderTexture rt = null;
            HudController hud = null;
            try
            {
                hud = hudGo.AddComponent<HudController>();
                Invoke(hud, "Awake"); Invoke(hud, "OnEnable");

                const float w = 1334f, h = 750f;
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
                st.Owned = true; st.Ammo = 12;
                bars.SetSecondary(st);
                bars.Tick(0.016f, 0f, null, 1f, Color.cyan);
                Canvas.ForceUpdateCanvases();

                var safe = Find(hudGo, "Safe Area");
                Assert.That(bars.SecondaryVisible, Is.True, "readout shown");
                var rects = new[] { bars.SecondaryRect, bars.SecondaryAmmoText.rectTransform, bars.SecondaryCaptionText.rectTransform };
                var readout = InRoot(safe, rects[0]);
                foreach (var t in bars.SecondaryRect.GetComponentsInChildren<Text>(false))
                {
                    if (string.IsNullOrEmpty(t.text)) continue;
                    Assert.That(t.fontSize, Is.GreaterThanOrEqualTo(32), $"text '{t.text}' size");
                    Assert.That(t.preferredWidth, Is.LessThanOrEqualTo(t.rectTransform.rect.width + 0.5f), $"text '{t.text}' fits its box");
                    var r = InRoot(safe, t.rectTransform);
                    readout = Rect.MinMaxRect(Mathf.Min(readout.xMin, r.xMin), Mathf.Min(readout.yMin, r.yMin), Mathf.Max(readout.xMax, r.xMax), Mathf.Max(readout.yMax, r.yMax));
                }
                Assert.That(readout.xMin >= -0.5f && readout.yMin >= -0.5f && readout.xMax <= cw + 0.5f && readout.yMax <= ch + 0.5f, Is.True,
                    $"readout {readout} stays on screen ({cw:F0}x{ch:F0})");
                foreach (var other in new[] { "Weapons Button", "Parts" })
                {
                    var o = Find(hudGo, other);
                    Assert.That(o, Is.Not.Null, other);
                    Assert.That(readout.Overlaps(InRoot(safe, o)), Is.False, $"readout {readout} overlaps {other} {InRoot(safe, o)}");
                }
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
