using System.Text;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1689: World 1 robot classes are sized to a DAMAGE-FIRST primary dps (all banked Parts on p_dmg) with higher
    /// small/medium/heavy seconds-to-kill; devices stay on the even-spread curve. Prints the before/after table.</summary>
    public sealed class MV1689W1DamageFirstToughnessTests
    {
        [TearDown]
        public void TearDown() { DevTuning.Reset(); AreaThreat.ResetCache(); RigBoard.ResetForTests(); }

        private static float Before(float dps, float tank, float[] d, int area, int n) =>
            dps * Mathf.Min(Mathf.Lerp(d[0], d[1], (area - 1f) / (n - 1f)), d[2] * tank);

        [Test]
        public void World1_SmallClassHp_IsDamageFirstDpsTimesTtk_AndPylonRowIsUnchanged()
        {
            int w = 0;
            AreaThreat.ResetCache();
            int n = WorldLibrary.Load(WorldCatalog.Get(w).ConfigKey).dials.areaCount;
            var old = new ToughnessTtk();   // the pre-change shipped table, also what every other world still uses
            var sb = new StringBuilder("[MV-1689] W1 a | evenDps dfDps tank | Small Medium Heavy Brute Shed Pylon (before -> after)\n");
            foreach (int a in new[] { 1, 5, 10, 15, 20, 25, 30 })
            {
                float even = AreaThreat.PrimaryPowerAt(w, a), df = AreaThreat.RobotPrimaryPowerAt(w, a), tank = AreaThreat.TankSecondsAt(w, a);
                sb.Append($"a{a} | {even:F1} {df:F1} {tank:F1}");
                foreach (ToughnessClass c in new[] { ToughnessClass.Small, ToughnessClass.Medium, ToughnessClass.Heavy, ToughnessClass.Brute, ToughnessClass.Shed, ToughnessClass.Pylon })
                    sb.Append($" | {c} {Before(even, tank, old.For(c), a, n):F0}->{AreaThreat.TargetHealth(w, a, c):F0}");
                sb.Append('\n');
                Assert.AreEqual(Before(even, tank, old.For(ToughnessClass.Pylon), a, n), AreaThreat.TargetHealth(w, a, ToughnessClass.Pylon), 0.5f, $"a{a} pylon unchanged");
            }
            Debug.Log(sb.ToString());

            foreach (int a in new[] { 15, 25 })
            {
                float tank = AreaThreat.TankSecondsAt(w, a);
                float expected = AreaThreat.RobotPrimaryPowerAt(w, a) * Mathf.Min(Mathf.Lerp(0.8f, 2.0f, (a - 1f) / (n - 1f)), 0.15f * tank);
                Assert.AreEqual(expected, AreaThreat.TargetHealth(w, a, ToughnessClass.Small), 1f, $"a{a} small HP");
            }
            float before15 = Before(AreaThreat.PrimaryPowerAt(w, 15), AreaThreat.TankSecondsAt(w, 15), old.small, 15, n);
            Assert.GreaterOrEqual(AreaThreat.TargetHealth(w, 15, ToughnessClass.Small), 2f * before15, "a15 small HP at least doubles");
        }
    }
}
