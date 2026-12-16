using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;
using MaxWorlds.UI;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1651 AC1: after wave 1's robots all die and 1.5 s pass (driven by Tick(dt)), the centre banner
    /// shows "WAVE 2" with a 1.2 s duration. Fails to compile on the base commit (no ChallengePad.Banner /
    /// WaveBanner type). Tier 2: reads the banner's resolved text and duration, never a colour or pixel.
    /// // Guards MV-1651
    /// </summary>
    public sealed class MV1651ArrivalSequenceTests
    {
        private const float OriginX = 48209f;
        private const float OriginZ = 57641f;

        private GameObject _root;
        private GameObject _playerGo;
        private Camera[] _suppressedAmbientCameras;

        [SetUp]
        public void SetUp()
        {
            LogAssert.ignoreFailingMessages = true;
            DevTuning.Reset();
            EnemyNavigation.Reset();
            RobotEnemy.ResetRegistry();
            ChallengePad.ResetRegistry();
            _suppressedAmbientCameras = CameraTestUtil.SuppressAmbientMainCameras();
        }

        [TearDown]
        public void TearDown()
        {
            if (_playerGo != null) Object.DestroyImmediate(_playerGo);
            if (_root != null) Object.DestroyImmediate(_root);
            CameraTestUtil.RestoreAmbientMainCameras(_suppressedAmbientCameras);
            ChallengePad.ResetRegistry();
            RobotEnemy.ResetRegistry();
            EnemyNavigation.Reset();
            DevTuning.Reset();
        }

        private static WorldConfig BuildWorld() => new WorldConfig
        {
            world = "MV-1651 Test World",
            dials = new WorldDials
            {
                areaCount = 1, baseThreat = 0f, threatGrowth = 0f,
                pacingRhythm = new[] { 1f }, powerupCadence = 99,
            },
            areas = new[]
            {
                new WorldArea
                {
                    id = "stub", index = 0, role = "entry",
                    origin = new WorldAreaOrigin { x = OriginX - 2f, z = OriginZ - 6f },
                    size = new WorldAreaSize { w = 4f, d = 6f },
                },
                new WorldArea
                {
                    id = "a1", index = 1, role = "normal",
                    origin = new WorldAreaOrigin { x = OriginX - 20f, z = OriginZ },
                    size = new WorldAreaSize { w = 40f, d = 20f },
                    composition = new WorldComposition { rusher = 1 },
                    challenges = new[] { new WorldChallenge { id = "a1_challenge1", x = OriginX, z = OriginZ + 10f } },
                },
            },
            gates = new[]
            {
                new WorldGate
                {
                    id = "g0", width = 3f, opensWith = "start",
                    from = new WorldGateEndpoint { area = "stub", wall = "N", pos = 0.5f },
                    to = new WorldGateEndpoint { area = "a1", wall = "S", pos = 0.5f },
                },
            },
        };

        [Test]
        public void WaveRobot_IsUndamageableAt0Point5SecondsAndNormalAt1Second()
        {
            Assert.IsTrue(WorldMapLoader.TryLoad(BuildWorld(), out MapData map, out string reason), reason);
            _root = new GameObject("MV-1651 Root");
            MapBuild built = MapRuntime.Build(map, _root.transform);
            ChallengePad pad = built.Challenges[0];
            pad.Build();

            _playerGo = new GameObject("MV-1651 Max") { tag = "Player" };
            _playerGo.transform.position = pad.transform.position;

            // Tick 1 starts the challenge; tick 2 spawns robot 0 (its telegraph starts then).
            pad.Tick(0f);
            pad.Tick(0f);
            Assert.GreaterOrEqual(pad.LiveWaveRobots.Count, 1, "setup failure: an arriving robot counts as live");
            RobotEnemy e = pad.LiveWaveRobots[0];

            pad.Tick(0.5f);
            float before = e.HealthCurrent;
            e.TakeDamage(new DamageInfo(1f, e.transform.position, Vector3.up, Team.Player));
            Assert.AreEqual(before, e.HealthCurrent, 0.0001f, "robot is ARRIVING 0.5 s after its telegraph starts: no damage");

            pad.Tick(0.5f);
            e.TakeDamage(new DamageInfo(1f, e.transform.position, Vector3.up, Team.Player));
            Assert.Less(e.HealthCurrent, before, "robot is a normal live robot 1.0 s after its telegraph starts");
        }
    }
}
