using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;
using MaxWorlds.Player;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1501 - ONE test (MV-465 Rule 1), Tier 2 resolved values. Builds the real City, puts 6 robots behind
    /// the solid bus row north of a2_rep1, lures them to the relay and hits them with rockets toward that
    /// cover for 20 simulated seconds. Asserts from resolved state: (1) no robot's position ever lies inside
    /// a solid or destructible cover piece (collider radius minus 0.05 m), (2) at least one robot reaches the
    /// relay by walking around the cover, (3) a robot on one side of a low (&lt; 1 m, indestructible) planter
    /// walks straight through it when chasing Max.
    /// </summary>
    public sealed class MV1501RobotProofCoverTests
    {
        private static readonly MethodInfo OnEnableMethod =
            typeof(RobotEnemy).GetMethod("OnEnable", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo CcField =
            typeof(RobotEnemy).GetField("_cc", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo NavMap =
            typeof(EnemyNavigation).GetField("_map", BindingFlags.NonPublic | BindingFlags.Static);
        private static readonly FieldInfo NavLooked =
            typeof(EnemyNavigation).GetField("_looked", BindingFlags.NonPublic | BindingFlags.Static);

        private const float Dt = 0.02f;

        private GameObject _host;
        private readonly List<GameObject> _spawned = new List<GameObject>();
        private Camera[] _suppressed;

        [SetUp]
        public void SetUp()
        {
            LogAssert.ignoreFailingMessages = true;
            DevTuning.Reset();
            EnemyNavigation.Reset();
            RobotEnemy.ResetRegistry();
            EnemySpawner.ResetReplicatorReservations();
            FactoryExitZones.ResetForTests();
            DifficultyDirector.Reset();
            CharacterControllerMotion.HasWarnedOversizedMove = true;
            _suppressed = CameraTestUtil.SuppressAmbientMainCameras();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in _spawned) if (go != null) Object.DestroyImmediate(go);
            _spawned.Clear();
            if (_host != null) Object.DestroyImmediate(_host);
            CameraTestUtil.RestoreAmbientMainCameras(_suppressed);
            RobotEnemy.ResetRegistry();
            EnemySpawner.ResetReplicatorReservations();
            FactoryExitZones.ResetForTests();
            EnemyNavigation.Reset();
            DifficultyDirector.Reset();
            DevTuning.Reset();
        }

        private RobotEnemy NewRobot(Vector3 position, int area)
        {
            var go = new GameObject("MV1501-robot");
            _spawned.Add(go);
            go.transform.position = position;
            var cc = go.AddComponent<CharacterController>();
            var e = go.AddComponent<RobotEnemy>();
            CcField.SetValue(e, cc);
            e.Apply(EnemyArchetype.Rusher);
            OnEnableMethod.Invoke(e, null);
            e.transform.position = position;
            e.SetAreaIndex(area);
            Physics.SyncTransforms();
            return e;
        }

        /// <summary>Ticket rule, read off the built piece: a low prop is solid, indestructible and under 1 m.</summary>
        private static bool IsLowProp(CoverPiece p) =>
            p.Cover.Kind == CoverKind.Solid && p.Cover.Dressing != CoverDressing.Hedge && p.Cover.Dressing != CoverDressing.Pipe
            && p.Body.GetComponent<DestructibleCover>() == null && p.Cover.Size.y < 1f;

        private static CoverPiece Piece(MapBuild built, string id)
        {
            foreach (CoverPiece p in built.Cover) if (p.Body != null && p.Body.name == id) return p;
            Assert.Fail($"cover piece {id} not found");
            return default;
        }

        [Test]
        public void CityRobots_NeverPassRobotProofCover_RelayWalksAroundIt_AndLowPropsStayPassable()
        {
            WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsNotNull(city, "city_config must load");
            Assert.IsTrue(WorldMapLoader.TryLoad(city, out MapData map, out string why), why);

            _host = new GameObject("MV1501 Host");
            MapBuild built = MapRuntime.Build(map, _host.transform);
            NavMap.SetValue(null, map);
            NavLooked.SetValue(null, true);
            Physics.SyncTransforms();

            Replicator relay = null;
            foreach (Replicator rep in built.Replicators)
            {
                MapZone rz = map.ZoneAt(rep.transform.position.x, rep.transform.position.z);
                if (rz != null && rz.level == 0) rep.SetAreaIndex(rz.AreaIndex);
                if (rep.name == "a2_rep1") relay = rep;
            }
            Assert.IsNotNull(relay, "a2_rep1 must exist in the City");
            relay.Build();   // Awake does not run on AddComponent outside Play mode: gives the relay its health, so it can lure
            relay.Configure(6);
            relay.GetComponent<EnemySpawner>().ConfigureWorldConfig(city);

            // Robot-proof pieces, from authored data: everything that is not a low prop.
            var proof = new List<Collider>();
            foreach (CoverPiece p in built.Cover)
            {
                Collider c = p.Body != null ? p.Body.GetComponent<Collider>() : null;
                if (c != null && !IsLowProp(p)) proof.Add(c);
            }

            // ---- the bus row north of the relay: a2_k13, a2_k14, a2_car1 ----
            Bounds row = Piece(built, "a2_k13").Body.GetComponent<Collider>().bounds;
            row.Encapsulate(Piece(built, "a2_k14").Body.GetComponent<Collider>().bounds);
            row.Encapsulate(Piece(built, "a2_car1").Body.GetComponent<Collider>().bounds);
            Assert.Greater(row.center.z, relay.transform.position.z, "the bus row must lie north of a2_rep1");

            var robots = new List<RobotEnemy>();
            // North of the east end of the row (a2_car1): the way to the relay is round the open east end.
            for (int i = 0; i < 6; i++)
                robots.Add(NewRobot(new Vector3(row.max.x + (i % 3) * 1.2f, 0.1f, row.max.z + 1.8f + (i / 3) * 1.6f), 2));

            relay.OnAreaEntered(2);

            var failures = new StringBuilder();
            int violations = 0;
            bool reached = false;
            for (int i = 0; i < 1000; i++)   // 20 simulated seconds
            {
                if (i % 25 == 0 && i < 400)   // a rocket blast every 0.5 s for the first 8 s, centred north of each robot: pushes it south, into the row
                    foreach (RobotEnemy r in robots)
                        if (r != null && r.IsAlive)
                            WeaponPush.ApplyRadial(r, r.transform.position, r.transform.position + Vector3.forward * 2f, WeaponPush.RocketHitsPerSecond);

                foreach (RobotEnemy r in robots) if (r != null && r.IsAlive) r.Tick(Dt);
                relay.TickConsumption(Dt);
                Physics.SyncTransforms();

                foreach (RobotEnemy r in robots)
                {
                    if (r == null || !r.IsAlive) { reached = true; continue; }
                    if (r.IsBeingDrawnIn) { reached = true; continue; }
                    Vector3 flat = r.transform.position - relay.QueueSlotPosition(0); flat.y = 0f;
                    if (flat.magnitude <= Replicator.ArriveTolerance) reached = true;

                    var cc = (CharacterController)CcField.GetValue(r);
                    float limit = cc.radius - 0.05f;
                    Vector3 p = r.transform.position;
                    foreach (Collider c in proof)
                    {
                        if (c == null || !c.enabled) continue;
                        Vector3 closest = c.ClosestPoint(new Vector3(p.x, c.bounds.center.y, p.z));
                        closest.y = p.y;
                        if ((closest - p).magnitude < limit)
                        {
                            violations++;
                            if (violations <= 6)
                                failures.AppendLine($"t={i * Dt:F2}s robot at ({p.x:F2}, {p.z:F2}) state {r.Current} is inside {c.name} (limit {limit:F2})");
                            break;
                        }
                    }
                }
            }
            Assert.AreEqual(0, violations, $"robots inside robot-proof cover, {violations} robot-ticks: {failures}");
            var diag = new StringBuilder();
            foreach (RobotEnemy r in robots)
                diag.Append(r == null || !r.IsAlive ? "[gone] " : $"[{r.Current} ({r.transform.position.x:F1},{r.transform.position.z:F1}) tgt ({r.ReplicatorSeekTarget.x:F1},{r.ReplicatorSeekTarget.z:F1})] ");
            Assert.IsTrue(reached, $"at least one robot must reach the relay by walking around the cover; relay {relay.transform.position} alive? {relay.IsAlive} capHeld {relay.IntakeHeldByAliveCap} queue {relay.QueueCount} alive {relay.AliveInArea()}; row {row}; robots {diag}");

            foreach (RobotEnemy r in robots) if (r != null) Object.DestroyImmediate(r.gameObject);
            relay.OnAreaEntered(99);

            // ---- a low (c) planter does not block a chasing robot ----
            CoverPiece planter = Piece(built, "a2_k7");
            Assert.IsTrue(IsLowProp(planter), "a2_k7 (planterBox, 0.6 m) must be a low prop");
            Bounds pb = planter.Body.GetComponent<Collider>().bounds;

            var maxGo = new GameObject("MV1501 Max", typeof(CharacterController)) { tag = "Player" };
            _spawned.Add(maxGo);
            maxGo.AddComponent<PlayerHealth>().Initialize();
            maxGo.transform.position = new Vector3(pb.max.x + 3.5f, 0.1f, pb.center.z);

            RobotEnemy chaser = NewRobot(new Vector3(pb.min.x - 1.2f, 0.1f, pb.center.z), 2);
            float maxDeviation = 0f;
            bool crossed = false;
            for (int i = 0; i < 300 && !crossed; i++)   // 6 s
            {
                chaser.Tick(Dt);
                Physics.SyncTransforms();
                maxDeviation = Mathf.Max(maxDeviation, Mathf.Abs(chaser.transform.position.z - pb.center.z));
                crossed = chaser.transform.position.x > pb.max.x + 0.3f;
            }
            Assert.IsTrue(crossed, $"a robot chasing Max must walk through a low planter (ended at {chaser.transform.position})");
            Assert.Less(maxDeviation, pb.extents.z, $"it must walk straight through, not around (deviated {maxDeviation:F2} m, planter half-depth {pb.extents.z:F2} m)");
        }
    }
}
