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
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1494 - ONE test (MV-465 Rule 1), Tier 2 resolved values. Builds the real City (walls, cover and
    /// relays through MapRuntime.Build), then for each of a1-a18: (1) pushes a robot hard at each of the
    /// four outer walls with the real WeaponPush.ApplyRadial rocket push for 10 simulated seconds, and
    /// (2) lures robots to the area's relay and runs the relay queue for 10 simulated seconds, asserting
    /// every queue slot and every live robot stays inside the area's own rectangle (inner wall face minus
    /// 0.25 m). Fails on the base commit 6a3fe09: a16_rep2 queue slots 4 and 5 are outside the area.
    /// </summary>
    public sealed class MV1494RobotsStayInAreaTests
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
        private const float Slack = 0.25f;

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
            var go = new GameObject("MV1494-robot");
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

        private static bool Inside(MapZone z, float wall, Vector3 p) =>
            p.x >= z.XMin + wall * 0.5f - Slack && p.x <= z.XMax - wall * 0.5f + Slack
            && p.z >= z.ZMin + wall * 0.5f - Slack && p.z <= z.ZMax - wall * 0.5f + Slack;

        private static bool OnCover(Vector3 p) =>
            Physics.CheckSphere(new Vector3(p.x, 0.6f, p.z), 0.7f, CoverLayer.Mask, QueryTriggerInteraction.Ignore);

        [Test]
        public void CityRobots_PushedAtEveryOuterWall_AndQueuedAtTheRelay_NeverEndOutsideTheirArea()
        {
            WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsNotNull(city, "city_config must load");
            Assert.IsTrue(WorldMapLoader.TryLoad(city, out MapData map, out string why), why);

            _host = new GameObject("MV1494 Host");
            MapBuild built = MapRuntime.Build(map, _host.transform);
            NavMap.SetValue(null, map);
            NavLooked.SetValue(null, true);
            Physics.SyncTransforms();

            // WorldRunner stamps each relay with its area; MapRuntime.Build alone does not.
            foreach (Replicator rep in built.Replicators)
            {
                MapZone rz = map.ZoneAt(rep.transform.position.x, rep.transform.position.z);
                if (rz != null && rz.level == 0) rep.SetAreaIndex(rz.AreaIndex);
            }

            float wall = map.wallThickness;
            var failures = new StringBuilder();
            int checkedAreas = 0, relaysTested = 0, pushed = 0; float maxOut = 0f;

            for (int area = 1; area <= 18; area++)
            {
                MapZone z = map.Zone("area" + area);
                if (z == null || z.level > 0) continue;
                checkedAreas++;

                // ---- (1) the real rocket radial push, hard, at each of the four outer walls ----
                Vector3[] outward = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
                foreach (Vector3 dir in outward)
                {
                    Vector3 edge = new Vector3(z.x, 0f, z.z) + new Vector3(dir.x * z.width * 0.5f, 0f, dir.z * z.depth * 0.5f);
                    Vector3 along = new Vector3(-dir.z, 0f, dir.x);
                    RobotEnemy r = null;
                    for (int k = 0; k < 40 && r == null; k++)
                    {
                        float off = ((k % 2 == 0) ? 1 : -1) * (k / 2) * 0.9f;
                        Vector3 p = edge - dir * 1.6f + along * off;
                        p.y = 0.1f;
                        if (!Inside(z, wall, p) || OnCover(p)) continue;
                        r = NewRobot(p, area);
                    }
                    if (r == null) continue;
                    for (int i = 0; i < 500; i++)
                    {
                        if (!r.IsAlive) break;
                        WeaponPush.ApplyRadial(r, r.transform.position, r.transform.position - dir * 2f, WeaponPush.RocketHitsPerSecond);
                        r.Tick(Dt);
                    }
                    pushed++; maxOut = Mathf.Max(maxOut, Vector3.Dot(r.transform.position - edge, dir) );
                    if (r.IsAlive && !Inside(z, wall, r.transform.position))
                        failures.AppendLine($"a{area}: pushed toward {dir} ended at {r.transform.position}");
                    Object.DestroyImmediate(r.gameObject);
                }

                // ---- (2) the area's relay queue, real slot placement ----
                foreach (Replicator relay in built.Replicators)
                {
                    if (relay == null || relay.AreaIndex != area) continue;
                    relaysTested++;
                    for (int s = 0; s < Replicator.MaxQueueSlots; s++)
                    {
                        Vector3 sp = relay.QueueSlotPosition(s);
                        if (!Inside(z, wall, sp))
                            failures.AppendLine($"a{area}: relay {relay.name} queue slot {s} at {sp} is outside the area");
                    }

                    var robots = new List<RobotEnemy>();
                    for (int n = 0; n < 8; n++)
                    {
                        float ang = n * 0.785f;
                        Vector3 p = relay.transform.position + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * 4f;
                        p.y = 0.1f;
                        if (!Inside(z, wall, p) || OnCover(p)) continue;
                        robots.Add(NewRobot(p, area));
                    }
                    relay.OnAreaEntered(area);
                    for (int i = 0; i < 500; i++)
                    {
                        foreach (RobotEnemy r in robots) if (r != null && r.IsAlive) r.Tick(Dt);
                        relay.TickConsumption(Dt);
                    }
                    foreach (RobotEnemy r in robots)
                        if (r != null && r.IsAlive && !Inside(z, wall, r.transform.position))
                            failures.AppendLine($"a{area}: queued robot ended at {r.transform.position} (relay {relay.name}, state {r.Current})");
                    foreach (RobotEnemy r in robots) if (r != null) Object.DestroyImmediate(r.gameObject);
                    relay.OnAreaEntered(99);
                }
            }

            Assert.Greater(checkedAreas, 10, "the City must expose its areas");
            Assert.IsTrue(failures.Length == 0, $"robots outside their area (areas {checkedAreas}, pushes {pushed}, relays {relaysTested}): {failures}");
        }
    }
}
