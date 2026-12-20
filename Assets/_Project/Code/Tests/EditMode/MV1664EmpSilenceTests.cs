using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;
using MaxWorlds.Pickups;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1664 - EMP PULSE silences every robot and every shed gun in the world for 10 s.</summary>
    public sealed class MV1664EmpSilenceTests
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
            EmpPulse.ResetSilence();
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
            r.SetAreaIndex(0);
            return r;
        }

        private void Advance(float seconds, params RobotEnemy[] robots)
        {
            const float step = 0.1f;
            for (float t = 0f; t < seconds - 1e-4f; t += step)
            {
                EmpPulse.Tick(step);
                foreach (var r in robots) if (r != null) r.Tick(step);
            }
        }

        [Test]
        public void EmpSilencesEveryRobotAndShedGunForTenSecondsThenReleasesThem()
        {
            var near = Robot(5f);
            var far = Robot(40f);
            var shedGo = new GameObject("fitting");
            _made.Add(shedGo);
            var laser = shedGo.AddComponent<ShedFitting>();
            laser.Bind(null, MaxWorlds.Arena.ShedFittingKind.Laser);
            Assert.That(laser.CanFire, Is.True, "armed before the pulse");

            EmpPulse.Trigger(Vector3.zero, withScreenFlash: false);

            Advance(3f, near, far);
            var late = Robot(2f);   // spawns at t = 3 s
            Advance(6.9f, near, far, late);   // t = 9.9 s

            Assert.That(near.IsEmpStunned, Is.True, "5 m robot at 9.9 s");
            Assert.That(far.IsEmpStunned, Is.True, "40 m robot at 9.9 s");
            Assert.That(late.IsEmpStunned, Is.True, "robot spawned at 3 s at 9.9 s");
            Assert.That(laser.CanFire, Is.False, "Laser fitting at 9.9 s");

            Advance(0.2f, near, far, late);   // t = 10.1 s
            Assert.That(near.IsEmpStunned || far.IsEmpStunned || late.IsEmpStunned, Is.False, "all robots act again at 10.1 s");
            Assert.That(laser.CanFire, Is.True, "Laser fitting fires again at 10.1 s");
        }
    }
}
