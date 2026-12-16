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
    /// MV-1647 AC1: after wave 1's robots all die and 1.5 s pass (driven by Tick(dt)), the centre banner
    /// shows "WAVE 2" with a 1.2 s duration. Fails to compile on the base commit (no ChallengePad.Banner /
    /// WaveBanner type). Tier 2: reads the banner's resolved text and duration, never a colour or pixel.
    /// // Guards MV-1647
    /// </summary>
    public sealed class MV1647WaveBannerTests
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
            world = "MV-1647 Test World",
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
        public void ClearingWaveOne_After1Point5Seconds_ShowsWave2BannerFor1Point2Seconds()
        {
            Assert.IsTrue(WorldMapLoader.TryLoad(BuildWorld(), out MapData map, out string reason), reason);
            _root = new GameObject("MV-1647 Root");
            MapBuild built = MapRuntime.Build(map, _root.transform);
            ChallengePad pad = built.Challenges[0];
            pad.Build();

            _playerGo = new GameObject("MV-1647 Max") { tag = "Player" };
            _playerGo.transform.position = pad.transform.position;

            const float dt = 0.05f;
            for (int i = 0; i < 400 && pad.LiveWaveRobots.Count < 4; i++) pad.Tick(dt);
            Assert.AreEqual(4, pad.LiveWaveRobots.Count, "setup failure: wave 1 must have beamed in");
            Assert.AreEqual("WAVE 1", pad.Banner.Text, "wave 1 must announce itself when it begins");
            for (int i = 0; i < 25; i++) pad.Tick(dt);   // MV-1651: let the last arrival land (0.9 s) - arriving robots take no damage

            foreach (RobotEnemy e in new List<RobotEnemy>(pad.LiveWaveRobots))
                e.TakeDamage(new DamageInfo(99999f, e.transform.position, Vector3.up, Team.Player));

            // Clear is noticed on the next tick; 1.5 s after that wave 2 begins.
            for (int i = 0; i < 40 && pad.Banner.Text != "WAVE 2"; i++) pad.Tick(dt);

            Assert.AreEqual("WAVE 2", pad.Banner.Text);
            Assert.AreEqual(1.2f, pad.Banner.DurationSeconds, 0.0001f);
        }
    }
}
