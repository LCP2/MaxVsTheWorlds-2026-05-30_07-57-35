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
    /// MV-1502 - ONE test (MV-465 Rule 1), Tier 2 resolved values. A 6 x 6 m pen of four authored
    /// <c>"dressing": "railing"</c> runs (no coverKind) with a Gunner inside and Max outside. Asserts: the
    /// piece loads SeeThrough, the railing is absent from CoverLayer.Mask, the Gunner never leaves the pen in
    /// 10 s of chasing Max (and being shoved at the rail), the Gunner's beam damages Max through the rail, and
    /// Max's primary-shot sight test (the one WaterBlaster uses) reaches the Gunner.
    /// </summary>
    public sealed class MV1502RailingCoverTests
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
            FactoryExitZones.ResetForTests();
            EnemyNavigation.Reset();
            DifficultyDirector.Reset();
            DevTuning.Reset();
        }

        private static MapEntity Rail(string id, float x, float z, float w, float d) => new MapEntity
        {
            id = id, kind = "cover", x = x, z = z, width = w, height = 1.1f, depth = d,
            shape = "box", dressing = "railing", hp = 0f,
        };

        [Test]
        public void RailingPen_TrapsTheGunner_ButShotsAndSightGoThrough()
        {
            var map = new MapData
            {
                zones = new[] { new MapZone { id = "area1", x = 0f, z = 0f, width = 40f, depth = 40f } },
                entities = new[]
                {
                    Rail("r_n", 0f, 3f, 6.2f, 0.2f), Rail("r_s", 0f, -3f, 6.2f, 0.2f),
                    Rail("r_e", 3f, 0f, 0.2f, 6.2f), Rail("r_w", -3f, 0f, 0.2f, 6.2f),
                },
            };

            _host = new GameObject("MV1502 Host");
            MapBuild built = MapRuntime.Build(map, _host.transform);
            NavMap.SetValue(null, map);
            NavLooked.SetValue(null, true);
            Physics.SyncTransforms();

            // ---- authored "railing" with no coverKind loads see-through, and is off the Cover layer ----
            Assert.AreEqual(4, built.Cover.Count, "the four railing runs must build");
            foreach (CoverPiece p in built.Cover)
            {
                Assert.AreEqual(CoverKind.SeeThrough, p.Cover.Kind, $"{p.Cover.Name}: railing without coverKind must load SeeThrough");
                Assert.AreEqual(0, CoverLayer.Mask & (1 << p.Body.layer), $"{p.Cover.Name} must be absent from CoverLayer.Mask");
                Assert.IsTrue(p.Body.GetComponent<Collider>().enabled, $"{p.Cover.Name} must still block bodies");
            }

            // ---- Max outside the pen, a Gunner inside ----
            var maxGo = new GameObject("MV1502 Max", typeof(CharacterController)) { tag = "Player" };
            _spawned.Add(maxGo);
            var health = maxGo.AddComponent<PlayerHealth>();
            health.Initialize();
            maxGo.transform.position = new Vector3(0f, 1.0f, 8f);

            var gGo = new GameObject("MV1502 Gunner");
            _spawned.Add(gGo);
            gGo.transform.position = new Vector3(0f, 0.1f, 0.5f);
            var cc = gGo.AddComponent<CharacterController>();
            var gunner = gGo.AddComponent<RobotEnemy>();
            CcField.SetValue(gunner, cc);
            gunner.Apply(EnemyArchetype.Gunner);
            OnEnableMethod.Invoke(gunner, null);
            gunner.transform.position = new Vector3(0f, 0.1f, 0.5f);
            gunner.SetAreaIndex(1);
            Physics.SyncTransforms();

            // Sight both ways, from the same primitive Max's blaster (WaterBlaster) and every robot shot use.
            Vector3 maxPos = maxGo.transform.position;
            Assert.IsTrue(LineOfSight.Clear(maxPos, gunner.transform.position, gunner.transform),
                "Max's primary shot must reach the Gunner through the railing");
            Assert.IsFalse(Physics.Raycast(maxPos, (gunner.transform.position - maxPos).normalized,
                Vector3.Distance(maxPos, gunner.transform.position), CoverLayer.Mask, QueryTriggerInteraction.Ignore),
                "a ray from Max to the Gunner must not hit anything on the cover layer");

            // ---- 10 simulated seconds: the Gunner chases Max, and is shoved at the north rail ----
            float startHealth = health.Current;
            float maxZ = float.MinValue;
            for (int i = 0; i < 500; i++)
            {
                if (i % 25 == 0)
                    WeaponPush.ApplyRadial(gunner, gunner.transform.position, gunner.transform.position - Vector3.forward * 2f,
                        WeaponPush.RocketHitsPerSecond);
                gunner.Tick(Dt);
                Physics.SyncTransforms();
                maxZ = Mathf.Max(maxZ, gunner.transform.position.z);
            }

            var sb = new StringBuilder();
            Vector3 gp = gunner.transform.position;
            sb.Append($"gunner ended at ({gp.x:F2}, {gp.z:F2}) state {gunner.Current}, max z {maxZ:F2}");
            Assert.Less(maxZ, 3f, $"the Gunner must stay inside the pen (north rail at z=3): {sb}");
            Assert.Greater(gp.z, -3f, $"the Gunner must stay inside the pen: {sb}");
            Assert.Less(Mathf.Abs(gp.x), 3f, $"the Gunner must stay inside the pen: {sb}");
            Assert.Less(health.Current, startHealth, $"the Gunner's beam must damage Max through the railing: {sb}");
        }
    }
}
