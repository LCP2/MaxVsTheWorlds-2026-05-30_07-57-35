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
    /// MV-1504 — the Bolter never retreats. ONE test (MV-465 Rule 1), Tier 2 resolved state, driven through the
    /// real spawner and <see cref="RobotEnemy.Tick"/>: a City (marksman) Bolter with Max at 12 m, walked straight
    /// in to 1.5 m over 4 s, never moves away from him, starts an aim cycle, and follows when Max is moved to
    /// 1.5x its 13 m firing range. Fails on the base commit (it backs off inside 9 m).
    /// </summary>
    public sealed class MV1504BolterNoRetreatTests
    {
        private static readonly MethodInfo OnEnableMethod =
            typeof(RobotEnemy).GetMethod("OnEnable", BindingFlags.NonPublic | BindingFlags.Instance);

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
        public void Bolter_NeverBacksAway_AsMaxWalksIn_AndFollowsWhenHeIsOutOfRange_MV1504()
        {
            GameObject groundGo = null, maxGo = null, spawnerGo = null;
            RobotEnemy bolter = null;
            LogAssert.ignoreFailingMessages = true;   // a fired bolt's Destroy is edit-mode-illegal (MV-1105)
            try
            {
                WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
                Assert.IsNotNull(city, "city_config.json failed to load");

                groundGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                groundGo.transform.position = new Vector3(Origin.x, -1f, Origin.z);
                groundGo.transform.localScale = new Vector3(200f, 2f, 200f);
                maxGo = new GameObject("MV1504 Max", typeof(CharacterController)) { tag = "Player" };
                maxGo.AddComponent<PlayerHealth>().Initialize();
                spawnerGo = new GameObject("MV1504 Spawner");
                spawnerGo.transform.position = Origin;
                var spawner = spawnerGo.AddComponent<EnemySpawner>();

                var list = spawner.SpawnExact(EnemyKind.Bolter, 1);
                Assert.AreEqual(1, list.Count, "setup: Bolter spawned");
                bolter = list[0];
                bolter.Apply(EnemyArchetype.For(EnemyKind.Bolter, city));
                bolter.transform.position = Origin + Vector3.up * EnemyArchetype.Of(EnemyKind.Bolter).SpawnHeight;
                OnEnableMethod.Invoke(bolter, null);
                maxGo.transform.position = Origin + new Vector3(12f, 0f, 0f);
                Physics.SyncTransforms();

                Vector3 start = bolter.transform.position; start.y = 0f;
                float maxAway = 0f;
                bool aimed = false;
                int steps = Mathf.RoundToInt(4f / Dt);
                for (int i = 0; i < steps; i++)
                {
                    float x = Mathf.Lerp(12f, 1.5f, (i + 1f) / steps);
                    maxGo.transform.position = Origin + new Vector3(x, 0f, 0f);
                    Physics.SyncTransforms();
                    bolter.Tick(Dt);
                    Vector3 p = bolter.transform.position; p.y = 0f;
                    maxAway = Mathf.Max(maxAway, -(p.x - start.x));   // Max is on +x: away is -x
                    aimed |= bolter.Rifle != null && bolter.Rifle.IsAiming;
                }
                Assert.Less(maxAway, 0.2f, "the Bolter never moves away from Max as he walks in");
                Assert.IsTrue(aimed, "it starts at least one aim/fire cycle while Max approaches");

                Vector3 before = bolter.transform.position; before.y = 0f;
                maxGo.transform.position = Origin + new Vector3(before.x - Origin.x + 19.5f, 0f, 0f);
                Physics.SyncTransforms();
                for (int i = 0; i < Mathf.RoundToInt(1f / Dt); i++) bolter.Tick(Dt);
                Vector3 after = bolter.transform.position; after.y = 0f;
                Assert.Greater(after.x - before.x, 0.1f, "Max at 1.5x range: the Bolter moves toward him within 1 s");
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
                bolter?.Rifle?.Dispose();
                if (spawnerGo != null) Object.DestroyImmediate(spawnerGo);
                if (maxGo != null) Object.DestroyImmediate(maxGo);
                if (groundGo != null) Object.DestroyImmediate(groundGo);
            }
        }
    }
}
