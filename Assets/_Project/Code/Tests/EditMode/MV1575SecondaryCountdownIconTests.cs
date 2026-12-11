using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Enemies;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1575: the HUD's secondary-weapon countdown icon (ring fill, position, ammo text, hidden when unowned).</summary>
    public sealed class MV1575SecondaryCountdownIconTests
    {
        private static readonly MethodInfo RobotOnEnable =
            typeof(RobotEnemy).GetMethod("OnEnable", BindingFlags.NonPublic | BindingFlags.Instance);

        [SetUp] public void SetUp() { Reset(); RigBoard.UseWorld(WorldCatalog.IndexOf(WorldIds.Stormdrain)); }
        [TearDown] public void TearDown() { Reset(); RigBoard.ResetForTests(); }

        private static void Reset()
        {
            WeaponSystemState.Reset(); RigState.Reset(); PickupWallet.Reset();
            PlayerRocket.DestroyAllActive(); RobotEnemy.ResetRegistry();
        }

        private static RectTransform NewRoot(string n)
        {
            var go = new GameObject(n, typeof(RectTransform));
            return (RectTransform)go.transform;
        }

        [Test]
        public void SecondaryIconRingPositionAmmoAndVisibility_MV1575()
        {
            var safe = NewRoot("Safe"); var full = NewRoot("Full");
            var rackGo = new GameObject("Max");
            RobotEnemy robot = null;
            try
            {
                var bars = new MaxStatusBars(safe, full);
                WeaponSystemState.SecondaryKind = SecondaryKind.ShoulderRack;
                PickupWallet.SetPowerCellSecondary(24);
                var rack = rackGo.AddComponent<ShoulderRack>();

                // Unowned: icon inactive.
                bars.SetSecondary(SecondaryHudResolver.Resolve(null, rack));
                bars.Tick(1f, 0f, null, 1f, Color.cyan);
                Assert.That(bars.SecondaryVisible, Is.False, "no secondary owned -> icon inactive");

                RigState.RestoreSnapshot(new Dictionary<string, int> { { "s_rkt", 1 }, { "s_sal", 1 } }, new[] { "SECONDARY" });
                float interval = AbilityTuning.DefaultShoulderRackBaseReloadSeconds;

                // Half the interval -> ring 0.5.
                rack.Tick(interval * 0.5f);
                bars.SetSecondary(SecondaryHudResolver.Resolve(null, rack));
                bars.Tick(1f, 0f, null, 1f, Color.cyan);
                Assert.That(bars.SecondaryVisible, Is.True);
                Assert.That(bars.SecondaryRingFill, Is.EqualTo(0.5f).Within(0.02f), "half the interval -> half ring");
                Assert.That(bars.SecondaryAmmoText.text, Is.EqualTo("24"), "rack shows its ammo count");

                // Position follows the weapon bar's right end at two lengths.
                foreach (float ratio in new[] { 1f, 0.5f })
                {
                    bars.SetBarRatios(1f, ratio);
                    bars.Tick(1f, 0f, null, 1f, Color.cyan);
                    float barRight = bars.WeaponRect.anchoredPosition.x + bars.WeaponRect.sizeDelta.x;
                    Assert.That(bars.SecondaryRect.anchoredPosition.x, Is.EqualTo(barRight + MaxStatusBars.SecondaryIconGap).Within(2f),
                        "icon centre = bar right edge + gap at ratio " + ratio);
                }

                // A shot: ring snaps empty.
                robot = new GameObject("Robot").AddComponent<RobotEnemy>();
                robot.gameObject.AddComponent<CharacterController>();
                robot.transform.position = new Vector3(6f, 0f, 0f);
                robot.Apply(EnemyArchetype.Rusher);
                RobotOnEnable.Invoke(robot, null);
                Physics.SyncTransforms();
                rack.Tick(interval * 0.5f + 0.02f);
                bars.SetSecondary(SecondaryHudResolver.Resolve(null, rack));
                bars.Tick(0.016f, 0f, null, 1f, Color.cyan);
                Assert.That(bars.SecondaryRingFill, Is.LessThanOrEqualTo(0.05f), "right after a shot the ring is empty");
                Assert.That(bars.SecondaryAmmoText.text, Is.EqualTo("23"));

                // MV-1598: the water balloon spends the same ammo, so it shows the count too.
                WeaponSystemState.SecondaryKind = SecondaryKind.WaterBalloon;
                var wb = SecondaryHudResolver.Resolve(null, rack);
                Assert.That(wb.Ammo, Is.EqualTo(PickupWallet.PowerCellsSecondary), "water balloon carries the ammo count");
                wb.Owned = true;
                bars.SetSecondary(wb);
                bars.Tick(0.016f, 0f, null, 1f, Color.cyan);
                Assert.That(bars.SecondaryAmmoText.text, Is.EqualTo("23"), "ammo count shown for the water balloon");
            }
            finally
            {
                PlayerRocket.DestroyAllActive();
                if (robot != null) Object.DestroyImmediate(robot.gameObject);
                Object.DestroyImmediate(rackGo);
                Object.DestroyImmediate(safe.gameObject); Object.DestroyImmediate(full.gameObject);
            }
        }
    }
}
