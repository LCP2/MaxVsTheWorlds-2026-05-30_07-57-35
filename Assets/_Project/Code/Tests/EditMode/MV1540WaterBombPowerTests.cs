using NUnit.Framework;
using MaxWorlds.Core;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1540: Water Bomb splash radius 1.10/1.65/2.20 m and FIRE RATE levels 4-5 (cooldown
    /// 6.43/5.14/3.86/2.57/1.29 s). Reads RESOLVED values through RigState/WeaponSystemState.</summary>
    public sealed class MV1540WaterBombPowerTests
    {
        [SetUp]
        [TearDown]
        public void Clear()
        {
            WeaponSystemState.Reset();
            foreach (string id in RigBoard.AllCategoryIds) RigState.UnlockCategory(id);
            DevTuning.Reset();
        }

        [Test]
        public void SplashRadiusAndFireRateLevelsResolveToTheMV1540Curve()
        {
            WeaponSystemState.Acquire(AbilityKind.WaterBalloon);
            RigState.AcquireCap("s_rte");
            float[] cooldowns = { 6.43f, 5.14f, 3.86f, 2.57f, 1.29f };
            for (int level = 1; level <= 5; level++)
            {
                Assert.That(WeaponSystemState.WaterBalloonTrackLevel(WaterBalloonTrackKind.RepeatFire), Is.EqualTo(level),
                    $"s_rte must be raisable to level {level}");
                Assert.That(WeaponSystemState.WaterBalloonEffectiveCooldownSeconds(),
                    Is.EqualTo(cooldowns[level - 1]).Within(0.01f), $"cooldown at FIRE RATE L{level}");
                if (level < 5)
                    Assert.That(WeaponSystemState.LevelUpWaterBalloonTrack(WaterBalloonTrackKind.RepeatFire), Is.True);
            }
            Assert.That(WeaponSystemState.LevelUpWaterBalloonTrack(WaterBalloonTrackKind.RepeatFire), Is.False,
                "FIRE RATE caps at 5");

            RigState.AcquireCap("s_spl");
            float[] radii = { 1.10f, 1.65f, 2.20f };
            for (int level = 1; level <= 3; level++)
            {
                Assert.That(PlayerAbilities.SplashRadius, Is.EqualTo(radii[level - 1]).Within(0.01f),
                    $"splash radius at SPLASH L{level}");
                if (level < 3) WeaponSystemState.LevelUpWaterBalloonTrack(WaterBalloonTrackKind.SplashArea);
            }
        }
    }
}
