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
    /// MV-1649 AC1: a 1 x 6 m pad (w=1, d=6) STARTS when Max stands at (0, 2.9) of its centre and does NOT
    /// start when he stands at (0.8, 0). The old 2.5 m circle did the opposite. Real entry points: a
    /// hand-authored WorldConfig with w/d, the real WorldMapLoader/MapRuntime build, the real
    /// ChallengePad.Tick. Asserts the resolved <see cref="ChallengePad.State"/> only (Tier 2).
    /// // Guards MV-1649
    /// </summary>
    public sealed class MV1649ChallengePadRectangleTests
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
            world = "MV-1649 Test World",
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
                    challenges = new[]
                    {
                        new WorldChallenge { id = "a1_challenge1", x = OriginX, z = OriginZ + 10f, w = 1f, d = 6f },
                    },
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
        public void ThinOneBySixPad_StartsAlongItsLongAxis_AndNotOffItsNarrowSide()
        {
            Assert.IsTrue(WorldMapLoader.TryLoad(BuildWorld(), out MapData map, out string reason), reason);
            _root = new GameObject("MV-1649 Root");
            MapBuild built = MapRuntime.Build(map, _root.transform);
            Assert.AreEqual(1, built.Challenges.Count, "setup failure: fixture must build one pad");

            ChallengePad pad = built.Challenges[0];
            pad.Build();
            _playerGo = new GameObject("MV-1649 Max") { tag = "Player" };
            Vector3 centre = pad.transform.position;

            _playerGo.transform.position = centre + new Vector3(0.8f, 0f, 0f);
            pad.Tick(0.05f);
            Assert.AreEqual(ChallengePad.ChallengeState.Ready, pad.State,
                "MV-1649 AC1: 0.8 m off the 1 m wide side is outside the rectangle - must not start");

            _playerGo.transform.position = centre + new Vector3(0f, 0f, 2.9f);
            pad.Tick(0.05f);
            Assert.AreEqual(ChallengePad.ChallengeState.Running, pad.State,
                "MV-1649 AC1: 2.9 m along the 6 m long side is inside the rectangle - must start");
        }
    }
}
