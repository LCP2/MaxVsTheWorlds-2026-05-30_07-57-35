using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Player;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1505 - each ORBITAL missile hit pushes Max exactly 0.5 x his current shield radius (0.625 m at
    /// 1.25 m, 1.0 m at 2.0 m), over 0.1 s, once per missile. Fires real missiles at a real PlayerController
    /// and measures Max's resolved displacement. Displacement sources found for an ORBITAL hit: only
    /// OrbitalMissile.HitTarget -> PlayerController.ApplyForcedMove (a popped missile cannot hit twice;
    /// PlayerHealth.TakeDamage and the shield apply no displacement).
    /// </summary>
    public sealed class MV1505OrbitalPushTests
    {
        private static readonly Vector3 RigOrigin = new Vector3(0f, 500f, 0f);
        private GameObject _max;
        private PlayerController _player;
        private PlayerHealth _health;
        private MethodInfo _tickForced;
        private float _now;   // MV-1639: the shove ledger's clock; each phase below is >1 s apart

        [SetUp]
        public void SetUp()
        {
            DevTuning.Reset();
            OrbitalMissile.DestroyPoolForTests();
            OrbitalShoveLedger.Clock = () => _now;
            _max = new GameObject("MV-1505 Max", typeof(CharacterController), typeof(PlayerController), typeof(PlayerHealth));
            _max.transform.position = RigOrigin;
            _player = _max.GetComponent<PlayerController>();
            _health = _max.GetComponent<PlayerHealth>();
            Invoke(_player, "Awake");
            Invoke(_health, "Awake");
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

        private static void Invoke(Object c, string name) =>
            c.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(c, null);

        private OrbitalMissile Fire()
        {
            // Launched from +Z flying -Z, placed just short of Max so its next tick is the contact.
            var m = OrbitalMissile.Spawn(RigOrigin + new Vector3(0f, 0f, 8f), Vector3.back, _max.transform, 0);
            Assert.IsNotNull(m, "a real missile spawned");
            m.transform.position = RigOrigin + new Vector3(0f, 1.7f, 0.3f);
            return m;
        }

        private void RunForcedMove()
        {
            for (int i = 0; i < 100 && _player.IsForcedMoveActive; i++) _tickForced.Invoke(_player, new object[] { 0.02f });
        }

        [Test]
        public void OrbitalHit_PushesHalfTheShieldRadius_OncePerMissile()
        {
            // one hit, default 1.25 m shield -> 0.625 m
            Vector3 p0 = _max.transform.position;
            Fire().Tick(0.01f);
            RunForcedMove();
            Assert.AreEqual(0.625f, Vector3.Distance(p0, _max.transform.position), 0.05f, "push at 1.25 m shield");

            // shield upgraded to 2.0 m -> 1.0 m
            _now += 2f;
            DevTuning.ForceFieldRadius = 2f;
            _max.transform.position = RigOrigin; Physics.SyncTransforms();
            Fire().Tick(0.01f);
            RunForcedMove();
            Assert.AreEqual(1.0f, Vector3.Distance(RigOrigin, _max.transform.position), 0.05f, "push at 2.0 m shield");

            // a missile that keeps overlapping Max for 0.5 s hits exactly once
            _now += 2f;
            DevTuning.ForceFieldRadius = null;
            _max.transform.position = RigOrigin; Physics.SyncTransforms();
            float before = _health.Current;
            var m = Fire();
            for (int i = 0; i < 50; i++) { m.transform.position = RigOrigin + new Vector3(0f, 1.7f, 0.1f); m.Tick(0.01f); }
            Assert.AreEqual(0.06f * _health.Max, before - _health.Current, 0.001f * _health.Max, "one hit's damage only");

            _now += 2f;
            // three missiles within 0.3 s move Max no more than 3 x 0.625 m
            RunForcedMove();
            _max.transform.position = RigOrigin; Physics.SyncTransforms();
            for (int k = 0; k < 3; k++)
            {
                Fire().Tick(0.01f);
                _tickForced.Invoke(_player, new object[] { 0.1f });
            }
            RunForcedMove();
            Assert.LessOrEqual(Vector3.Distance(RigOrigin, _max.transform.position), 3f * 0.625f + 0.05f, "three quick hits");
        }
    }
}
