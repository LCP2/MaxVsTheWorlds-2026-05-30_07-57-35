using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;
using MaxWorlds.Player;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1669: a canister blast takes a SHARE of Max's max health (50% to 2 m, linear to 25% at 4 m, 0
    /// beyond) and the radius is 4 m. Robots keep 120 -> 60 (x the canister's robot multiplier). Tier 2:
    /// every assertion reads Max's own <see cref="PlayerHealth.Current"/> / a robot's own
    /// <see cref="RobotEnemy.HealthCurrent"/> after a real fuse + blast sweep. Max (600 max health, no
    /// Force Field) is rebuilt for each distance because the cases sum past his health.
    /// </summary>
    public sealed class MV1669CanisterBlastMaxShareTests
    {
        private static readonly Vector3 Origin = new Vector3(74219f, 0f, 61853f);

        private static readonly MethodInfo RobotOnEnable =
            typeof(RobotEnemy).GetMethod("OnEnable", BindingFlags.NonPublic | BindingFlags.Instance);

        private readonly List<GameObject> _spawned = new List<GameObject>();
        private Camera[] _suppressedAmbientCameras;

        [SetUp]
        public void SetUp()
        {
            LogAssert.ignoreFailingMessages = true;
            DevTuning.Reset();
            EnemyNavigation.Reset();
            RobotEnemy.ResetRegistry();
            Canister.ResetRegistry();
            _suppressedAmbientCameras = CameraTestUtil.SuppressAmbientMainCameras();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in _spawned) if (go != null) Object.DestroyImmediate(go);
            _spawned.Clear();
            CameraTestUtil.RestoreAmbientMainCameras(_suppressedAmbientCameras);
            Canister.ResetRegistry();
            RobotEnemy.ResetRegistry();
            EnemyNavigation.Reset();
            DevTuning.Reset();
        }

        private RobotEnemy SpawnHeavy(Vector3 offset)
        {
            var go = new GameObject("Heavy");
            _spawned.Add(go);
            var robot = go.AddComponent<RobotEnemy>();
            robot.Apply(EnemyArchetype.Heavy);
            RobotOnEnable.Invoke(robot, null);
            go.transform.position = Origin + offset;
            return robot;
        }

        /// <summary>Detonates a fresh canister with Max <paramref name="maxDistance"/> m away (and two
        /// Heavies at 1.5 m and 4.1 m); returns the damage Max took and the two Heavies' damage.</summary>
        private (float max, float near, float far) Blast(float maxDistance)
        {
            DevTuning.PlayerMaxHealth = 600f;
            var canisterGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            _spawned.Add(canisterGo);
            canisterGo.transform.position = Origin;
            var canister = canisterGo.AddComponent<Canister>();
            canister.Build();
            canister.SetRobotDamageMultiplier(1.5f);

            var playerGo = new GameObject("Player-MV1669", typeof(CharacterController)) { tag = "Player" };
            _spawned.Add(playerGo);
            typeof(PlayerController).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(playerGo.AddComponent<PlayerController>(), null);
            var max = playerGo.AddComponent<PlayerHealth>();
            max.Initialize();
            playerGo.transform.position = Origin + new Vector3(0f, 0f, -maxDistance);

            RobotEnemy near = SpawnHeavy(new Vector3(1.5f, 0f, 0f));
            RobotEnemy far = SpawnHeavy(new Vector3(-4.1f, 0f, 0f));
            float maxBefore = max.Current, nearBefore = near.HealthCurrent, farBefore = far.HealthCurrent;

            canister.TakeDamage(new DamageInfo(80f, Origin, Vector3.down, Team.Player));
            for (int i = 0; i < 20; i++) canister.Tick(0.1f);

            float result = maxBefore - max.Current;
            (float, float, float) r = (result, nearBefore - near.HealthCurrent, farBefore - far.HealthCurrent);
            foreach (GameObject go in _spawned) if (go != null) Object.DestroyImmediate(go);
            _spawned.Clear();
            Canister.ResetRegistry();
            RobotEnemy.ResetRegistry();
            return r;
        }

        [Test]
        public void CanisterBlast_TakesAShareOfMaxsMaxHealthWithin4m_AndRobotsKeepTheirOwnFormula()
        {
            var at15 = Blast(1.5f);
            Assert.AreEqual(300f, at15.max, 0.5f, "Max at 1.5 m: 50% of 600");
            Assert.AreEqual(180f, at15.near, 0.5f, "Heavy at 1.5 m: 120 x the 1.5 robot multiplier");
            Assert.AreEqual(0f, at15.far, 0.001f, "Heavy at 4.1 m is outside the 4 m blast");

            Assert.AreEqual(225f, Blast(3f).max, 2f, "Max at 3 m: 37.5% of 600");
            Assert.AreEqual(150f, Blast(3.99f).max, 2f, "Max at 3.99 m: 25% of 600");
            Assert.AreEqual(0f, Blast(4.1f).max, 0.001f, "Max at 4.1 m: outside the blast");
        }
    }
}
