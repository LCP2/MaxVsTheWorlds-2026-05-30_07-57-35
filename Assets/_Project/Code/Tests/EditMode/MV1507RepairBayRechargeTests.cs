using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Factories;
using MaxWorlds.Player;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1507: repair bays regenerate. Use heals Max and sets Used; 45 simulated s later the bay is
    /// Recharging at progress 0.5 and standing in it does not heal; at 90 s it is Ready and heals again; a
    /// save/load at 45 s resumes at 0.5 progress. Fails on the base commit (no Recharging state / Progress /
    /// CaptureRecharging). Tier 2: resolved state only.
    /// // Guards MV-1507
    /// </summary>
    public sealed class MV1507RepairBayRechargeTests
    {
        private const float OriginX = 72411f;
        private const float OriginZ = 19853f;
        private const float Dt = 0.5f;

        private GameObject _root;
        private GameObject _playerGo;

        [SetUp]
        public void SetUp() { DevTuning.Reset(); RepairBay.ResetRegistry(); }

        [TearDown]
        public void TearDown()
        {
            if (_playerGo != null) Object.DestroyImmediate(_playerGo);
            if (_root != null) Object.DestroyImmediate(_root);
            RepairBay.ResetRegistry();
            DevTuning.Reset();
        }

        private static WorldConfig BuildWorld() => new WorldConfig
        {
            world = "MV-1507 Test World",
            dials = new WorldDials { areaCount = 1, baseThreat = 0f, threatGrowth = 0f, pacingRhythm = new[] { 1f }, powerupCadence = 99 },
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
                    repairBays = new[] { new WorldRepairBay { id = "a1_repair1", x = OriginX, z = OriginZ + 10f } },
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

        private static void Run(RepairBay bay, float seconds)
        {
            for (float t = 0f; t < seconds - 0.001f; t += Dt) bay.Tick(Dt);
        }

        [Test]
        public void UsedBayRechargesOver90s_DoesNotHealWhileRecharging_HealsAgainWhenReady_AndSaveResumesProgress()
        {
            Assert.IsTrue(WorldMapLoader.TryLoad(BuildWorld(), out MapData map, out string why), why);
            _root = new GameObject("MV-1507 Root");
            MapBuild built = MapRuntime.Build(map, _root.transform);
            RepairBay bay = built.RepairBays[0];
            bay.Build();

            _playerGo = new GameObject("MV-1507 Max", typeof(CharacterController)) { tag = "Player" };
            var health = _playerGo.AddComponent<PlayerHealth>();
            health.Initialize();
            _playerGo.AddComponent<PlayerAbilities>();
            float maxHp = health.Max;

            void Hurt() => health.TakeDamage(new DamageInfo(maxHp * 0.6f, _playerGo.transform.position, Vector3.forward, Team.Enemy));

            Hurt();
            _playerGo.transform.position = bay.transform.position;
            bay.Tick(Dt);
            Assert.AreEqual(maxHp, health.Current, 0.01f, "using a Ready bay heals Max");
            Assert.AreEqual(RepairBay.RepairState.Used, bay.State, "using a bay sets it to Used");

            Run(bay, 45f);
            Assert.AreEqual(RepairBay.RepairState.Recharging, bay.State);
            Assert.AreEqual(0.5f, bay.Progress, 0.02f, "progress after 45 s of a 90 s recharge");

            Hurt();
            float hurt = health.Current;
            bay.Tick(Dt);
            Assert.AreEqual(hurt, health.Current, 0.01f, "standing in a recharging bay does not heal");

            // Save/load at ~45 s: capture, rebuild the map, re-apply.
            RepairBay.CaptureRecharging(out string[] ids, out float[] rem);
            MapBuild rebuilt = MapRuntime.Build(map, _root.transform);
            RepairBay fresh = rebuilt.RepairBays[0];
            fresh.Build();
            RepairBay.ApplyCheckpointStates(ids, rem, null);
            Assert.AreEqual(RepairBay.RepairState.Recharging, fresh.State);
            Assert.AreEqual(0.5f, fresh.Progress, 0.02f, "a save/load at 45 s resumes at 0.5 progress");

            // Finish the restored bay's recharge: Max is standing in it, hurt; the tick that turns it Ready
            // does not heal, the next one does.
            Run(fresh, 45f);
            Assert.AreEqual(RepairBay.RepairState.Ready, fresh.State, "at 90 s the bay is Ready");
            Assert.AreEqual(hurt, health.Current, 0.01f, "becoming Ready does not itself heal");
            _playerGo.transform.position = fresh.transform.position;   // the map rebuild may have moved Max
            fresh.Tick(Dt);
            Assert.AreEqual(maxHp, health.Current, 0.01f, "a Ready bay heals again");
            Assert.AreEqual(RepairBay.RepairState.Used, fresh.State);
        }
    }
}
