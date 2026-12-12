using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Player;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1538 — the standard (non-marksman) Bolter fires one bolt every 2.25 s (MV-1603; was 3.0 s). ONE test (MV-465 Rule 1), Tier 2
    /// resolved behaviour: a real spawned Bolter is ticked through <see cref="RobotEnemy.Tick"/> with Max
    /// stationary 6 m away, and the <see cref="BolterBolt"/> instances it actually fires are counted over 10 s
    /// from its first shot. Expected 5 (t = 0, 2.25, 4.5, 6.75, 9.0); the base cadence (~1.25 s) fires 8.
    /// </summary>
    public sealed class MV1538BolterCadenceTests
    {
        private static readonly MethodInfo OnEnableMethod =
            typeof(RobotEnemy).GetMethod("OnEnable", BindingFlags.NonPublic | BindingFlags.Instance);

        private const float ExpectedPeriodSeconds = 2.25f;
        private const float Dt = 0.02f;
        private static readonly Vector3 Origin = new Vector3(-74123f, 0f, 56789f);

        [SetUp]
        [TearDown]
        public void Clear()
        {
            EnemyNavigation.Reset();
            RobotEnemy.ResetRegistry();
            CharacterControllerMotion.HasWarnedOversizedMove = true;
        }

        [Test]
        public void StandardBolter_FiresOneBoltEveryTwoPointTwoFiveSeconds_MV1538()
        {
            GameObject groundGo = null, maxGo = null, spawnerGo = null;
            LogAssert.ignoreFailingMessages = true;   // a fired bolt's Destroy is edit-mode-illegal (MV-1105)
            try
            {
                groundGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                groundGo.transform.position = new Vector3(Origin.x, -1f, Origin.z);
                groundGo.transform.localScale = new Vector3(200f, 2f, 200f);
                maxGo = new GameObject("MV1538 Max", typeof(CharacterController)) { tag = "Player" };
                maxGo.AddComponent<PlayerHealth>().Initialize();
                spawnerGo = new GameObject("MV1538 Spawner");
                spawnerGo.transform.position = Origin;
                var spawner = spawnerGo.AddComponent<EnemySpawner>();

                var list = spawner.SpawnExact(EnemyKind.Bolter, 1);
                Assert.AreEqual(1, list.Count, "setup: Bolter spawned");
                RobotEnemy bolter = list[0];
                bolter.Apply(EnemyArchetype.Of(EnemyKind.Bolter));
                bolter.transform.position = Origin + Vector3.up * EnemyArchetype.Of(EnemyKind.Bolter).SpawnHeight;
                OnEnableMethod.Invoke(bolter, null);
                maxGo.transform.position = Origin + new Vector3(6f, 0f, 0f);
                Physics.SyncTransforms();

                // Bolts stranded by earlier tests in the same process (edit mode never runs their Destroy) are not ours.
                var seen = new HashSet<int>();
                foreach (var old in Object.FindObjectsByType<BolterBolt>(FindObjectsSortMode.None))
                    seen.Add(old.GetInstanceID());
                float firstShotAt = -1f;
                int fired = 0;
                int maxSteps = Mathf.RoundToInt(30f / Dt);
                for (int i = 0; i < maxSteps; i++)
                {
                    float t = (i + 1) * Dt;
                    bolter.Tick(Dt);
                    foreach (var b in Object.FindObjectsByType<BolterBolt>(FindObjectsSortMode.None))
                    {
                        if (!seen.Add(b.GetInstanceID())) continue;
                        if (firstShotAt < 0f) firstShotAt = t;
                        if (t - firstShotAt < 10f - 0.5f * Dt) fired++;
                    }
                    if (firstShotAt >= 0f && t - firstShotAt >= 10f) break;
                }
                Assert.GreaterOrEqual(firstShotAt, 0f, "the Bolter fired at least one bolt at Max in range and sight");
                Assert.AreEqual(5, fired, "bolts fired in the 10 s from its first shot at a " + ExpectedPeriodSeconds + " s period (t = 0, 2.25, 4.5, 6.75, 9.0)");
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
                foreach (var b in Object.FindObjectsByType<BolterBolt>(FindObjectsSortMode.None))
                    Object.DestroyImmediate(b.gameObject);
                if (spawnerGo != null) Object.DestroyImmediate(spawnerGo);
                if (maxGo != null) Object.DestroyImmediate(maxGo);
                if (groundGo != null) Object.DestroyImmediate(groundGo);
            }
        }
    }
}
