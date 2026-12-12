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

        // MV-1530 (HUD v3): the arc moved from the fire stick to the MOVE stick, bigger and spread out.
        // Fails on 9e0a7b8-era base (ed4c81f): buttons are 80 px on a 230 px arc around the FIRE stick.
        [Test]
        public void AbilityButtonsSitOnTheMoveStickCircleAndTeleportExpandsOnPress_MV1525()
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
                var move = FindRect(hudGo, "Move Joystick");
                var aim = FindRect(hudGo, "Aim Joystick");
                Assert.That(ff, Is.Not.Null);
                Assert.That(tp, Is.Not.Null);
                Assert.That(sentinel, Is.Not.Null);
                Assert.That(move, Is.Not.Null);
                Assert.That(aim, Is.Not.Null);

                // Sticks: previous centre was (189, 189) from the corner; move goes 40 left / 35 down,
                // fire 40 right / 35 down. Both rings (260 px) stay >= 16 inside the sides, >= 24 off the bottom.
                Assert.That(move.anchoredPosition.x, Is.EqualTo(189f - 40f).Within(0.01f), "move stick x");
                Assert.That(move.anchoredPosition.y, Is.EqualTo(189f - 35f).Within(0.01f), "move stick y");
                Assert.That(aim.anchoredPosition.x, Is.EqualTo(-(189f - 40f)).Within(0.01f), "fire stick x");
                Assert.That(aim.anchoredPosition.y, Is.EqualTo(189f - 35f).Within(0.01f), "fire stick y");
                float ringHalf = move.rect.width * 0.5f;
                Assert.That(move.anchoredPosition.x - ringHalf, Is.GreaterThanOrEqualTo(16f), "move ring side clearance");
                Assert.That(-aim.anchoredPosition.x - ringHalf, Is.GreaterThanOrEqualTo(16f), "fire ring side clearance");
                Assert.That(move.anchoredPosition.y - ringHalf, Is.GreaterThanOrEqualTo(24f - 0.01f), "move ring bottom clearance");
                Assert.That(aim.anchoredPosition.y - ringHalf, Is.GreaterThanOrEqualTo(24f - 0.01f), "fire ring bottom clearance");

                Vector2 stick = move.anchoredPosition;
                var buttons = new[] { ff, sentinel, tp };
                var sizes = new[] { 136f, 136f, 150f };
                var degs = new[] { 90f, 45f, 0f };
                for (int i = 0; i < buttons.Length; i++)
                {
                    var b = buttons[i];
                    Assert.That(b.gameObject.activeInHierarchy, Is.True, $"{b.name} must show when unlocked");
                    Assert.That(b.rect.width, Is.EqualTo(sizes[i]).Within(0.01f), $"{b.name} width");
                    Assert.That(b.rect.height, Is.EqualTo(sizes[i]).Within(0.01f), $"{b.name} height");
                    Vector2 fromStick = b.anchoredPosition - stick;
                    Assert.That(fromStick.magnitude, Is.EqualTo(275f).Within(2f), $"{b.name} distance from the move-stick centre");
                    float actualDeg = Mathf.Atan2(fromStick.y, fromStick.x) * Mathf.Rad2Deg;
                    Assert.That(Mathf.Abs(Mathf.DeltaAngle(actualDeg, degs[i])), Is.LessThan(1f), $"{b.name} angle {actualDeg} vs {degs[i]}");
                    Assert.That(Vector2.Distance(b.anchoredPosition, stick), Is.GreaterThanOrEqualTo(ringHalf + sizes[i] * 0.5f + 24f), $"{b.name} clear of the move ring");
                    Vector2 fire = aim.anchoredPosition; // from the right edge; buttons are from the left edge
                    float canvasW = ((RectTransform)aim.parent).rect.width;
                    Vector2 fireFromLeft = new Vector2(canvasW + fire.x, fire.y);
                    Assert.That(Vector2.Distance(b.anchoredPosition, fireFromLeft), Is.GreaterThanOrEqualTo(400f), $"{b.name} stays off the fire stick");
                    for (int k = i + 1; k < buttons.Length; k++)
                        Assert.That(Vector2.Distance(b.anchoredPosition, buttons[k].anchoredPosition),
                            Is.GreaterThanOrEqualTo(sizes[i] * 0.5f + sizes[k] * 0.5f + 24f), $"{b.name}/{buttons[k].name} gap");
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
