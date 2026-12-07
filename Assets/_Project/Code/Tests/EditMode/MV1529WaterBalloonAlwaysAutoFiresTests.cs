using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1529 (the one new test): the Water Balloon always auto-fires once owned and sentinels always lock
    /// on. With the balloon owned and no <c>s_aut</c> node anywhere, the HUD's auto-fire driver is active,
    /// <see cref="Sentinel.FocusEnabled"/> is true, and the HUD builds NO Water Balloon button/joystick, NO
    /// AUTO toggle and NO Focus toggle (the GameObjects are absent, not merely hidden).
    /// </summary>
    public sealed class MV1529WaterBalloonAlwaysAutoFiresTests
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
        public void BalloonAutoFiresWithNoControlsAndSentinelsAlwaysFocus_MV1529()
        {
            Assert.That(RigBoard.Exists("s_aut"), Is.False, "the AUTO-FIRE node is gone from the RIG board");
            Assert.That(RigBoard.Exists("s_rte"), Is.True, "FIRE RATE survives, re-parented to the balloon");

            // Everything that used to make the old toggles show: balloon owned, sentinel owned, u_mov >= 1.
            Assert.That(WeaponSystemState.Acquire(AbilityKind.WaterBalloon), Is.True, "fixture: balloon owned");
            Assert.That(WeaponSystemState.Acquire(AbilityKind.Sentinels), Is.True, "fixture: sentinel owned");
            RigState.AcquireCap("u_mov");
            PickupWallet.SetPowerCellSecondary(5);

            var maxGo = new GameObject("MV1529-Max");
            var hudGo = new GameObject("HUD");
            HudController hud = null;
            try
            {
                maxGo.AddComponent<PlayerAbilities>();

                hud = hudGo.AddComponent<HudController>();
                Invoke(hud, "Awake");
                Invoke(hud, "OnEnable");
                WeaponSystemState.RebuildAcquiredFromRigState();

                var driver = hudGo.GetComponentInChildren<WaterBalloonAutoFire>(true);
                Assert.That(driver, Is.Not.Null, "the HUD must build the balloon's auto-fire driver");
                Assert.That(driver.Active, Is.True, "an owned, ready balloon auto-fires with no toggle and no s_aut");
                Assert.That(Sentinel.FocusEnabled, Is.True, "sentinels always lock on");

                foreach (string name in new[]
                         {
                             "Water Balloon Button", "Water Balloon Joystick", "Water Balloon Touch",
                             "Water Balloon Auto-fire Toggle", "Sentinel Focus Toggle",
                         })
                {
                    Assert.That(Find(hudGo, name), Is.Null, $"'{name}' must not exist in the HUD tree");
                }
            }
            finally
            {
                if (hud != null) Invoke(hud, "OnDisable");   // unsubscribe the static HudSignals/WeaponSystemState handlers
                Object.DestroyImmediate(hudGo);
                Object.DestroyImmediate(maxGo);
            }
        }

        private static Transform Find(GameObject go, string name)
        {
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        private static void Invoke(Object component, string methodName) =>
            component.GetType().GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(component, null);
    }
}
