using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Bosses;
using MaxWorlds.Enemies;
using MaxWorlds.Pickups;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1511 - EMP PULSE: resolved stun state per robot after the ring passes, and the drop cycle.</summary>
    public sealed class MV1511EmpPulseTests
    {
        private readonly List<GameObject> _made = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var g in _made) if (g != null) Object.DestroyImmediate(g);
            _made.Clear();
            foreach (var z in Object.FindObjectsByType<MaxWorlds.VFX.ShockZigzagVfx>(FindObjectsSortMode.None))
                Object.DestroyImmediate(z.gameObject);
            foreach (var z in Object.FindObjectsByType<EmpPulseRing>(FindObjectsSortMode.None))
                Object.DestroyImmediate(z.gameObject);
            RobotEnemy.ResetRegistry();
            BoosterState.Clear();
            BoosterState.ResetCycle();
        }

        private RobotEnemy Robot(float x)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            _made.Add(go);
            go.transform.position = new Vector3(x, 0f, 0f);
            var r = go.AddComponent<RobotEnemy>();
            r.Apply(EnemyArchetype.Rusher);
            r.SetAreaIndex(0);   // EditMode never runs Awake; this is how a test robot joins RobotEnemy.All
            return r;
        }

        [Test]
        public void EmpRingStunsRobotsWithin15mNotBeyondNorBosses()
        {
            var bossGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _made.Add(bossGo);
            Object.DestroyImmediate(bossGo.GetComponent<BoxCollider>());
            bossGo.AddComponent<BigBermudaBoss>();
            bossGo.transform.position = new Vector3(5f, 0f, 0f);

            var near = Robot(5f);
            var edge = Robot(14f);
            var far = Robot(16f);

            var ring = EmpPulse.Trigger(Vector3.zero, withScreenFlash: false);
            ring.Advance(0.6f);

            Assert.That(near.IsStunned, Is.True, "5 m robot");
            Assert.That(near.StunTimeRemaining, Is.EqualTo(30f).Within(0.5f));
            Assert.That(edge.IsStunned, Is.True, "14 m robot");
            Assert.That(edge.StunTimeRemaining, Is.EqualTo(30f).Within(0.5f));
            Assert.That(far.IsStunned, Is.False, "16 m robot is out of reach");
            Assert.That(bossGo.GetComponent<RobotEnemy>(), Is.Null, "a boss is not a RobotEnemy, so it can never be stunned");

            // a robot that spawns after the pulse is unaffected
            var late = Robot(2f);
            Assert.That(late.IsStunned, Is.False);

            // the drop cycle alternates the two implemented kinds
            BoosterState.Register(BoosterKind.Overshield);
            BoosterState.Register(BoosterKind.EmpPulse);
            BoosterState.ResetCycle();
            Assert.That(BoosterState.NextDropKind(), Is.EqualTo(BoosterKind.Overshield));
            Assert.That(BoosterState.NextDropKind(), Is.EqualTo(BoosterKind.EmpPulse));
        }
    }
}
