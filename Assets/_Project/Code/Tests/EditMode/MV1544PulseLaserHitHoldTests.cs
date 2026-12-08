using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Combat;
using MaxWorlds.Enemies;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1544: the Pulse Laser (World 2 primary) must hold + tiny-push a robot it hits, like every other
    /// weapon (MV-1476/MV-1480). Asserts the resolved hold state and the robot's resolved knockback impulse
    /// (Tier 2). Because the push is sized per real hit rate (spec: displacement per second matches the
    /// other primaries), a slower weapon's single hit is a bigger nudge than the hose's 10 Hz hit, so the
    /// "not larger than the WaterBlaster" bound is asserted per second of sustained fire.
    /// </summary>
    public sealed class MV1544PulseLaserHitHoldTests
    {
        private static readonly BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;

        [Test]
        public void PulseLaserHit_HoldsRusher_WithPositivePushNoLargerThanWaterBlasterPerSecond()
        {
            RobotEnemy.ResetRegistry();
            WeaponSystemState.Reset();
            RigState.RestoreSnapshot(new Dictionary<string, int> { { "p_dmg", 3 } }, new string[0]);
            var laserGo = new GameObject("PulseLaser");
            var rgo = new GameObject("Rusher") { transform = { position = new Vector3(0f, 500f, 6f) } };
            try
            {
                var laser = laserGo.AddComponent<PulseLaser>();
                typeof(PulseLaser).GetMethod("Awake", NP).Invoke(laser, null);
                laserGo.transform.position = new Vector3(0f, 500f, 0f);
                var cc = rgo.AddComponent<CharacterController>();
                var r = rgo.AddComponent<RobotEnemy>();
                typeof(RobotEnemy).GetField("_cc", NP).SetValue(r, cc);
                r.Apply(EnemyArchetype.Rusher);

                typeof(PulseLaser).GetMethod("RegisterHit", NP).Invoke(laser, new object[] { r, 9f });

                Assert.IsTrue(r.IsHitHeld, "a Pulse Laser hit holds the robot");
                float impulse = ((Vector3)typeof(RobotEnemy).GetField("_knockback", NP).GetValue(r)).magnitude;
                Assert.Greater(impulse, 0f, "and nudges it");

                float hitsPerSecond = 1f / laser.PulseInterval;
                float laserPerSecond = impulse * impulse / (2f * WeaponPush.ReferenceDecay) * hitsPerSecond;
                float hosePerSecond = WeaponPush.DisplacementPerHit(WeaponPush.HoseHitsPerSecond, WeaponPush.CurrentPowerLevel)
                                      * WeaponPush.HoseHitsPerSecond;
                Assert.LessOrEqual(laserPerSecond, hosePerSecond + 1e-4f,
                    "sustained push per second is no larger than the WaterBlaster's at the same POWER");
            }
            finally
            {
                Object.DestroyImmediate(laserGo); Object.DestroyImmediate(rgo);
                RobotEnemy.ResetRegistry(); WeaponSystemState.Reset();
            }
        }
    }
}
