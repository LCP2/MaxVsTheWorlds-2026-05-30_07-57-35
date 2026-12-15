using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Arena;
using MaxWorlds.Combat;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1642 - ONE test (MV-465 Rule 1), Tier 2 resolved values, real City map. A robot of a11 (V15, x 66..94) is
    /// (a) never west of the wall after a 3 m push west through every push path, (b) moved inside by one census-style
    /// rescue when placed at x 64.5, and (c) never selected by the Shoulder Rack while out there.
    /// </summary>
    public sealed class MV1642A11WallEscapeTests
    {
        private static readonly BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly MethodInfo OnEnableMethod = typeof(RobotEnemy).GetMethod("OnEnable", NP);
        private static readonly FieldInfo CcField = typeof(RobotEnemy).GetField("_cc", NP);
        private static readonly FieldInfo NavMap =
            typeof(EnemyNavigation).GetField("_map", BindingFlags.NonPublic | BindingFlags.Static);
        private static readonly FieldInfo NavLooked =
            typeof(EnemyNavigation).GetField("_looked", BindingFlags.NonPublic | BindingFlags.Static);

        private GameObject _host;
        private Camera[] _suppressed;

        [SetUp]
        public void SetUp()
        {
            LogAssert.ignoreFailingMessages = true;
            DevTuning.Reset();
            EnemyNavigation.Reset();
            RobotEnemy.ResetRegistry();
            WeaponSystemState.Reset();
            RigState.Reset();
            PickupWallet.Reset();
            PlayerRocket.DestroyAllActive();
            _suppressed = CameraTestUtil.SuppressAmbientMainCameras();
        }

        [TearDown]
        public void TearDown()
        {
            PlayerRocket.DestroyAllActive();
            foreach (RobotEnemy r in Object.FindObjectsByType<RobotEnemy>(FindObjectsInactive.Include))
                Object.DestroyImmediate(r.gameObject);
            if (_host != null) Object.DestroyImmediate(_host);
            CameraTestUtil.RestoreAmbientMainCameras(_suppressed);
            RobotEnemy.ResetRegistry();
            EnemyNavigation.Reset();
            WeaponSystemState.Reset();
            DevTuning.Reset();
            RigBoard.ResetForTests();
        }

        private static RobotEnemy NewRobot(Vector3 pos)
        {
            var go = new GameObject("MV1642-robot");
            go.transform.position = pos;
            var cc = go.AddComponent<CharacterController>();
            var e = go.AddComponent<RobotEnemy>();
            CcField.SetValue(e, cc);
            e.Apply(EnemyArchetype.Rusher);
            OnEnableMethod.Invoke(e, null);
            e.transform.position = pos;
            e.SetAreaIndex(11);
            Physics.SyncTransforms();
            return e;
        }

        [Test]
        public void A11Robot_NeverWestOfTheWall_RescuedAndNeverRackTargeted()
        {
            WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsTrue(WorldMapLoader.TryLoad(city, out MapData map, out string why), why);
            _host = new GameObject("MV1642 Host");
            MapRuntime.Build(map, _host.transform);
            NavMap.SetValue(null, map);
            NavLooked.SetValue(null, true);
            Physics.SyncTransforms();
            MapZone a11 = AreaContainment.ZoneOfArea(map, 11);
            Assert.IsNotNull(a11);
            Vector3 west = Vector3.left;

            // (a) every push path, 3 m west from just inside the wall
            string[] paths = { "ApplyPush", "ApplyKnockback", "ApplyWeaponHit", "Shove", "ApplyPull" };
            foreach (string path in paths)
            {
                RobotEnemy e = NewRobot(new Vector3(67.5f, 0.1f, 206.5f));
                switch (path)
                {
                    case "ApplyPush": e.ApplyPush(west * 30f); break;
                    case "ApplyKnockback": e.ApplyKnockback(west * 30f); break;
                    case "ApplyWeaponHit": e.ApplyWeaponHit(west * 30f); break;
                    case "Shove": e.Shove(west * 3f); break;
                    case "ApplyPull": e.ApplyPull(new Vector3(60f, 0.1f, 206.5f), 3f); break;
                }
                for (int i = 0; i < 120; i++) { e.Tick(1f / 60f); Physics.SyncTransforms(); }
                Assert.GreaterOrEqual(e.transform.position.x, 66f, $"{path}: robot ended at {e.transform.position}, west of a11's wall");
                Object.DestroyImmediate(e.gameObject);
            }

            // (b) placed outside, one census-style rescue puts it back inside
            RobotEnemy out1 = NewRobot(new Vector3(64.5f, 0.1f, 206.5f));
            Assert.IsTrue(out1.IsOutsideOwnArea, "robot at x 64.5 is not reported outside a11");
            out1.RescueIfEscaped();
            Assert.IsTrue(AreaContainment.FitsInterior(map, a11, out1.transform.position),
                $"rescue left the robot at {out1.transform.position}, not inside a11");

            // (c) the rack never selects a robot out there
            RobotEnemy out2 = NewRobot(new Vector3(64.5f, 0.1f, 206.5f));
            RigBoard.UseWorld(WorldCatalog.IndexOf(WorldIds.Stormdrain));
            WeaponSystemState.SecondaryKind = SecondaryKind.ShoulderRack;
            PickupWallet.SetPowerCellSecondary(2);
            RigState.RestoreSnapshot(new System.Collections.Generic.Dictionary<string, int> { { "s_rkt", 1 }, { "s_sal", 1 } },
                new[] { "SECONDARY" });
            Object.DestroyImmediate(out1.gameObject);   // only out2 remains, and it sits outside
            var maxGo = new GameObject("Max");
            maxGo.transform.position = new Vector3(70f, 0f, 206.5f);
            var rack = maxGo.AddComponent<ShoulderRack>();
            MethodInfo pick = typeof(ShoulderRack).GetMethod("NearestAwakeRobotInRange", NP);
            RobotEnemy picked = (RobotEnemy)pick.Invoke(rack, null);
            Object.DestroyImmediate(maxGo);
            Assert.IsNull(picked, "the rack selected a robot standing outside its own area");
        }
    }
}
