using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1638 - ONE test (MV-465 Rule 1), Tier 2 resolved values, on the real City map. (a) With Max against a3's
    /// south wall facing north and every landing candidate blocked, BlinkBehindPoint returns a point inside a3.
    /// (b) An a3 robot standing outside the SE corner with its CharacterController disabled is inside a3 after one
    /// containment pass.
    /// </summary>
    public sealed class MV1638NoRobotOutsideAreaTests
    {
        private static readonly MethodInfo OnEnableMethod =
            typeof(RobotEnemy).GetMethod("OnEnable", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo CcField =
            typeof(RobotEnemy).GetField("_cc", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo NavMap =
            typeof(EnemyNavigation).GetField("_map", BindingFlags.NonPublic | BindingFlags.Static);
        private static readonly FieldInfo NavLooked =
            typeof(EnemyNavigation).GetField("_looked", BindingFlags.NonPublic | BindingFlags.Static);

        private GameObject _host, _robot;
        private Camera[] _suppressed;

        [SetUp]
        public void SetUp()
        {
            LogAssert.ignoreFailingMessages = true;
            DevTuning.Reset();
            EnemyNavigation.Reset();
            RobotEnemy.ResetRegistry();
            _suppressed = CameraTestUtil.SuppressAmbientMainCameras();
        }

        [TearDown]
        public void TearDown()
        {
            if (_robot != null) Object.DestroyImmediate(_robot);
            if (_host != null) Object.DestroyImmediate(_host);
            CameraTestUtil.RestoreAmbientMainCameras(_suppressed);
            RobotEnemy.ResetRegistry();
            EnemyNavigation.Reset();
            DevTuning.Reset();
        }

        [Test]
        public void CityA3_BlinkLandingAndEscapedRobot_EndInsideTheArea()
        {
            WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsTrue(WorldMapLoader.TryLoad(city, out MapData map, out string why), why);
            _host = new GameObject("MV1638 Host");
            MapRuntime.Build(map, _host.transform);
            NavMap.SetValue(null, map);
            NavLooked.SetValue(null, true);
            Physics.SyncTransforms();

            MapZone a3 = AreaContainment.ZoneOfArea(map, 3);
            Assert.IsNotNull(a3);

            // (a) clearRadius 100 blocks every candidate, so the fallback is what is measured.
            Vector3 land = SquadTactics.BlinkBehindPoint(map, new Vector3(72f, 0f, 38f), Vector3.forward, 100f);
            Assert.IsTrue(AreaContainment.FitsInterior(map, a3, land), $"blink landing {land} is outside a3");

            // (b)
            _robot = new GameObject("MV1638-robot");
            _robot.transform.position = new Vector3(74f, 0.1f, 36f);
            var cc = _robot.AddComponent<CharacterController>();
            var e = _robot.AddComponent<RobotEnemy>();
            CcField.SetValue(e, cc);
            e.Apply(EnemyArchetype.Rusher);
            OnEnableMethod.Invoke(e, null);
            e.transform.position = new Vector3(74f, 0.1f, 36f);
            e.SetAreaIndex(3);
            cc.enabled = false;
            typeof(RobotEnemy).GetMethod("TickAreaContainment", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(e, new object[] { AreaContainment.CheckInterval + 0.01f });
            Vector3 p = e.transform.position;
            Assert.IsFalse(AreaContainment.IsEscaped(map, a3, p), $"robot still escaped at {p}");
        }
    }
}
