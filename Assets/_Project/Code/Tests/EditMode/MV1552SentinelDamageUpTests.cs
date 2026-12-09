using NUnit.Framework;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1552, Lee: Sentinels need to do more damage all the way up the scale — per-shot damage is
    /// 4 at Damage (u_dmg) level 0 and each level adds 2.
    /// </summary>
    public sealed class MV1552SentinelDamageUpTests
    {
        [Test]
        public void DamagePerShotStartsAtFourAndGainsTwoPerLevel()
        {
            var perShot = new float[4];
            var levels = new[] { 0, 1, 5, 8 };
            for (int i = 0; i < levels.Length; i++)
                perShot[i] = AbilityTuning.SentinelDamagePerShot(
                    levels[i], AbilityTuning.DefaultSentinelBaseDamage, AbilityTuning.DefaultSentinelDamagePerLevel);

            CollectionAssert.AreEqual(new[] { 4f, 6f, 14f, 20f }, perShot,
                "Sentinel per-shot damage at u_dmg levels 0, 1, 5, 8");
        }
    }
}
