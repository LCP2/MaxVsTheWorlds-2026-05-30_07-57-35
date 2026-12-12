using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1599 (the one new test): iPhone-sized ability arc and booster tray, in the fullest state (World 3: Force Field,
    /// Sentinel, Teleport and Capture all shown, all four boosters held) at 1920x1080 and 2556x1179. Asserts RESOLVED
    /// values: every arc button and booster slot is at least 128 ref px (44 pt on the iPhone SE), every text in them
    /// resolves to at least 32 ref px (11 pt), the sizes match the ticket, no two controls (captions and names included,
    /// both sticks as discs) come within 24 px, and everything stays on screen.
    /// </summary>
    public sealed class MV1599PhoneControlSizeTests
    {
        private static readonly (string name, float w, float h)[] Aspects =
        {
            ("1920x1080", 1920f, 1080f),
            ("2556x1179", 2556f, 1179f),
        };

        [SetUp]
        public void SetUp()
        {
            WeaponSystemState.Reset();
            RigState.Reset();
            PickupWallet.Reset();
            RigBoard.ResetForTests();
            BoosterState.Clear();
            foreach (string id in RigBoard.AllCategoryIds) RigState.UnlockCategory(id);
        }

        [TearDown]
        public void TearDown()
        {
            BoosterState.Clear();
            WeaponSystemState.Reset();
            RigState.Reset();
            PickupWallet.Reset();
            RigBoard.ResetForTests();
        }

        private sealed class Control
        {
            public string Id;
            public List<Rect> Rects = new List<Rect>();
            public bool IsDisc;       // sticks: a circle (centre + radius) rather than rects
            public Vector2 Centre; public float Radius;
        }

        [Test]
        public void FullestStateAtPhoneSizesNeverOverlapsAndMeetsAppleFloors_MV1599()
        {
            Assert.That(WeaponSystemState.Acquire(AbilityKind.ForceField), Is.True, "fixture: FF");
            Assert.That(WeaponSystemState.Acquire(AbilityKind.Teleport), Is.True, "fixture: TP");
            Assert.That(WeaponSystemState.Acquire(AbilityKind.Sentinels), Is.True, "fixture: S");
            RigBoard.UseWorld(WorldCatalog.IndexOf(WorldIds.Reef));   // World 3 - the board carrying p_trp
            Assert.That(RigState.AcquireCap("p_trp"), Is.True, "fixture: Capture owned");
            foreach (var k in BoosterTray.Order) BoosterState.Collect(k);

            var hudGo = new GameObject("HUD");
            HudController hud = null;
            try
            {
                hud = hudGo.AddComponent<HudController>();
                Invoke(hud, "Awake");
                Invoke(hud, "OnEnable");
                Invoke(hud, "LayoutAbilityArc");
                var tray = hud.BoosterTrayView;
                Assert.That(tray, Is.Not.Null);
                tray.Tick(0f);

                var arcRoots = new[]
                {
                    (id: "Force Field Button", size: 136f), (id: "Sentinel Button", size: 136f),
                    (id: "Teleport Button", size: 150f), (id: "Trap Button", size: 136f),
                };

                foreach (var (aspect, w, h) in Aspects)
                {
                    float scale = Mathf.Pow(2f, Mathf.Lerp(Mathf.Log(w / 1920f, 2f), Mathf.Log(h / 1080f, 2f), 0.5f));
                    float cw = w / scale, ch = h / scale;
                    var cam = ConfigureCanvas(hudGo, cw, ch, out RenderTexture rt);
                    try
                    {
                        tray.Tick(0f);
                        Canvas.ForceUpdateCanvases();
                        var safe = FindRect(hudGo, "Safe Area");
                        var controls = new List<Control>();

                        foreach (var (id, size) in arcRoots)
                        {
                            var root = FindRect(hudGo, id);
                            Assert.That(root, Is.Not.Null, $"{id} exists");
                            Assert.That(root.gameObject.activeInHierarchy, Is.True, $"{id} shown in the fullest state ({aspect})");
                            Assert.That(root.rect.width, Is.EqualTo(size).Within(0.01f), $"{id} width ({aspect})");
                            Assert.That(root.rect.height, Is.EqualTo(size).Within(0.01f), $"{id} height ({aspect})");
                            var disc = FindRect(root.gameObject, "Disc");
                            Assert.That(Mathf.Min(disc.rect.width, disc.rect.height), Is.GreaterThanOrEqualTo(128f), $"{id} hit area ({aspect})");
                            var c = new Control { Id = id };
                            c.Rects.Add(RootRect(safe, root));
                            foreach (var t in root.GetComponentsInChildren<Text>(false))
                            {
                                if (string.IsNullOrEmpty(t.text)) continue;   // an empty label draws nothing
                                Assert.That(ResolvedSize(t), Is.GreaterThanOrEqualTo(32f), $"{id} text '{t.text}' size ({aspect})");
                                if (t.text.Length > 2)   // the caption counts as part of the control
                                {
                                    Assert.That(t.preferredWidth, Is.LessThanOrEqualTo(t.rectTransform.rect.width + 0.5f), $"{id} caption '{t.text}' fits its box ({aspect})");
                                    c.Rects.Add(RootRect(safe, t.rectTransform));
                                }
                            }
                            controls.Add(c);
                        }

                        foreach (string stick in new[] { "Move Joystick", "Aim Joystick" })
                        {
                            var r = RootRect(safe, FindRect(hudGo, stick));
                            controls.Add(new Control { Id = stick, IsDisc = true, Centre = r.center, Radius = r.width * 0.5f });
                        }

                        Assert.That(tray.VisibleSlotCount, Is.EqualTo(4), $"all four boosters visible ({aspect})");
                        float? pitch0 = null;
                        foreach (var k in BoosterTray.Order)
                        {
                            var slot = tray.SlotRect(k);
                            Assert.That(slot.rect.width, Is.EqualTo(128f).Within(0.01f), $"{k} slot width ({aspect})");
                            Assert.That(slot.rect.height, Is.EqualTo(128f).Within(0.01f), $"{k} slot height ({aspect})");
                            Assert.That(tray.SlotNameText(k).fontSize, Is.GreaterThanOrEqualTo(32f), $"{k} name size ({aspect})");
                            Assert.That(tray.CountText(k).fontSize, Is.GreaterThanOrEqualTo(32f), $"{k} count badge size ({aspect})");
                            Assert.That(ResolvedSize(tray.SlotGlyphText(k)), Is.GreaterThanOrEqualTo(32f), $"{k} glyph size ({aspect})");
                            var cb = new Control { Id = "booster " + k };
                            cb.Rects.Add(RootRect(safe, slot));
                            cb.Rects.Add(RootRect(safe, tray.SlotNameText(k).rectTransform));
                            controls.Add(cb);
                            float x = cb.Rects[0].center.x;
                            if (pitch0 == null) pitch0 = x; else if (k == BoosterTray.Order[1]) Assert.That(x - pitch0.Value, Is.EqualTo(252f).Within(0.5f), $"pitch ({aspect})");
                        }

                        foreach (var c in controls)
                            foreach (var r in c.Rects)
                                Assert.That(r.xMin >= -0.5f && r.yMin >= -0.5f && r.xMax <= cw + 0.5f && r.yMax <= ch + 0.5f, Is.True,
                                    $"{c.Id} {r} stays on screen ({aspect}, canvas {cw:F0}x{ch:F0})");

                        for (int i = 0; i < controls.Count; i++)
                            for (int j = i + 1; j < controls.Count; j++)
                            {
                                float d = Gap(controls[i], controls[j]);
                                Assert.That(d, Is.GreaterThanOrEqualTo(24f - 0.5f), $"{controls[i].Id} / {controls[j].Id} gap {d:F1} px ({aspect})");
                            }
                    }
                    finally
                    {
                        Object.DestroyImmediate(cam.gameObject);
                        rt.Release();
                        Object.DestroyImmediate(rt);
                    }
                }
            }
            finally
            {
                if (hud != null) Invoke(hud, "OnDisable");
                Object.DestroyImmediate(hudGo);
            }
        }

        private static float Gap(Control a, Control b)
        {
            float best = float.MaxValue;
            if (a.IsDisc && b.IsDisc) return Vector2.Distance(a.Centre, b.Centre) - a.Radius - b.Radius;
            if (a.IsDisc || b.IsDisc)
            {
                var disc = a.IsDisc ? a : b; var other = a.IsDisc ? b : a;
                foreach (var r in other.Rects)
                {
                    float dx = Mathf.Max(r.xMin - disc.Centre.x, 0f, disc.Centre.x - r.xMax);
                    float dy = Mathf.Max(r.yMin - disc.Centre.y, 0f, disc.Centre.y - r.yMax);
                    best = Mathf.Min(best, Mathf.Sqrt(dx * dx + dy * dy) - disc.Radius);
                }
                return best;
            }
            foreach (var r in a.Rects)
                foreach (var s in b.Rects)
                {
                    float dx = Mathf.Max(r.xMin - s.xMax, s.xMin - r.xMax, 0f);
                    float dy = Mathf.Max(r.yMin - s.yMax, s.yMin - r.yMax, 0f);
                    best = Mathf.Min(best, Mathf.Sqrt(dx * dx + dy * dy));
                }
            return best;
        }

        /// <summary>The size the engine actually draws: best-fit text resolves through the generator, otherwise fontSize.</summary>
        private static float ResolvedSize(Text t)
        {
            if (!t.resizeTextForBestFit) return t.fontSize;
            var gen = t.cachedTextGenerator;
            gen.Populate(t.text, t.GetGenerationSettings(t.rectTransform.rect.size));
            return gen.fontSizeUsedForBestFit;
        }

        private static Camera ConfigureCanvas(GameObject hudGo, float width, float height, out RenderTexture rt)
        {
            var canvas = hudGo.GetComponentInChildren<Canvas>();
            var scaler = hudGo.GetComponentInChildren<CanvasScaler>();
            scaler.enabled = false;
            canvas.scaleFactor = 1f;
            var camGo = new GameObject("MV1599 Cam", typeof(Camera));
            var cam = camGo.GetComponent<Camera>();
            rt = new RenderTexture(Mathf.RoundToInt(width), Mathf.RoundToInt(height), 16);
            cam.targetTexture = rt;
            cam.aspect = width / height;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 1f;
            Canvas.ForceUpdateCanvases();
            return cam;
        }

        private static Rect RootRect(RectTransform root, RectTransform r)
        {
            var c = new Vector3[4];
            r.GetWorldCorners(c);
            Vector3 lo = root.InverseTransformPoint(c[0]), hi = root.InverseTransformPoint(c[2]);
            return Rect.MinMaxRect(lo.x - root.rect.xMin, lo.y - root.rect.yMin, hi.x - root.rect.xMin, hi.y - root.rect.yMin);
        }

        private static RectTransform FindRect(GameObject go, string name)
        {
            foreach (var t in go.GetComponentsInChildren<RectTransform>(true))
                if (t.name == name) return t;
            return null;
        }

        private static void Invoke(Object component, string methodName) =>
            component.GetType().GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(component, null);
    }
}
