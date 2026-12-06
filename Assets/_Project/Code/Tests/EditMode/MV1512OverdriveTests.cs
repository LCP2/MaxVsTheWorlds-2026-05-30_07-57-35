using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Combat;
using MaxWorlds.Pickups;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1512 - OVERDRIVE: each of the five primaries' resolved damage x2 and fire interval x(1/1.5) while active.</summary>
    public sealed class MV1512OverdriveTests
    {
        private GameObject _go;

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
            BoosterState.Clear();
            BoosterState.ResetCycle();
        }

        [Test]
        public void Overdrive_DoublesDamageAndShortensInterval_OnAllFivePrimaries()
        {
            BoosterState.Clear();
            _go = new GameObject("MV1512");
            var wb = _go.AddComponent<WaterBlaster>();
            var pl = _go.AddComponent<PulseLaser>();
            var ri = _go.AddComponent<Ricochet>();
            var ut = _go.AddComponent<Undertow>();
            var lm = _go.AddComponent<LightMissile>();

            float[] dmg0 = { wb.EffectiveDamagePerTick, pl.EffectiveDamagePerPulse, ri.EffectiveDamagePerDisc, ut.EffectiveDamagePerTick, lm.EffectiveDamagePerBall };
            float[] iv0 = { wb.FireInterval, pl.PulseInterval, ri.FireInterval, ut.FireInterval, lm.FireInterval };

            BoosterState.Collect(BoosterKind.Overdrive); BoosterState.Use(BoosterKind.Overdrive);
            float[] dmg1 = { wb.EffectiveDamagePerTick, pl.EffectiveDamagePerPulse, ri.EffectiveDamagePerDisc, ut.EffectiveDamagePerTick, lm.EffectiveDamagePerBall };
            float[] iv1 = { wb.FireInterval, pl.PulseInterval, ri.FireInterval, ut.FireInterval, lm.FireInterval };

            for (int i = 0; i < 5; i++)
            {
                Assert.Greater(dmg0[i], 0f, "weapon " + i + " base damage");
                Assert.AreEqual(dmg0[i] * 2f, dmg1[i], 1e-4f, "weapon " + i + " damage x2");
                Assert.AreEqual(iv0[i] / 1.5f, iv1[i], 1e-5f, "weapon " + i + " interval x(1/1.5)");
            }
            BoosterState.Clear();
            Assert.AreEqual(dmg0[0], wb.EffectiveDamagePerTick, 1e-4f, "inactive again = x1");
        }
    }
}
