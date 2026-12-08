using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Enemies;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1559: the Shoulder Rack never locks a hidden (non-damageable) Grate Lurker.</summary>
    public sealed class MV1559RackIgnoresHiddenLurkerTests
    {
        private const float Dt = 1f / 60f;

        // Same split MV1028ShoulderRackClutterTests documents: EditMode's single-tick test body never
        // pumps the editor loop far enough for AddComponent<RobotEnemy>()'s OnEnable to run
        // synchronously, so NewEnemy must seed RobotEnemy.Active itself.
        private static readonly BindingFlags NonPublicInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly MethodInfo RobotOnEnableMethod =
            typeof(RobotEnemy).GetMethod("OnEnable", NonPublicInstance);

        [SetUp]
        public void SetUp()
        {
            WeaponSystemState.Reset();
            RigState.Reset();
            PickupWallet.Reset();
            PlayerRocket.DestroyAllActive();
            RobotEnemy.ResetRegistry();
            RigBoard.UseWorld(WorldCatalog.IndexOf(WorldIds.Stormdrain));
        }

        [TearDown]
        public void TearDown()
        {
            WeaponSystemState.Reset();
            RigState.Reset();
            PickupWallet.Reset();
            PlayerRocket.DestroyAllActive();
            RobotEnemy.ResetRegistry();
            RigBoard.ResetForTests();
        }

        [Test]
        public void AHiddenLurkerIsNotTargeted_AnEmergedNearerOneIs()
        {
            WeaponSystemState.SecondaryKind = SecondaryKind.ShoulderRack;
            PickupWallet.SetPowerCellSecondary(50);

            var maxGo = new GameObject("Max");
            var rack = maxGo.AddComponent<ShoulderRack>();
            RobotEnemy lurker = NewEnemy(EnemyArchetype.Lurker, new Vector3(0f, 0f, 3f));
            RobotEnemy rusher = NewEnemy(EnemyArchetype.Rusher, new Vector3(0f, 0f, 6f));
            try
            {
                RigState.RestoreSnapshot(new Dictionary<string, int> { { "s_rkt", 1 }, { "s_sal", 1 } },
                    new[] { "SECONDARY" });
                Physics.SyncTransforms();
                Assert.That(lurker.IsDamageable, Is.False, "precondition: a fresh Lurker is submerged");

                Advance(rack, 1.8f);
                Assert.That(PlayerRocket.Active.Count, Is.EqualTo(1));
                Assert.That(PlayerRocket.Active[0].TargetForTests, Is.SameAs(rusher.transform),
                    "Guards MV-1559: a hidden Lurker nearer than an ordinary robot must not be the rocket target");

                PlayerRocket.DestroyAllActive();
                typeof(RobotEnemy).GetField("_lurkerPhase", NonPublicInstance)
                    .SetValue(lurker, LurkerCycle.Phase.Emerged);
                Assert.That(lurker.IsDamageable, Is.True);

                Advance(rack, 1.8f);
                Assert.That(PlayerRocket.Active.Count, Is.GreaterThan(0));
                Assert.That(PlayerRocket.Active[0].TargetForTests, Is.SameAs(lurker.transform),
                    "Guards MV-1559: an emerged Lurker nearer than an ordinary robot is targeted as before");
            }
            finally
            {
                PlayerRocket.DestroyAllActive();
                Object.DestroyImmediate(lurker.gameObject);
                Object.DestroyImmediate(rusher.gameObject);
                Object.DestroyImmediate(maxGo);
            }
        }

        /// <summary>Same overshoot-margin idiom <c>MV694ShoulderRackTests.Advance</c> uses.</summary>
        private static void Advance(ShoulderRack rack, float seconds)
        {
            int steps = Mathf.CeilToInt(seconds / Dt) + 1;
            for (int i = 0; i < steps; i++) rack.Tick(Dt);
        }

        private static RobotEnemy NewEnemy(EnemyArchetype archetype, Vector3 position)
        {
            var go = new GameObject($"Enemy {archetype.Kind}");
            go.transform.position = position;
            go.AddComponent<CharacterController>();
            var e = go.AddComponent<RobotEnemy>();
            e.Apply(archetype);
            RobotOnEnableMethod.Invoke(e, null); // seeds RobotEnemy.Active — see the class doc above
            return e;
        }
    }
}
