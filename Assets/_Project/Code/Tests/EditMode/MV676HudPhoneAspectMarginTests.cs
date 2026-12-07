using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-676 — HudController's CanvasScaler (ScaleWithScreenSize, reference 1920x1080,
    /// matchWidthOrHeight=0.5) blends width- and height-matching on a log scale. On an iPhone-standard
    /// landscape aspect (~852x393pt, far more elongated than the 1080p reference) that blend compresses
    /// the effective visible canvas to ~978 reference units tall — HudController has no phone-aspect-
    /// aware repositioning anywhere, so an element placed near the "safe" 1080 ceiling clips on a real
    /// device (the Sentinel toggle did, at a resolved top edge of 962 — MV-862 later renamed it from
    /// "Attack Mode" to "Focus", the margin fix and this guard are unaffected). This test replicates
    /// CanvasScaler's own log-blend formula to compute that effective height directly, rather than
    /// assuming the full 1080 is visible, and asserts every element this ticket repositioned clears it
    /// with a 20-unit margin. Sole guard on this fix; do not cull (MV-465).
    ///
    /// MV-1167 AC2: updated (not replaced — <see cref="MV1167FocusToggleSafeAreaTests"/> covers the
    /// same ground plus the FOCUS/Sentinel/Teleport/RIG controls it doesn't, at four real device
    /// screens, but keeping this one too avoided an unrelated pre-existing test-order fragility
    /// filed separately as MV-1172) to apply the real iPhone 16/15 landscape <see cref="SafeArea"/>
    /// inset (47pt sides, 21pt bottom, 0pt top — this device's own top inset is 0, so the ceiling this
    /// test checks is unchanged by the inset, but the left/right assertions below are new and exercise
    /// the same real <see cref="SafeArea.ComputeAnchors"/> path the HUD renders through) rather than
    /// the full, un-inset canvas this test used to assume.
    /// </summary>
    public sealed class MV676HudPhoneAspectMarginTests
    {
        private const float RefW = 1920f, RefH = 1080f;
        private const float PhoneW = 852f, PhoneH = 393f;
        private const float MinMargin = 20f;

        // iPhone 16/15 landscape SafeArea, in the same points this test already uses for PhoneW/PhoneH
        // (Apple's published inset for this device: 47pt sides, 21pt bottom, 0pt top).
        private static readonly Rect SafeAreaPt = new Rect(47f, 21f, PhoneW - 2f * 47f, PhoneH - 21f);

        [Test]
        public void RepositionedElementsClearThePhoneAspectEffectiveCeiling()
        {
            WeaponSystemState.Reset();
            RigState.Reset();
            RigFusionState.Reset();
            PickupWallet.Reset();

            // Force Field + Water Balloon acquired, u_mov unlocked so the Focus toggle shows.
            // RestoreSnapshot bypasses the draft/reach gating RigState.AcquireCap enforces — the same
            // shortcut MV645HudLeftColumnTests uses for its fixture.
            RigState.RestoreSnapshot(new Dictionary<string, int>
            {
                { "s_bal", 1 },
                { "e_ff", 1 },
                { "u_mov", 1 },
            }, System.Array.Empty<string>());
            WeaponSystemState.RebuildAcquiredFromRigState();

            var hudGo = new GameObject("HUD");
            var hud = hudGo.AddComponent<HudController>();
            InvokeLifecycle(hud, "Awake");
            InvokeLifecycle(hud, "OnEnable");
            // OnEnable just subscribed OnAbilitiesChanged — fire it again so Force Field/the Focus
            // toggle pick up the snapshot above.
            WeaponSystemState.RebuildAcquiredFromRigState();

            try
            {
                var forceField = FindRect(hudGo, "Force Field Button");
                var map = FindRect(hudGo, "Map Button");
                var safeRoot = FindRect(hudGo, "Safe Area");

                Assert.That(forceField, Is.Not.Null, "fixture: the force field button must exist");
                Assert.That(forceField.gameObject.activeInHierarchy, Is.True,
                    "fixture: Force Field must be visible once acquired");
                Assert.That(map, Is.Not.Null, "fixture: the map button must exist");
                Assert.That(safeRoot, Is.Not.Null, "fixture: the Safe Area root must exist");

                // MV-1167 AC2: apply the real per-device SafeArea (same production path HudController's
                // own "Safe Area" root resolves through) instead of leaving the HUD at its default,
                // un-inset anchors.
                SafeArea.ComputeAnchors(SafeAreaPt, PhoneW, PhoneH, out Vector2 anchorMin, out Vector2 anchorMax);
                safeRoot.anchorMin = anchorMin;
                safeRoot.anchorMax = anchorMax;
                safeRoot.offsetMin = Vector2.zero;
                safeRoot.offsetMax = Vector2.zero;

                // Replicates CanvasScaler.ScaleWithScreenSize's own log-blend (matchWidthOrHeight=0.5):
                // the effective canvas is the physical screen size divided back out by that factor.
                float logWidth = Mathf.Log(PhoneW / RefW, 2f);
                float logHeight = Mathf.Log(PhoneH / RefH, 2f);
                float scaleFactor = Mathf.Pow(2f, Mathf.Lerp(logWidth, logHeight, 0.5f));
                float effectiveWidth = PhoneW / scaleFactor;
                float effectiveHeight = PhoneH / scaleFactor;

                // The safe area's own left/right/top bounds in this same effective-unit space — the
                // ceiling this test has always checked, now explicitly the safe area's top (this
                // device's top inset is 0, so the number is unchanged, but it is now actually read off
                // the real inset rather than assumed).
                float safeLeft = anchorMin.x * effectiveWidth;
                float safeRight = anchorMax.x * effectiveWidth;
                float safeTop = anchorMax.y * effectiveHeight;

                Rect ffRect, mapRect;
                var hudCam = ConfigureCanvasForCapture(hudGo.GetComponentInChildren<Canvas>(),
                    hudGo.GetComponentInChildren<CanvasScaler>(), effectiveWidth, effectiveHeight, out RenderTexture hudRt);
                try
                {
                    ffRect = ScreenRect(forceField, hudCam);
                    mapRect = ScreenRect(map, hudCam);
                }
                finally
                {
                    Object.DestroyImmediate(hudCam.gameObject);
                    hudRt.Release();
                    Object.DestroyImmediate(hudRt);
                }

                var elements = new (string id, Rect rect)[]
                {
                    ("Force Field", ffRect),
                    // MV-1531: MAP is now in the top-left row at top 18 (spec) - covered by AssertTopBarsAndObjective.
                };

                // MV-1509 AC3: Max's two top bars must clear HOME, RIG, the booster icon and each other,
                // and the finale objective strip must sit in the bottom half, at 19.5:9 (this phone
                // aspect) and at 16:9.
                MaxWorlds.Pickups.BoosterState.Collect(MaxWorlds.Pickups.BoosterKind.Overshield); MaxWorlds.Pickups.BoosterState.Use(MaxWorlds.Pickups.BoosterKind.Overshield);
                hud.TickMaxStatus(0.016f, 1f);
                HudSignals.EmitObjective("TAKE THE CORE", Color.white);
                AssertTopBarsAndObjective(hudGo, hud, effectiveWidth, effectiveHeight, "19.5:9");
                AssertTopBarsAndObjective(hudGo, hud, RefW, RefH, "16:9");
                HudSignals.EmitObjective(null, Color.white);

                foreach (var (id, rect) in elements)
                {
                    Assert.That(rect.yMax, Is.LessThanOrEqualTo(safeTop - MinMargin),
                        $"'{id}' top edge {rect.yMax:F1} must clear the safe area's top ({safeTop:F1}) " +
                        $"with a {MinMargin}-unit margin");
                    Assert.That(rect.xMin, Is.GreaterThanOrEqualTo(safeLeft),
                        $"'{id}' left edge {rect.xMin:F1} must not sit left of the safe area's left ({safeLeft:F1})");
                    Assert.That(rect.xMax, Is.LessThanOrEqualTo(safeRight),
                        $"'{id}' right edge {rect.xMax:F1} must not sit right of the safe area's right ({safeRight:F1})");
                }
            }
            finally
            {
                MaxWorlds.Pickups.BoosterState.Clear();
                InvokeLifecycle(hud, "OnDisable");
                Object.DestroyImmediate(hudGo);
                WeaponSystemState.Reset();
                RigState.Reset();
                RigFusionState.Reset();
                PickupWallet.Reset();
            }
        }

        private static void AssertTopBarsAndObjective(GameObject hudGo, HudController hud, float w, float h, string aspect)
        {
            var cam = ConfigureCanvasForCapture(hudGo.GetComponentInChildren<Canvas>(),
                hudGo.GetComponentInChildren<CanvasScaler>(), w, h, out RenderTexture rt);
            try
            {
                var safe = FindRect(hudGo, "Safe Area");
                // 16:9 has no inset; the phone pass keeps the inset the caller applied.
                if (aspect == "16:9") { safe.anchorMin = Vector2.zero; safe.anchorMax = Vector2.one; }
                Canvas.ForceUpdateCanvases();
                hud.MaxStatusView.ApplyLayout(force: true);
                Canvas.ForceUpdateCanvases();

                // MV-1537: a bar's frame now grows with capacity, so the footprint is the full-width outline.
                Rect health = ScreenRect(hud.MaxStatusView.HealthOutline, cam);
                Rect weapon = ScreenRect(hud.MaxStatusView.WeaponOutline, cam);
                Rect booster = ScreenRect(hud.MaxStatusView.BoosterRect, cam);
                Rect home = ScreenRect(FindRect(hudGo, "Home Button"), cam);
                Rect rig = ScreenRect(FindRect(hudGo, "Weapons Tap Target"), cam);
                Rect strip = ScreenRect(FindRect(hudGo, "Objective Strip"), cam);

                var named = new (string id, Rect r)[] { ("HOME", home), ("RIG", rig), ("booster icon", booster) };
                foreach (var (id, r) in named)
                {
                    Assert.That(health.Overlaps(r), Is.False, $"{aspect}: health bar {health} overlaps {id} {r}");
                    Assert.That(weapon.Overlaps(r), Is.False, $"{aspect}: weapon bar {weapon} overlaps {id} {r}");
                }
                // MV-1524 (HUD v2 edge icons), resolved rects at this aspect.
                Rect help = ScreenRect(FindRect(hudGo, "Utility Icons"), cam);
                Rect map = ScreenRect(FindRect(hudGo, "Map Button"), cam);
                Rect hex = ScreenRect(FindRect(hudGo, "Weapons Button"), cam);
                Rect parts = ScreenRect(FindRect(hudGo, "Parts"), cam);
                Rect cells = ScreenRect(FindRect(hudGo, "Power Cells"), cam);
                float safeW = w * (safe.anchorMax.x - safe.anchorMin.x), safeH = h * (safe.anchorMax.y - safe.anchorMin.y);
                var safeRect = new Rect(safe.anchorMin.x * w, safe.anchorMin.y * h, safeW, safeH);
                // MV-1531: HOME / HELP / MAP are one top-left ROW, 110 px pitch, left of the health bar.
                var column = new (string id, Rect r)[] { ("HOME", home), ("HELP", help), ("MAP", map) };
                for (int i = 0; i < column.Length; i++)
                {
                    Assert.That(column[i].r.center.y, Is.EqualTo(column[0].r.center.y).Within(2f), $"{aspect}: {column[i].id} must share the row's centre y");
                    for (int k = i + 1; k < column.Length; k++)
                        Assert.That(column[i].r.Overlaps(column[k].r), Is.False, $"{aspect}: {column[i].id} {column[i].r} overlaps {column[k].id} {column[k].r}");
                }
                Assert.That(help.center.x - home.center.x, Is.EqualTo(110f).Within(2f), $"{aspect}: HOME->HELP pitch");
                Assert.That(map.center.x - help.center.x, Is.EqualTo(110f).Within(2f), $"{aspect}: HELP->MAP pitch");
                Assert.That(map.xMax, Is.LessThan(health.xMin), $"{aspect}: row right edge {map.xMax:F1} must be left of the health bar {health.xMin:F1}");
                foreach (var cn in new[] { "Home Button", "Utility Icons", "Map Button" })
                    foreach (var im in FindRect(hudGo, cn).GetComponentsInChildren<UnityEngine.UI.Image>(true))
                        if (im.name != "Hit") Assert.That(im.color.a, Is.LessThanOrEqualTo(0.8f), $"{aspect}: {cn}/{im.name} alpha at rest");
                var partsNum = ScreenRect(hud_PartsNumber(hudGo, "Parts"), cam);
                var cellsNum = ScreenRect(hud_PartsNumber(hudGo, "Power Cells"), cam);
                Assert.That(partsNum.xMax, Is.EqualTo(cellsNum.xMax).Within(1f), $"{aspect}: Parts/Cells numbers share a right edge");
                // MV-1527 (HUD v3 readable edge icons): resolved sizes and edges at this aspect.
                foreach (var (cid, cr, cname) in new[] { ("HOME", home, "Home Button"), ("HELP", help, "Utility Icons"), ("MAP", map, "Map Button") })
                {
                    Assert.That(cr.xMin - safeRect.xMin, Is.LessThanOrEqualTo(16f + 220f), $"{aspect}: {cid} left edge {cr.xMin:F1} must be <= safe-area left + 236 ({safeRect.xMin:F1})");
                    Assert.That(cr.width, Is.GreaterThanOrEqualTo(96f - 0.5f), $"{aspect}: {cid} hit width");
                    var backing = ScreenRect(FindRectUnder(FindRect(hudGo, cname), "Glyph Backing"), cam);
                    Assert.That(backing.width, Is.GreaterThanOrEqualTo(84f - 0.5f), $"{aspect}: {cid} glyph width");
                    Assert.That(backing.height, Is.GreaterThanOrEqualTo(84f - 0.5f), $"{aspect}: {cid} glyph height");
                    foreach (var t in FindRect(hudGo, cname).GetComponentsInChildren<UnityEngine.UI.Text>(true))
                        if (t.text == cid) Assert.That(t.fontSize, Is.GreaterThanOrEqualTo(18), $"{aspect}: {cid} caption font");
                }
                Assert.That(hex.width, Is.EqualTo(150f).Within(0.5f), $"{aspect}: RIG hexagon width");
                Assert.That(hex.height, Is.EqualTo(150f).Within(0.5f), $"{aspect}: RIG hexagon height");
                Assert.That(safeRect.xMax - hex.xMax, Is.LessThanOrEqualTo(20f), $"{aspect}: RIG right edge {hex.xMax:F1} must be >= safe-area right - 20 ({safeRect.xMax:F1})");
                foreach (var cn in new[] { "Parts", "Power Cells" })
                    foreach (var t in FindRect(hudGo, cn).GetComponentsInChildren<UnityEngine.UI.Text>(true))
                        Assert.That(t.fontSize, Is.EqualTo(40), $"{aspect}: {cn} number font");
                // MV-1535: the RIG flashes (fill varies, halo fades) when there is something to do; steady otherwise; no badges.
                var hexTf = FindRect(hudGo, "Weapons BG");
                AbilityCreditBank.Reset(); PendingMorphingModule.Reset(); PickupWallet.Reset();
                Assert.That(RigFillSpread(hud), Is.EqualTo(0f).Within(1e-4f), $"{aspect}: idle RIG fill must be constant");
                Assert.That(hud.RigHaloAlphaForTest, Is.EqualTo(0f), $"{aspect}: idle RIG halo alpha");
                var todoSetters = new (string n, System.Action on, System.Action off)[]
                {
                    ("affordable", () => PickupWallet.SetPowerCells(PickupWallet.Capacity), () => PickupWallet.Reset()),
                    ("banked credit", () => AbilityCreditBank.Bank(), () => AbilityCreditBank.Reset()),
                    ("module waiting", () => PendingMorphingModule.Set(new[] { "s_bal", "e_ff", "m_spd" }), () => PendingMorphingModule.Reset()),
                };
                foreach (var (tn, on, off) in todoSetters)
                {
                    on();
                    Assert.That(RigFillSpread(hud), Is.GreaterThan(0.1f), $"{aspect}: RIG fill must vary across 1 s when {tn}");
                    Assert.That(hexTf.localScale, Is.EqualTo(Vector3.one), $"{aspect}: RIG must not scale when {tn}");
                    off();
                }
                foreach (var rt2 in hudGo.GetComponentsInChildren<RectTransform>(false))
                    Assert.That(rt2.name.EndsWith("Badge") && rt2.parent != null && rt2.parent.name == "Weapons Button", Is.False, $"{aspect}: RIG badge '{rt2.name}' active");
                var rigGroup = new (string id, Rect r)[] { ("RIG tap target", rig), ("RIG hex", hex), ("Parts", parts), ("Power Cells", cells) };
                foreach (var (rid, rr) in rigGroup)
                {
                    Assert.That(rr.xMin, Is.GreaterThanOrEqualTo(safeRect.xMin - 0.5f), $"{aspect}: {rid} {rr} left of safe area {safeRect}");
                    Assert.That(rr.xMax, Is.LessThanOrEqualTo(safeRect.xMax + 0.5f), $"{aspect}: {rid} {rr} right of safe area {safeRect}");
                    Assert.That(rr.yMax, Is.LessThanOrEqualTo(safeRect.yMax + 0.5f), $"{aspect}: {rid} {rr} above safe area {safeRect}");
                    Assert.That(rr.yMin, Is.GreaterThanOrEqualTo(safeRect.yMin - 0.5f), $"{aspect}: {rid} {rr} below safe area {safeRect}");
                    foreach (var other in new[] { health, weapon, booster, home, help, map })
                        Assert.That(rr.Overlaps(other), Is.False, $"{aspect}: {rid} {rr} overlaps {other}");
                }
                Assert.That(parts.Overlaps(cells), Is.False, $"{aspect}: Parts and Power Cells readouts overlap");
                Assert.That(health.Overlaps(weapon), Is.False, $"{aspect}: the two bars overlap");
                Assert.That(weapon.xMin - health.xMax, Is.GreaterThanOrEqualTo(40f), $"{aspect}: gap between bars");
                Assert.That(Mathf.Abs(health.width - weapon.width), Is.LessThan(0.5f), $"{aspect}: bars shrink equally");
                Assert.That(strip.yMax, Is.LessThanOrEqualTo(h * 0.5f),
                    $"{aspect}: objective strip {strip} must be in the bottom half of the {h:F0}-unit-tall screen");
            }
            finally
            {
                Object.DestroyImmediate(cam.gameObject);
                rt.Release();
                Object.DestroyImmediate(rt);
            }
        }

        private static Camera ConfigureCanvasForCapture(Canvas canvas, CanvasScaler scaler, float width, float height, out RenderTexture rt)
        {
            scaler.enabled = false;
            canvas.scaleFactor = 1f;

            var camGo = new GameObject("MV676 Capture Cam", typeof(Camera));
            var cam = camGo.GetComponent<Camera>();
            int w = Mathf.RoundToInt(width);
            int h = Mathf.RoundToInt(height);
            rt = new RenderTexture(w, h, 16);
            cam.targetTexture = rt;
            cam.aspect = width / height;

            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 1f;
            Canvas.ForceUpdateCanvases();
            return cam;
        }

        private static Rect ScreenRect(RectTransform rt, Camera cam)
        {
            var c = new Vector3[4];
            rt.GetWorldCorners(c);
            Vector2 min = RectTransformUtility.WorldToScreenPoint(cam, c[0]);
            Vector2 max = RectTransformUtility.WorldToScreenPoint(cam, c[2]);
            return new Rect(min.x, min.y, max.x - min.x, max.y - min.y);
        }

        private static float RigFillSpread(HudController hud)
        {
            float min = float.MaxValue, max = float.MinValue;
            for (int i = 0; i <= 20; i++)
            {
                hud.TickRigForTest(i * 0.05f);
                float g = hud.RigFillColorForTest.g;
                min = Mathf.Min(min, g); max = Mathf.Max(max, g);
            }
            return max - min;
        }

        private static RectTransform hud_PartsNumber(GameObject go, string counter)
        {
            foreach (var t in FindRect(go, counter).GetComponentsInChildren<UnityEngine.UI.Text>(true)) return t.rectTransform;
            return null;
        }

        private static RectTransform FindRectUnder(RectTransform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<RectTransform>(true))
                if (t.name == name) return t;
            return null;
        }

        private static RectTransform FindRect(GameObject go, string name)
        {
            foreach (var t in go.GetComponentsInChildren<RectTransform>(true))
                if (t.name == name) return t;
            return null;
        }

        private static void InvokeLifecycle(Object component, string methodName)
        {
            component.GetType().GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(component, null);
        }
    }
}
