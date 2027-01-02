using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Combat;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1567, Lee: World 2 LPPE base pulse damage 12 (MV-1706: now 10.45), POWER +25% per level (L1 12, L8 33), LPPE only.
    /// World 1's RCDA (shared 0.2/level curve) must be unchanged at its own max level.
    /// </summary>
    public sealed class MV1567LppePowerCurveTests
    {
        [SetUp]
        [TearDown]
        public void Clear()
        {
            WeaponSystemState.Reset();
            RigState.Reset();
            RigBoard.ResetForTests();
        }

        [Test]
        public void LppeResolvesTwelveAtPowerOneAndThirtyThreeAtPowerEightWhileRcdaMaxIsUnchanged()
        {
            // World 1 first: RCDA at its own cap (7) = base * (1 + 0.2*6), exactly as before this ticket.
            var blasterGo = new GameObject("MV-1567 WaterBlaster");
            try
            {
                var blaster = blasterGo.AddComponent<WaterBlaster>();
                while (WeaponSystemState.LevelUpTrack(WeaponTrackKind.Damage)) { }
                Assert.That(blaster.EffectiveDamagePerTick, Is.EqualTo(WaterBlaster.DefaultDamagePerTick * 2.2f).Within(1e-3f),
                    "World 1 RCDA damage at max level must be unchanged (2.2x base)");
            }
            finally { Object.DestroyImmediate(blasterGo); }

            WeaponSystemState.Reset();
            RigState.Reset();
            RigBoard.ResetForTests();
            WeaponSystemState.ApplyWeaponCoreMorph(WorldCatalog.IndexOf(WorldIds.Stormdrain));

            var laserGo = new GameObject("MV-1567 PulseLaser");
            try
            {
                var laser = laserGo.AddComponent<PulseLaser>();
                Assert.That(laser.EffectiveDamagePerPulse, Is.EqualTo(10.45f).Within(0.01f), "POWER 1 must resolve to 10.45 per pulse (MV-1706)");
                while (RigState.RaiseLevel("p_dmg")) { }
                Assert.That(RigState.Level("p_dmg"), Is.EqualTo(8));
                Assert.That(laser.EffectiveDamagePerPulse, Is.EqualTo(28.7375f).Within(0.01f), "POWER 8 must resolve to 28.74 per pulse (MV-1706)");
            }
            finally { Object.DestroyImmediate(laserGo); }
        }
    }
}
