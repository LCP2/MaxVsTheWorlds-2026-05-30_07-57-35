using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1508 - Lee: "Slow down the rate at which robots get produced in the relay ... by about 30%."
    /// A City relay (<see cref="Replicator.ApplyCityRelaySkin"/>) fed a steady queue must emit 0.70 of the
    /// twins per minute a World 2 replicator does; a World 2 replicator is unchanged; rate 100 restores it.
    /// Tier 2: every assertion reads the spawner's resolved emitted count over simulated time.
    /// </summary>
    public sealed class MV1508RelayRateTests
    {
        private static readonly Vector3 RigOrigin = new Vector3(-71305f, 0f, 62918f);
        private static readonly Vector3 Parking = new Vector3(-71305f, 0f, 90000f);

        private static readonly FieldInfo CcField =
            typeof(RobotEnemy).GetField("_cc", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly MethodInfo OnEnableMethod =
            typeof(RobotEnemy).GetMethod("OnEnable", BindingFlags.NonPublic | BindingFlags.Instance);

        private readonly List<GameObject> _spawned = new List<GameObject>();

        [SetUp]
        public void SetUp()
        {
            RobotEnemy.ResetRegistry();
            EnemySpawner.ResetReplicatorReservations();
            DevTuning.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in _spawned) if (go != null) Object.DestroyImmediate(go);
            _spawned.Clear();
            RobotEnemy.ResetRegistry();
            EnemySpawner.ResetReplicatorReservations();
            DevTuning.Reset();
        }

        private RobotEnemy NewRobot()
        {
            var go = new GameObject("MV1508-robot");
            _spawned.Add(go);
            var cc = go.AddComponent<CharacterController>();
            var e = go.AddComponent<RobotEnemy>();
            CcField.SetValue(e, cc);
            e.Apply(EnemyArchetype.Of(EnemyKind.Rusher));
            OnEnableMethod.Invoke(e, null);
            e.transform.position = Parking;
            return e;
        }

        /// <summary>Twins emitted in 120 simulated seconds with a queue kept at 6 robots.</summary>
        private int TwinsIn120s(bool city, float? ratePercent)
        {
            RobotEnemy.ResetRegistry();
            EnemySpawner.ResetReplicatorReservations();
            DevTuning.Reset();
            DevTuning.GlobalRobotBudget = 500f;
            DevTuning.RelayRatePercent = ratePercent;

            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _spawned.Add(go);
            go.transform.position = RigOrigin;
            var box = go.AddComponent<Replicator>();
            box.Build();
            if (city) box.ApplyCityRelaySkin();
            box.Configure(2);
            // MV-1683 retarget: this measures the cycle RATE, so lift the doubling limit well past 120 s of output.
            box.SetProduction(new MaxWorlds.Arena.DeviceProduction
            {
                replicatorDoublings = new[] { 1000f, 1000f }, relayDoublings = new[] { 1000f, 1000f },
            }, 1, 1);
            var spawner = go.GetComponent<EnemySpawner>();
            int before = spawner.Emitted;

            const float dt = 0.05f;
            for (float t = 0f; t < 120f; t += dt)
            {
                while (box.QueueCount < Replicator.MaxQueueSlots) { NewRobot(); box.TickLure(); }
                // Queued robots sit on their slots; everything else (twins) is parked clear of the out ramp.
                foreach (RobotEnemy r in new List<RobotEnemy>(RobotEnemy.Active))
                    r.transform.position = r.IsAssignedToReplicator ? r.ReplicatorSeekTarget : Parking;
                box.TickConsumption(dt);
            }
            return spawner.Emitted - before;
        }

        [Test]
        public void CityRelayEmits70PercentOfWorld2_World2Unchanged_Rate100Restores()
        {
            LogAssert.ignoreFailingMessages = true; // BuildBody's collider-strip [Error], every Replicator test carries this

            int world2 = TwinsIn120s(city: false, ratePercent: null);
            int world2At100 = TwinsIn120s(city: false, ratePercent: 100f);
            int city100 = TwinsIn120s(city: true, ratePercent: 100f);
            int cityDefault = TwinsIn120s(city: true, ratePercent: null);

            Assert.Greater(world2, 20, "setup failure: the steady queue must actually be producing twins");
            Assert.AreEqual(world2, world2At100, "a World 2 replicator ignores the City relay rate");
            Assert.AreEqual(world2, city100, "City relay at 100% restores today's output");
            Assert.AreEqual(0.70f, cityDefault / (float)city100, 0.04f,
                $"City default must emit 70% of rate-100 output (city={cityDefault}, 100%={city100})");
        }
    }
}
