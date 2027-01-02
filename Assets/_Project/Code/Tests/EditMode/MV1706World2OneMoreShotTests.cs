using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Combat;
using MaxWorlds.Enemies;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1706: at World 2's beginning weapon levels every robot class takes MORE shots than it did at the pre-cut
    /// base pulse damage (12), while robot max HP is unchanged (the toughness model stays on the pre-cut basis).</summary>
    public sealed class MV1706World2OneMoreShotTests
    {
        [SetUp]
        [TearDown]
        public void Clear()
        {
            WeaponSystemState.Reset();
            RigState.Reset();
            RigBoard.ResetForTests();
            AreaThreat.ResetCache();
        }

        [Test]
        public void World2RobotsTakeMoreShotsAtBeginningLevelsWithUnchangedHp()
        {
            int w = WorldCatalog.IndexOf(WorldIds.Stormdrain);
            WeaponSystemState.ApplyWeaponCoreMorph(w);
            var go = new GameObject("MV-1706 PulseLaser");
            try
            {
                float dmg = go.AddComponent<PulseLaser>().EffectiveDamagePerPulse;   // beginning level, as the game resolves it
                float before = PulseLaser.ToughnessBasisDamagePerPulse;              // the pre-cut base
                Assert.That(dmg, Is.LessThan(before), "World 2's base pulse damage must be cut below the pre-cut base");
                // pre-change max HP (measured on base 1c5f21b): class, area -> HP
                var hp = new (ToughnessClass c, int a, float v)[]
                {
                    (ToughnessClass.Small, 1, 43.56f), (ToughnessClass.Small, 16, 79.02f), (ToughnessClass.Small, 31, 154.29f),
                    (ToughnessClass.Medium, 1, 124.44f), (ToughnessClass.Medium, 16, 250.24f), (ToughnessClass.Medium, 31, 493.71f),
                    (ToughnessClass.Heavy, 1, 217.78f), (ToughnessClass.Heavy, 16, 490.00f), (ToughnessClass.Heavy, 31, 980.00f),
                    (ToughnessClass.Brute, 1, 311.11f), (ToughnessClass.Brute, 16, 700.00f), (ToughnessClass.Brute, 31, 1400.00f),
                };
                foreach (var (c, a, v) in hp)
                {
                    float now = AreaThreat.TargetHealth(w, a, c);
                    Assert.That(now, Is.EqualTo(v).Within(0.05f), $"{c} a{a} max HP must be unchanged");
                    int shotsBefore = Mathf.CeilToInt(now / before - 1e-4f), shotsNow = Mathf.CeilToInt(now / dmg - 1e-4f);
                    Assert.That(shotsNow, Is.GreaterThan(shotsBefore), $"{c} a{a}: shots-to-kill {shotsBefore} -> {shotsNow} must rise");
                }
                Assert.That(Mathf.CeilToInt(AreaThreat.TargetHealth(w, 1, ToughnessClass.Small) / dmg - 1e-4f), Is.EqualTo(5), "Small a1: 4 shots -> exactly 5");
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
