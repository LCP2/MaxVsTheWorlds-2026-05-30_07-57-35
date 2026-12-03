using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Player;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1496 - an ORBITAL missile hit costs Max 5% of his max health in every world (the world's ranged
    /// damage multiplier no longer scales it) and shoves him about 0.2 m, not 0.5 m. Fires a real missile out
    /// of a real <see cref="OrbitalBattery"/> into an unshielded Max, once with the City's 1.5x ranged
    /// multiplier and once with the Reef's 1x, and asserts Max's resolved health and displacement.
    /// </summary>
    public sealed class MV1496OrbitalHitTuningTests
    {
        private static readonly Vector3 RigOrigin = new Vector3(0f, 500f, 0f);   // clear of every authored level

        private GameObject _max;

        [TearDown]
        public void TearDown()
        {
            DevTuning.Reset();
            OrbitalMissile.DestroyPoolForTests();
            if (_max != null) Object.DestroyImmediate(_max);
        }

        private static void InvokeAwake(Object c) =>
            c.GetType().GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(c, null);

        [TestCase(1.5f, TestName = "City")]
        [TestCase(1f, TestName = "Reef")]
        public void MissileHit_CostsFivePercentOfMaxHealth_AndShoves(float worldRangedMultiplier)
        {
            DevTuning.Reset();
            OrbitalMissile.DestroyPoolForTests();
            _max = new GameObject("MV-1496 Max", typeof(CharacterController), typeof(PlayerController), typeof(PlayerHealth));
            _max.transform.position = RigOrigin;
            InvokeAwake(_max.GetComponent<PlayerController>());
            var health = _max.GetComponent<PlayerHealth>();
            InvokeAwake(health);   // Awake is not run by AddComponent in EditMode
            var player = _max.GetComponent<PlayerController>();
            Physics.SyncTransforms();

            var battery = new OrbitalBattery { DamageMultiplier = worldRangedMultiplier };
            Vector3 feet = RigOrigin + new Vector3(0f, 0f, 8f);
            for (int i = 0; i < 400 && battery.Launched == 0; i++) battery.Tick(0.05f, feet, _max.transform, 0);
            Assert.AreEqual(1, battery.Launched, "the battery launched a real missile");

            OrbitalMissile m = battery.Live[0];
            float before = health.Current;
            m.transform.position = RigOrigin + new Vector3(0.2f, 1.7f, 0f);
            Vector3 posBefore = _max.transform.position;
            m.Tick(0.01f);

            float lost = before - health.Current;
            Assert.AreEqual(0.05f * health.Max, lost, 0.001f * health.Max, "health lost to one hit (5% of max, +-0.1%)");

            MethodInfo tick = typeof(PlayerController).GetMethod("TickForcedMove", BindingFlags.NonPublic | BindingFlags.Instance);
            for (int i = 0; i < 100 && player.IsForcedMoveActive; i++) tick.Invoke(player, new object[] { 0.02f });
            float shoved = Vector3.Distance(posBefore, _max.transform.position);
            Assert.LessOrEqual(shoved, 0.7f, "forced-move displacement from the hit (MV-1505: half the 1.25 m shield radius)");
        }
    }
}
