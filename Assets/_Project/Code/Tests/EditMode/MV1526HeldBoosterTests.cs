using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Pickups;
using MaxWorlds.UI;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1526: boosters are HELD (max 3 per kind) and used on demand.</summary>
    public sealed class MV1526HeldBoosterTests
    {
        [TearDown]
        public void TearDown() => BoosterState.Clear();

        [Test]
        public void BoostersAreHeldAndUsedOnDemand()
        {
            BoosterState.Clear();
            int activated = 0;
            void OnActivated(BoosterKind k) => activated++;
            BoosterState.Activated += OnActivated;
            try
            {
                BoosterState.Collect(BoosterKind.Overshield);
                BoosterState.Collect(BoosterKind.Overshield);
                BoosterState.Collect(BoosterKind.EmpPulse);
                Assert.That(BoosterState.Held(BoosterKind.Overshield), Is.EqualTo(2));
                Assert.That(BoosterState.Held(BoosterKind.EmpPulse), Is.EqualTo(1));
                Assert.That(BoosterState.Active.HasValue, Is.False);
                Assert.That(activated, Is.EqualTo(0), "Activated must not fire on Collect");

                Assert.That(BoosterState.Use(BoosterKind.EmpPulse), Is.True);
                Assert.That(BoosterState.Active, Is.EqualTo(BoosterKind.EmpPulse));
                Assert.That(BoosterState.Held(BoosterKind.EmpPulse), Is.EqualTo(0));

                Assert.That(BoosterState.Use(BoosterKind.Overshield), Is.False);
                Assert.That(BoosterState.Held(BoosterKind.Overshield), Is.EqualTo(2));

                BoosterState.Tick(31f);
                Assert.That(BoosterState.Use(BoosterKind.Overshield), Is.True);
                Assert.That(activated, Is.EqualTo(2), "Activated fires exactly once per successful Use");

                BoosterState.Tick(31f);
                BoosterState.Collect(BoosterKind.Overdrive);
                BoosterState.Collect(BoosterKind.Overdrive);
                BoosterState.Collect(BoosterKind.Overdrive);
                Assert.That(BoosterState.Collect(BoosterKind.Overdrive), Is.False, "at the cap of 3 the pickup is refused");

                BoosterState.Clear();
                foreach (BoosterKind k in System.Enum.GetValues(typeof(BoosterKind)))
                    Assert.That(BoosterState.Held(k), Is.EqualTo(0));
            }
            finally { BoosterState.Activated -= OnActivated; }
        }

        /// <summary>MV-1528 (HUD v3.1): tray shows only held kinds, 150 px apart, named; dial and TAP TO USE gone;
        /// tray, capsule and arena label never overlap. Positions are all bottom-centre anchored in fixed
        /// reference px, so the root-local rects below do not vary with aspect (16:9 and 19.5:9 alike).</summary>
        [Test]
        public void TrayShowsOnlyHeldBoostersSpreadAndNamed_AndDialIsGone()
        {
            BoosterState.Clear();
            var hudGo = new GameObject("HUD");
            try
            {
                var hud = hudGo.AddComponent<HudController>();
                Invoke(hud, "Awake");
                Invoke(hud, "OnEnable");
                var tray = hud.BoosterTrayView;

                tray.Tick(0f);
                Assert.That(tray.TrayVisible, Is.False, "nothing held: the tray is hidden entirely");

                for (int i = 0; i < 3; i++) BoosterState.Collect(BoosterKind.Overshield);
                for (int i = 0; i < 2; i++) BoosterState.Collect(BoosterKind.Bottomless);
                tray.Tick(0f);
                Assert.That(tray.TrayVisible, Is.True);
                Assert.That(tray.VisibleSlotCount, Is.EqualTo(2), "only kinds with Held >= 1 have a slot");
                Assert.That(tray.SlotNameText(BoosterKind.Overshield).text, Is.EqualTo("OVERSHIELD"));
                Assert.That(tray.SlotNameText(BoosterKind.Bottomless).text, Is.EqualTo("BOTTOMLESS"));
                Assert.That(tray.SlotVisible(BoosterKind.EmpPulse), Is.False);
                Assert.That(tray.SlotVisible(BoosterKind.Overdrive), Is.False);

                var texts = hudGo.GetComponentsInChildren<Text>(true);
                Assert.That(texts.Any(t => t.text == "TAP TO USE"), Is.False, "TAP TO USE caption is removed");
                var all = hudGo.GetComponentsInChildren<Transform>(true);
                Assert.That(all.Any(t => t.name == "Invasion Dial"), Is.False, "the Invasion Dial is no longer built");

                Rect trayR = RootRect(hudGo, tray.TrayRect);
                Rect s0 = RootRect(hudGo, tray.SlotRect(BoosterKind.Overshield));
                Rect s1 = RootRect(hudGo, tray.SlotRect(BoosterKind.Bottomless));
                Assert.That(Mathf.Abs(s1.center.x - s0.center.x), Is.EqualTo(150f).Within(2f), "slot pitch");

                var capsule = all.OfType<RectTransform>().First(r => r.name == "Booster Capsule");
                var arena = (Text)typeof(HudController).GetField("_arenaLabel", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(hud);
                Rect capR = RootRect(hudGo, capsule);
                Rect arenaR = RootRect(hudGo, arena.rectTransform);
                Assert.That(trayR.Overlaps(capR), Is.False, "tray vs capsule");
                Assert.That(trayR.Overlaps(arenaR), Is.False, "tray vs arena label");
                Assert.That(capR.Overlaps(arenaR), Is.False, "capsule vs arena label");
                Assert.That(capR.yMin - s0.yMax, Is.EqualTo(14f).Within(1f), "capsule bottom is 14 px above the hexagons' top");
            }
            finally
            {
                Invoke(hudGo.GetComponent<HudController>(), "OnDisable");
                Object.DestroyImmediate(hudGo);
                BoosterState.Clear();
            }
        }

        private static void Invoke(Object c, string m) =>
            c.GetType().GetMethod(m, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(c, null);

        /// <summary>Rect of <paramref name="r"/> in the HUD's safe-area root space (world corners -> root-local).</summary>
        private static Rect RootRect(GameObject hud, RectTransform r)
        {
            var root = hud.GetComponentsInChildren<RectTransform>(true).First(x => x.name == "Safe Area");
            var c = new Vector3[4];
            r.GetWorldCorners(c);
            Vector3 lo = root.InverseTransformPoint(c[0]), hi = root.InverseTransformPoint(c[2]);
            return Rect.MinMaxRect(lo.x, lo.y, hi.x, hi.y);
        }
    }
}
