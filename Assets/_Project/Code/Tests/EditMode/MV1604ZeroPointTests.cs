using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Pickups;
using MaxWorlds.Player;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1604 (the one new test): ZERO POINT's ground-slam core. With <c>e_zp</c> owned and its three
    /// tracks at 0, three robots stand 2 m, 5.9 m and 6.5 m from Max. The ring front is
    /// R * (t - 1.12) / 0.7 (R = 6), so the first two are hit at t = 1.12 + 0.7 * d / 6 (one step
    /// tolerance), lose 25 % of their max health and are stunned for 2.5 s; the 6.5 m robot is untouched.
    /// Max is locked (PlayerController suspended) at t = 0.5 and free at t = 1.2, and a second
    /// <see cref="PlayerAbilities.TryZeroPoint"/> is refused until the 20 s recharge (started at 2.10) ends.
    ///
    /// Fail-first: ZERO POINT does not exist on the base commit, so this fixture does not even compile
    /// there (PlayerAbilities.TryZeroPoint, RobotEnemy.IsZeroPointStunned and the e_zp RIG node are all
    /// new in MV-1604) - see the fix comment for the recorded failure output.
    /// </summary>
    public sealed class MV1604ZeroPointTests
    {
        private const float Dt = 1f / 60f;
        private static readonly BindingFlags NonPublicInstance = BindingFlags.NonPublic | BindingFlags.Instance;

        private GameObject _maxGo;
        private readonly GameObject[] _robotGos = new GameObject[3];

        [SetUp]
        public void SetUp()
        {
            PickupWallet.Reset();   // also resets RigState
            WeaponSystemState.Reset();
            DevTuning.Reset();
            RobotEnemy.ResetRegistry();
        }

        [TearDown]
        public void TearDown()
        {
            if (_maxGo != null) Object.DestroyImmediate(_maxGo);
            foreach (GameObject g in _robotGos) if (g != null) Object.DestroyImmediate(g);
            RobotEnemy.ResetRegistry();
            DevTuning.Reset();
            RigBoard.ResetForTests();
            WeaponSystemState.Reset();
            PickupWallet.Reset();
        }

        private RobotEnemy MakeRobot(int slot, float x)
        {
            _robotGos[slot] = new GameObject("MV1604-Robot" + slot) { transform = { position = new Vector3(x, 0f, 0f) } };
            _robotGos[slot].AddComponent<CharacterController>();
            RobotEnemy robot = _robotGos[slot].AddComponent<RobotEnemy>();
            robot.Apply(EnemyArchetype.Rusher);
            typeof(RobotEnemy).GetMethod("OnEnable", NonPublicInstance).Invoke(robot, null);   // seeds RobotEnemy.Active
            return robot;
        }

        [Test]
        public void SlamRingHitsStunsAndLocksMaxOnTheTicketTimeline()
        {
            WeaponSystemState.ApplyWeaponCoreMorph(WorldCatalog.IndexOf(WorldIds.Reef));
            RigState.UnlockCategory("ENERGY");
            Assert.That(RigState.AcquireCap("e_zp"), Is.True, "e_zp must be grantable on the Reef board");

            _maxGo = new GameObject("MV1604-Max");
            var abilities = _maxGo.AddComponent<PlayerAbilities>();
            typeof(PlayerAbilities).GetMethod("Awake", NonPublicInstance).Invoke(abilities, null);
            PlayerController controller = _maxGo.GetComponent<PlayerController>();
            Assert.That(controller.enabled, Is.True, "precondition: Max is free before the slam");

            RobotEnemy near = MakeRobot(0, 2f);
            RobotEnemy edge = MakeRobot(1, 5.9f);
            RobotEnemy far = MakeRobot(2, 6.5f);
            float nearMax = near.MaxHealth, edgeMax = edge.MaxHealth, farMax = far.MaxHealth;

            Assert.That(abilities.TryZeroPoint(), Is.True, "ready: owned, recharged, alive, idle");
            Assert.That(abilities.TryZeroPoint(), Is.False, "already running");

            float t = 0f, nearHitAt = -1f, edgeHitAt = -1f;
            float nearStun = 0f;
            bool lockedAtHalf = false, freeAtOneTwo = false;
            while (t < 2.2f)
            {
                abilities.Tick(Dt);
                t += Dt;
                if (nearHitAt < 0f && near.HealthCurrent < nearMax)
                {
                    nearHitAt = t;
                    nearStun = near.StunTimeRemaining;
                    Assert.That(near.IsZeroPointStunned, Is.True, "a ZERO POINT stun carries its own flag");
                }
                if (edgeHitAt < 0f && edge.HealthCurrent < edgeMax) edgeHitAt = t;
                if (Mathf.Abs(t - 0.5f) < Dt * 0.5f) lockedAtHalf = !controller.enabled && abilities.ZeroPointLocked;
                if (Mathf.Abs(t - 1.2f) < Dt * 0.5f) freeAtOneTwo = controller.enabled && !abilities.ZeroPointLocked;
            }

            Assert.That(lockedAtHalf, Is.True, "Max cannot move or fire at t = 0.5");
            Assert.That(freeAtOneTwo, Is.True, "Max is free at t = 1.2");
            Assert.That(nearHitAt, Is.EqualTo(1.12f + 0.7f * 2f / 6f).Within(Dt * 1.5f), "2 m robot hit when the front reaches it");
            Assert.That(edgeHitAt, Is.EqualTo(1.12f + 0.7f * 5.9f / 6f).Within(Dt * 1.5f), "5.9 m robot hit when the front reaches it");
            Assert.That(near.HealthCurrent, Is.EqualTo(nearMax * 0.75f).Within(0.01f), "25 % of max health");
            Assert.That(edge.HealthCurrent, Is.EqualTo(edgeMax * 0.75f).Within(0.01f), "25 % of max health");
            Assert.That(nearStun, Is.EqualTo(2.5f).Within(0.01f), "stunned for 2.5 s");
            Assert.That(edge.IsStunned, Is.True);
            Assert.That(far.HealthCurrent, Is.EqualTo(farMax), "the 6.5 m robot is outside R = 6");
            Assert.That(far.IsStunned, Is.False);

            Assert.That(abilities.TryZeroPoint(), Is.False, "recharging after 2.10 s");
            for (float s = 0f; s < 19f; s += Dt) abilities.Tick(Dt);
            Assert.That(abilities.TryZeroPoint(), Is.False, "still recharging before 2.10 + 20 s");
            for (float s = 0f; s < 1.5f; s += Dt) abilities.Tick(Dt);
            Assert.That(abilities.TryZeroPoint(), Is.True, "ready again once the 20 s recharge has run");
        }
    }
}
