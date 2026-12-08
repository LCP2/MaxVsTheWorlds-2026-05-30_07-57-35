using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Player;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1543: Max's intake cap (12% max HP per rolling second) and LAST STAND window.</summary>
    public sealed class MV1543DamageCapLastStandTests
    {
        private GameObject _go;
        private PlayerHealth _health;
        private float _now;

        [SetUp]
        public void SetUp()
        {
            DevMode.Reset();
            DevTuning.Reset();
            _go = new GameObject("Max", typeof(CharacterController), typeof(PlayerController), typeof(PlayerHealth));
            _health = _go.GetComponent<PlayerHealth>();
            _health.Initialize();
            _now = 100f;
            _health.TimeSource = () => _now;
        }

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
            DevMode.Reset();
            DevTuning.Reset();
        }

        private void Hit(float amount) =>
            _health.TakeDamage(new DamageInfo(amount, Vector3.zero, Vector3.forward, Team.Enemy));

        [Test]
        public void Cap_ThenLastStandWindow_ThenRearm()
        {
            Assert.That(_health.Max, Is.EqualTo(500f).Within(0.001f));

            // 300 damage in ten 30-point hits inside 0.5 s (same clock instant - the bucket's refill
            // within the window is not what is under test): the 60/s cap lets only 60 land.
            for (int i = 0; i < 10; i++) Hit(30f);
            Assert.That(_health.Current, Is.GreaterThanOrEqualTo(440f), "intake cap must discard the excess");

            // From 180 HP (36%): a 20 hit crosses below 35% and opens LAST STAND; the next 40 inside 1.5 s removes 20.
            _now += 2f;
            _health.SetCurrent(180f);
            Hit(20f);
            Assert.That(_health.Current, Is.EqualTo(160f).Within(0.01f));
            Assert.That(_health.LastStandActive, Is.True);
            _now += 0.5f;
            Hit(40f);
            Assert.That(_health.Current, Is.EqualTo(140f).Within(0.01f), "LAST STAND halves the hit");

            // After the window ends and health recovers to 52%, dropping below 35% opens it a second time.
            _now += 2f;
            Assert.That(_health.LastStandActive, Is.False);
            _health.SetCurrent(260f);
            _health.SetCurrent(180f);
            Hit(20f);
            Assert.That(_health.LastStandActive, Is.True, "re-armed after recovering to >= 50%");
        }
    }
}
