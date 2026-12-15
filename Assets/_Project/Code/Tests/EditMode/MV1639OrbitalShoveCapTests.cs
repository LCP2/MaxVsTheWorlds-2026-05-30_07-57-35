using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Player;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1639 - total orbital shove on Max is capped at 0.625 m per rolling second.</summary>
    public sealed class MV1639OrbitalShoveCapTests
    {
        private static readonly Vector3 RigOrigin = new Vector3(0f, 500f, 0f);
        private GameObject _max;
        private PlayerController _player;
        private MethodInfo _tickForced;
        private float _now;

        [SetUp]
        public void SetUp()
        {
            DevTuning.Reset();
            OrbitalMissile.DestroyPoolForTests();
            OrbitalShoveLedger.Clock = () => _now;
            _max = new GameObject("MV-1639 Max", typeof(CharacterController), typeof(PlayerController), typeof(PlayerHealth));
            _max.transform.position = RigOrigin;
            _player = _max.GetComponent<PlayerController>();
            foreach (var c in new Object[] { _player, _max.GetComponent<PlayerHealth>() })
                c.GetType().GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(c, null);
            Physics.SyncTransforms();
            _tickForced = typeof(PlayerController).GetMethod("TickForcedMove", BindingFlags.NonPublic | BindingFlags.Instance);
        }

        [TearDown]
        public void TearDown()
        {
            DevTuning.Reset();
            OrbitalShoveLedger.Clock = null;
            OrbitalMissile.DestroyPoolForTests();
            if (_max != null) Object.DestroyImmediate(_max);
        }

        private void Hit()
        {
            var m = OrbitalMissile.Spawn(RigOrigin + new Vector3(0f, 0f, 8f), Vector3.back, _max.transform, 0);
            m.transform.position = _max.transform.position + new Vector3(0f, 1.7f, 0.3f);
            m.Tick(0.01f);
            for (int i = 0; i < 100 && _player.IsForcedMoveActive; i++) _tickForced.Invoke(_player, new object[] { 0.02f });
        }

        [Test]
        public void FourHitsInHalfASecondShoveAtMostOneBudget_FifthAfterAWindowShovesAgain()
        {
            for (int k = 0; k < 4; k++) { Hit(); _now += 0.125f; }
            float total = Vector3.Distance(RigOrigin, _max.transform.position);
            Assert.LessOrEqual(total, 0.625f + 0.05f, "four hits within 0.5 s");

            _now = 1.1f;
            Vector3 before = _max.transform.position;
            Hit();
            Assert.Greater(Vector3.Distance(before, _max.transform.position), 0.3f, "fifth hit 1.1 s after the first shoves again");
        }
    }
}
