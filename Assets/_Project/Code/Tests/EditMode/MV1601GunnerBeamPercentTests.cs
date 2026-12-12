using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Player;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1601: a Gunner beam held on Max for its full 1.1 s deals 9% of Max's CURRENT max
    /// health per second (49.5 at 500, 74.25 at 750), not the old fixed 18 DPS (~20 per beam).</summary>
    public sealed class MV1601GunnerBeamPercentTests
    {
        private static readonly Vector3 Origin = new Vector3(86421f, 0f, 64297f);

        [TearDown]
        public void TearDown()
        {
            DevTuning.Reset();
            RobotEnemy.ResetRegistry();
            EnemyNavigation.Reset();
            LungeTokenPool.Reset();
        }

        [TestCase(500f, 49.5f, 1f)]
        [TestCase(750f, 74.25f, 1.5f)]
        public void FullBeamOnMax_DealsNinePercentOfMaxHealthPerSecond(float maxHp, float expected, float tol)
        {
            DifficultyDirector.Reset(); EnemyNavigation.Reset(); RobotEnemy.ResetRegistry(); LungeTokenPool.Reset();
            DevTuning.PlayerMaxHealth = maxHp;

            var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.transform.position = new Vector3(Origin.x, -1f, Origin.z);
            ground.transform.localScale = new Vector3(200f, 2f, 200f);

            var maxGo = new GameObject("MV1601 Max", typeof(CharacterController));
            maxGo.tag = "Player";
            maxGo.transform.position = Origin + new Vector3(0f, 0f, 4f);
            var health = maxGo.AddComponent<PlayerHealth>();
            health.Initialize();

            var spawnerGo = new GameObject("MV1601 Spawner");
            spawnerGo.transform.position = Origin;
            var robot = spawnerGo.AddComponent<EnemySpawner>().SpawnExact(EnemyKind.Gunner, 1)[0];
            robot.transform.position = Origin;
            robot.transform.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);
            Physics.SyncTransforms();

            float before = health.Current;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                bool beamSeen = false;
                for (float t = 0f; t < 10f; t += 0.01f)
                {
                    robot.Tick(0.01f);
                    if (robot.Current == RobotEnemy.State.Lunge) beamSeen = true;
                    else if (beamSeen && robot.Current == RobotEnemy.State.Recover) break;
                }
            }
            finally { LogAssert.ignoreFailingMessages = false; }

            float taken = before - health.Current;
            Assert.AreEqual(expected, taken, tol, $"beam damage to Max at {maxHp} max HP");
            Object.DestroyImmediate(ground); Object.DestroyImmediate(maxGo); Object.DestroyImmediate(spawnerGo);
        }
    }
}
