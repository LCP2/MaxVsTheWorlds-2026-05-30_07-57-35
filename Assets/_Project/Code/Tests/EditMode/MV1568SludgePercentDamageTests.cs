using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Player;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1568: sludge hurts Max at 4% of his CURRENT max health per second.</summary>
    public sealed class MV1568SludgePercentDamageTests
    {
        private static readonly FieldInfo BackyardPathMapField =
            typeof(BackyardPath).GetField("_map", BindingFlags.NonPublic | BindingFlags.Instance);

        [SetUp]
        public void SetUp()
        {
            DevTuning.Reset(); WeaponSystemState.Reset(); RigState.Reset();
            RobotEnemy.ResetRegistry(); EnemyNavigation.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            RobotEnemy.ResetRegistry(); RigState.Reset(); WeaponSystemState.Reset();
            EnemyNavigation.Reset(); DevTuning.Reset();
        }

        [Test]
        public void SludgeCostsFourPercentOfMaxHealthPerSecond_ScalesWithMaxHp_ZeroWithForceField()
        {
            LogAssert.ignoreFailingMessages = true;
            GameObject pathGo = null, playerGo = null, runnerGo = null;
            try
            {
                WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World2);
                Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
                pathGo = new GameObject("MV1568-backyard-path");
                BackyardPathMapField.SetValue(pathGo.AddComponent<BackyardPath>(), map);

                WorldArea a3 = cfg.Area("a3");
                WorldSludge s = Array.Find(a3.sludge, x => x.id == "a3_sludge1");
                Rect r = a3.WorldRectOf(s.x, s.z, s.w, s.d);

                playerGo = new GameObject("Player") { tag = "Player" };
                playerGo.AddComponent<CharacterController>();
                playerGo.AddComponent<PlayerController>();
                var abilities = playerGo.AddComponent<PlayerAbilities>();
                var health = playerGo.AddComponent<PlayerHealth>();
                health.Initialize();
                playerGo.transform.position = new Vector3(r.center.x, 0f, r.center.y);
                runnerGo = new GameObject("MV1568 runner");
                var runner = runnerGo.AddComponent<MapSludgeDamageRunner>();

                float Second()
                {
                    float before = health.Current;
                    for (int i = 0; i < 10; i++) runner.TickSludgeDamage(0.1f);
                    return before - health.Current;
                }

                DevTuning.PlayerMaxHealth = 500f; health.Revive();
                Assert.AreEqual(40f, Second(), 0.5f, "500 max HP: 1 s in sludge must cost 40 HP (MV-1640: 8%)");

                DevTuning.PlayerMaxHealth = 700f; health.Revive();
                Assert.AreEqual(56f, Second(), 0.5f, "700 max HP: 1 s in sludge must cost 56 HP (MV-1640: 8%)");

                health.Revive();
                abilities.ForceActivateForceFieldForTuning();
                Assert.AreEqual(0f, Second(), 0.001f, "Force Field up: no sludge damage");
            }
            finally
            {
                if (runnerGo != null) UnityEngine.Object.DestroyImmediate(runnerGo);
                if (playerGo != null) UnityEngine.Object.DestroyImmediate(playerGo);
                if (pathGo != null) UnityEngine.Object.DestroyImmediate(pathGo);
            }
        }
    }
}
