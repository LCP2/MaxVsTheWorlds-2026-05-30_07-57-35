using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1525 (the one new test): HUD v2 ability arc. Force Field, Teleport and Sentinel become 80 ref px
    /// round buttons on a 230 ref px circle around the fire-stick centre (slots 0, 1, 2); a locked ability
    /// (Capture, p_trp not owned) has no button; pressing TP expands its aim stick and releasing collapses it.
    /// Fails on 62fa483: the buttons are 143 px and scattered, Teleport is a 338 px joystick that is always
    /// visible, and <c>HudController.TeleportJoystickExpandedForTest</c>/<c>FireStickCentreForTest</c> do not exist.
    /// </summary>
    public sealed class MV1525AbilityArcTests
    {
        [SetUp]
        public void SetUp()
        {
            WeaponSystemState.Reset();
            RigState.Reset();
            PickupWallet.Reset();
            RigBoard.ResetForTests();
            foreach (string id in RigBoard.AllCategoryIds) RigState.UnlockCategory(id);
        }

        [TearDown]
        public void TearDown()
        {
            WeaponSystemState.Reset();
            RigState.Reset();
            PickupWallet.Reset();
            RigBoard.ResetForTests();
        }

        [Test]
        public void AbilityButtonsSitOnTheArcAndTeleportExpandsOnPress_MV1525()
        {
            Assert.That(WeaponSystemState.Acquire(AbilityKind.ForceField), Is.True, "fixture: FF");
            Assert.That(WeaponSystemState.Acquire(AbilityKind.Teleport), Is.True, "fixture: TP");
            Assert.That(WeaponSystemState.Acquire(AbilityKind.Sentinels), Is.True, "fixture: S");

            var hudGo = new GameObject("HUD");
            HudController hud = null;
            try
            {
                hud = hudGo.AddComponent<HudController>();
                Invoke(hud, "Awake");
                Invoke(hud, "OnEnable");
                Canvas.ForceUpdateCanvases();

                var ff = FindRect(hudGo, "Force Field Button");
                var tp = FindRect(hudGo, "Teleport Button");
                var sentinel = FindRect(hudGo, "Sentinel Button");
                var capture = FindRect(hudGo, "Trap Button");
                Assert.That(ff, Is.Not.Null);
                Assert.That(tp, Is.Not.Null);
                Assert.That(sentinel, Is.Not.Null);

                Vector2 stick = hud.FireStickCentreForTest;
                var buttons = new[] { ff, tp, sentinel };
                for (int slot = 0; slot < buttons.Length; slot++)
                {
                    var b = buttons[slot];
                    Assert.That(b.gameObject.activeInHierarchy, Is.True, $"slot {slot} button must show when unlocked");
                    Assert.That(b.rect.width, Is.EqualTo(80f).Within(0.01f), $"{b.name} width");
                    Assert.That(b.rect.height, Is.EqualTo(80f).Within(0.01f), $"{b.name} height");
                    Vector2 fromStick = b.anchoredPosition - stick;
                    Assert.That(fromStick.magnitude, Is.EqualTo(230f).Within(2f), $"{b.name} distance from the fire-stick centre");
                    // slot 0 is directly left of the stick; each slot steps 22 degrees clockwise (up).
                    float expectedDeg = 180f - 22f * slot;
                    float actualDeg = Mathf.Atan2(fromStick.y, fromStick.x) * Mathf.Rad2Deg;
                    Assert.That(Mathf.Abs(Mathf.DeltaAngle(actualDeg, expectedDeg)), Is.LessThan(1f), $"{b.name} arc angle {actualDeg} vs {expectedDeg}");
                }

                Assert.That(capture.gameObject.activeSelf, Is.False, "a locked ability (Capture, p_trp unowned) has no button");

                // press-to-expand: pointer-down on the TP pad shows its aim stick, pointer-up hides it.
                var pad = tp.GetComponentInChildren<TeleportJoystickControl>(true);
                Assert.That(pad, Is.Not.Null, "the TP button must carry the Teleport touch control");
                Assert.That(hud.TeleportJoystickExpandedForTest, Is.False, "TP rests collapsed as its button");
                var e = new PointerEventData(null);
                pad.OnPointerDown(e);
                Assert.That(hud.TeleportJoystickExpandedForTest, Is.True, "pointer-down expands the Teleport joystick");
                pad.OnPointerUp(e);
                Assert.That(hud.TeleportJoystickExpandedForTest, Is.False, "pointer-up collapses it again");
            }
            finally
            {
                if (hud != null) Invoke(hud, "OnDisable");
                Object.DestroyImmediate(hudGo);
            }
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
