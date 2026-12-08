using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.VFX;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1542 — a Blinker's teleport wind-up shows a landing warning at its destination. ONE test
    /// (MV-465 Rule 1), Tier 2 (resolved positions / active state), driven through the real
    /// <see cref="RobotEnemy.Tick"/>. On the base commit <c>RobotEnemy.LandingWarning</c> does not exist.
    /// </summary>
    public sealed class MV1542BlinkerLandingWarningTests
    {
        private sealed class StubMax : MonoBehaviour, IDamageable
        {
            public bool IsAlive => true;
            public Team Team => Team.Player;
            public void TakeDamage(in DamageInfo info) { }
        }

        private static readonly MethodInfo OnEnableMethod =
            typeof(RobotEnemy).GetMethod("OnEnable", BindingFlags.NonPublic | BindingFlags.Instance);

        private const float Dt = 0.02f;
        private static readonly Vector3 Origin = new Vector3(-74123f, 0f, 56789f);

        [SetUp]
        public void SetUp()
        {
            EnemyNavigation.Reset();
            RobotEnemy.ResetRegistry();
            BlinkerLandingWarning.ResetPool();
            CharacterControllerMotion.HasWarnedOversizedMove = true;
        }

        [TearDown]
        public void TearDown()
        {
            EnemyNavigation.Reset();
            RobotEnemy.ResetRegistry();
            BlinkerLandingWarning.ResetPool();
        }

        private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        private static RobotEnemy PlaceAwake(EnemySpawner sp, Vector3 offset)
        {
            RobotEnemy r = sp.SpawnExact(EnemyKind.Blinker, 1)[0];
            r.transform.position = Origin + offset + Vector3.up * EnemyArchetype.Of(EnemyKind.Blinker).SpawnHeight;
            OnEnableMethod.Invoke(r, null);
            r.SetSquad("s2", false, false);
            r.BeginDormant(true);
            Physics.SyncTransforms();
            r.TakeDamage(new DamageInfo(1f, r.transform.position, Vector3.right, Team.Player));
            return r;
        }

        private static bool TickIntoTeleport(RobotEnemy r)
        {
            for (int i = 0; i < 2000; i++)
            {
                r.Tick(Dt);
                if (r.Current == RobotEnemy.State.Teleport) return true;
            }
            return false;
        }

        [Test]
        public void BlinkerWindup_ShowsWarningAtTheLandingPoint_UntilItLands_AndDropsOnDeath()
        {
            GameObject groundGo = null, maxGo = null, spawnerGo = null;
            try
            {
                groundGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                groundGo.transform.position = new Vector3(Origin.x, -1f, Origin.z);
                groundGo.transform.localScale = new Vector3(200f, 2f, 200f);
                maxGo = new GameObject("MV1542 Max") { tag = "Player" };
                maxGo.AddComponent<StubMax>();
                maxGo.transform.position = Origin + new Vector3(6f, 0f, 0f);
                spawnerGo = new GameObject("MV1542 Spawner");
                spawnerGo.transform.position = Origin;
                var sp = spawnerGo.AddComponent<EnemySpawner>();

                RobotEnemy blinker = PlaceAwake(sp, new Vector3(-8f, 0f, 20f));
                Assert.IsTrue(TickIntoTeleport(blinker), "the blinker winds up a teleport");

                // Wind-up start.
                Assert.IsNotNull(blinker.LandingWarning, "warning active at wind-up start");
                Vector3 point = blinker.LandingWarning.Point;

                // Half the wind-up (0.5 s default => 0.25 s).
                for (int i = 0; i < 12; i++) blinker.Tick(Dt);
                Assert.AreEqual(RobotEnemy.State.Teleport, blinker.Current, "still winding up at half");
                Assert.IsNotNull(blinker.LandingWarning, "warning active at half the wind-up");
                Assert.Less(Flat(blinker.LandingWarning.Point, point), 0.01f, "the warning does not drift");

                // Jump.
                for (int i = 0; i < 200 && blinker.Current == RobotEnemy.State.Teleport; i++) blinker.Tick(Dt);
                Assert.AreNotEqual(RobotEnemy.State.Teleport, blinker.Current, "the blinker jumped");
                Assert.Less(Flat(blinker.transform.position, point), 0.1f, "it lands within 0.1 m of the warning");
                Assert.IsNull(blinker.LandingWarning, "warning gone on the frame after the jump");

                // A second Blinker killed mid-wind-up loses its ring.
                RobotEnemy victim = PlaceAwake(sp, new Vector3(-30f, 0f, 20f));
                Assert.IsTrue(TickIntoTeleport(victim), "the second blinker winds up");
                Assert.IsNotNull(victim.LandingWarning, "second warning active");
                victim.TakeDamage(new DamageInfo(99999f, victim.transform.position, Vector3.right, Team.Player));
                victim.Tick(Dt);
                Assert.IsNull(victim.LandingWarning, "killing the blinker mid-wind-up deactivates the ring");
            }
            finally
            {
                if (spawnerGo != null) Object.DestroyImmediate(spawnerGo);
                if (maxGo != null) Object.DestroyImmediate(maxGo);
                if (groundGo != null) Object.DestroyImmediate(groundGo);
            }
        }
    }
}
