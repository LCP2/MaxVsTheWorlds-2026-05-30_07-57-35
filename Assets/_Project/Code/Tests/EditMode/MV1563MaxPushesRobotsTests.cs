using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Player;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1563: Max cannot walk through a robot. Driven into one for 1.0 s at full walk speed he shoves it
    /// ~0.6 m, pays ~3% of his max HP, and never gets closer than the robot's body distance, whether the
    /// robot stands still or is hit-held. A Dreadnought does not move and costs him nothing.
    /// Fail-first: on the base commit PlayerRobotPush does not exist, so Max walks straight through.
    /// </summary>
    public sealed class MV1563MaxPushesRobotsTests
    {
        private static readonly BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
        private const float Dt = 1f / 60f;

        private GameObject _maxGo;
        private CharacterController _maxCc;
        private PlayerHealth _health;
        private readonly System.Collections.Generic.List<GameObject> _robots = new System.Collections.Generic.List<GameObject>();

        [SetUp]
        public void SetUp()
        {
            DevTuning.Reset();
            RobotEnemy.ResetRegistry();
            _maxGo = new GameObject("Max", typeof(CharacterController));
            _maxCc = _maxGo.GetComponent<CharacterController>();
            _health = _maxGo.AddComponent<PlayerHealth>();
            _health.Initialize();
            _maxGo.transform.position = new Vector3(0f, 500f, 0f);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var g in _robots) if (g != null) Object.DestroyImmediate(g);
            _robots.Clear();
            RobotEnemy.ResetRegistry();
            DevTuning.Reset();
            if (_maxGo != null) Object.DestroyImmediate(_maxGo);
        }

        private RobotEnemy NewRobot(EnemyArchetype a, Vector3 pos)
        {
            var go = new GameObject("Robot " + a.Kind);
            _robots.Add(go);
            go.transform.position = pos;
            var cc = go.AddComponent<CharacterController>();
            cc.height = a.ColliderHeight; cc.radius = a.ColliderRadius; cc.center = Vector3.zero;
            var r = go.AddComponent<RobotEnemy>();
            typeof(RobotEnemy).GetField("_cc", NP).SetValue(r, cc);
            Physics.IgnoreCollision(cc, _maxCc);   // as EnemySpawner.LetThePlayerThrough does (YT-74)
            r.Apply(a);
            if (!System.Linq.Enumerable.Contains(RobotEnemy.Active, r)) typeof(RobotEnemy).GetMethod("OnEnable", NP).Invoke(r, null);
            return r;
        }

        /// <summary>Drives Max +Z at walk speed for 1 s, resolving contact each frame; returns his closest approach.</summary>
        private float DriveIntoFor1s(RobotEnemy r)
        {
            float closest = float.MaxValue;
            for (int i = 0; i < 60; i++)
            {
                Vector3 start = _maxGo.transform.position;
                CharacterControllerMotion.SafeMove(_maxCc, Vector3.forward * (2.42f * Dt));
                PlayerRobotPush.Resolve(_maxCc, _health, start, Dt);
                Vector3 d = r.transform.position - _maxGo.transform.position; d.y = 0f;
                closest = Mathf.Min(closest, d.magnitude);
            }
            return closest;
        }

        [TestCase("still")]
        [TestCase("hitHeld")]
        [TestCase("dreadnought")]
        public void MaxDrivenIntoARobot_ShovesItSlowlyAtAHealthCost_NeverOverlaps(string which)
        {
            var a = which == "dreadnought" ? EnemyArchetype.Dreadnought : EnemyArchetype.Bruiser;
            float min = EnemyBodySeparation.MinDistance(a.ColliderRadius, EnemyArchetype.PlayerRadius);
            var r = NewRobot(a, new Vector3(0f, 500f, min + 0.01f));
            if (which == "hitHeld") r.ApplyWeaponHit(Vector3.zero);
            Assert.AreEqual(which == "hitHeld", r.IsHitHeld);
            Vector3 robotStart = r.transform.position;
            float maxHp = _health.Max;

            float closest = DriveIntoFor1s(r);

            float robotMoved = (r.transform.position - robotStart).magnitude;
            float lostPct = (maxHp - _health.Current) / maxHp * 100f;
            Assert.GreaterOrEqual(closest, a.ColliderRadius + EnemyArchetype.PlayerRadius, "Max never overlaps the body");
            if (which == "dreadnought")
            {
                Assert.AreEqual(0f, robotMoved, 1e-3f, "Dreadnought does not move");
                Assert.AreEqual(0f, lostPct, 1e-3f, "pushing a Dreadnought costs nothing");
                return;
            }
            Assert.That(robotMoved, Is.InRange(0.5f, 0.7f), "robot shoved about PushSpeed * 1 s");
            Assert.That(lostPct, Is.InRange(2.5f, 3.5f), "Max pays about 3% of max HP for 1 s of pushing");
        }
    }
}
