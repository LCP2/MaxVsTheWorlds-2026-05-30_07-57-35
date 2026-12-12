using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Arena;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1606 (the one new test): Reef area 1 builds exactly one ZERO POINT plinth inside a1's footprint while e_zp is
    /// unowned; collecting it sets RigState.Level("e_zp") to 1; the HUD ZERO POINT button is then active and its rect
    /// (caption included) keeps >= 24 ref px from every other arc control and both sticks at 1920x1080 and 1334x750 with
    /// Capture owned. Tier 2: resolved map entities and resolved canvas rects.
    /// </summary>
    public sealed class MV1606ZeroPointPlinthHudTests
    {
        private static readonly (string name, float w, float h)[] Aspects = { ("1920x1080", 1920f, 1080f), ("1334x750", 1334f, 750f) };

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

        [Test]
        public void ReefArea1PlinthGrantsZeroPointAndItsHudButtonClearsEveryArcControl_MV1606()
        {
            RigBoard.UseWorld(WorldCatalog.IndexOf(WorldIds.Reef));
            Assert.That(WeaponSystemState.Acquire(AbilityKind.ForceField), Is.True, "fixture: FF");
            Assert.That(WeaponSystemState.Acquire(AbilityKind.Teleport), Is.True, "fixture: TP");
            Assert.That(WeaponSystemState.Acquire(AbilityKind.Sentinels), Is.True, "fixture: S");
            Assert.That(RigState.AcquireCap("p_trp"), Is.True, "fixture: Capture owned");
            foreach (var k in BoosterTray.Order) BoosterState.Collect(k);
            Assert.That(RigState.Level("e_zp"), Is.EqualTo(0), "fixture: e_zp unowned");

            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.Reef);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string loadReason), loadReason);
            var host = new GameObject("MV1606 Host");
            var hudGo = new GameObject("HUD");
            HudController hud = null;
            try
            {
                MapBuild built = MapRuntime.Build(map, host.transform);
                Assert.That(built.ZeroPointPlinths.Count, Is.EqualTo(1), "exactly one ZERO POINT plinth in the Reef");
                ZeroPointPlinth plinth = built.ZeroPointPlinths[0];
                MapZone a1 = map.Zone("area1");
                Vector3 p = plinth.transform.position;
                Assert.That(a1.Footprint.Contains(new Vector2(p.x, p.z)), Is.True, $"plinth {p} inside area 1's footprint");

                Assert.That(plinth.TryCollect(p + new Vector3(5f, 0f, 0f)), Is.False, "walking past at 5 m collects nothing");
                Assert.That(plinth.TryCollect(p + new Vector3(0.5f, 0f, 0f)), Is.True, "walking into it collects");
                Assert.That(RigState.Level("e_zp"), Is.EqualTo(1), "collecting sets e_zp to level 1");

                hud = hudGo.AddComponent<HudController>();
                Invoke(hud, "Awake");
                Invoke(hud, "OnEnable");
                Invoke(hud, "LayoutAbilityArc");
                var tray = hud.BoosterTrayView;
                tray.Tick(0f);

                var zp = FindRect(hudGo, "ZeroPoint Button");
                Assert.That(zp, Is.Not.Null, "ZERO POINT button exists");
                Assert.That(zp.gameObject.activeInHierarchy, Is.True, "ZERO POINT button active once e_zp is owned");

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
                        List<Rect> mine = RectsOf(safe, zp);
                        foreach (Rect r in mine)
                            Assert.That(r.xMin >= -0.5f && r.yMin >= -0.5f && r.xMax <= cw + 0.5f && r.yMax <= ch + 0.5f, Is.True, $"ZERO POINT {r} stays on screen ({aspect})");

                        foreach (string other in new[] { "Force Field Button", "Sentinel Button", "Teleport Button", "Trap Button" })
                        {
                            var root = FindRect(hudGo, other);
                            Assert.That(root.gameObject.activeInHierarchy, Is.True, $"{other} shown ({aspect})");
                            Assert.That(Gap(mine, RectsOf(safe, root)), Is.GreaterThanOrEqualTo(24f - 0.5f), $"ZERO POINT / {other} gap ({aspect})");
                        }
                        foreach (string stick in new[] { "Move Joystick", "Aim Joystick" })
                        {
                            Rect s = RootRect(safe, FindRect(hudGo, stick));
                            Vector2 c = s.center; float radius = s.width * 0.5f;
                            foreach (Rect r in mine)
                            {
                                float dx = Mathf.Max(r.xMin - c.x, 0f, c.x - r.xMax), dy = Mathf.Max(r.yMin - c.y, 0f, c.y - r.yMax);
                                Assert.That(Mathf.Sqrt(dx * dx + dy * dy) - radius, Is.GreaterThanOrEqualTo(24f - 0.5f), $"ZERO POINT / {stick} gap ({aspect})");
                            }
                        }
                        foreach (var k in BoosterTray.Order)
                        {
                            var boost = new List<Rect> { RootRect(safe, tray.SlotRect(k)), RootRect(safe, tray.SlotNameText(k).rectTransform) };
                            Assert.That(Gap(mine, boost), Is.GreaterThanOrEqualTo(24f - 0.5f), $"ZERO POINT / booster {k} gap ({aspect})");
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
                Object.DestroyImmediate(host);
            }
        }

        private static List<Rect> RectsOf(RectTransform safe, RectTransform root)
        {
            var list = new List<Rect> { RootRect(safe, root) };
            foreach (var t in root.GetComponentsInChildren<Text>(false))
                if (!string.IsNullOrEmpty(t.text) && t.text.Length > 2) list.Add(RootRect(safe, t.rectTransform));
            return list;
        }

        private static float Gap(List<Rect> a, List<Rect> b)
        {
            float best = float.MaxValue;
            foreach (var r in a)
                foreach (var s in b)
                {
                    float dx = Mathf.Max(r.xMin - s.xMax, s.xMin - r.xMax, 0f);
                    float dy = Mathf.Max(r.yMin - s.yMax, s.yMin - r.yMax, 0f);
                    best = Mathf.Min(best, Mathf.Sqrt(dx * dx + dy * dy));
                }
            return best;
        }

        private static Camera ConfigureCanvas(GameObject hudGo, float width, float height, out RenderTexture rt)
        {
            var canvas = hudGo.GetComponentInChildren<Canvas>();
            var scaler = hudGo.GetComponentInChildren<CanvasScaler>();
            scaler.enabled = false;
            canvas.scaleFactor = 1f;
            var camGo = new GameObject("MV1606 Cam", typeof(Camera));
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
