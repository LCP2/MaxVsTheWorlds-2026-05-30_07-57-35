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
    /// <summary>
    /// MV-1653 AC1 (MV-465 Rule 1, one test): Max standing in the Reef's a2_s1 sludge rect at his REAL
    /// resting height (capsule centre = half height + skin above the floor, NOT y 0) takes 8% of max
    /// health per second. Today the MV-1087 crossing-deck gate reads his pivot height (~1.08 m) as
    /// "standing on a crossing deck" and he is never in sludge.
    /// </summary>
    public sealed class MV1653ReefSludgeDamageTests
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
        public void ReefA2Sludge_AtMaxsRealStandingHeight_Costs8PercentOfMaxHealthPerSecond()
        {
            LogAssert.ignoreFailingMessages = true;
            GameObject pathGo = null, playerGo = null, runnerGo = null;
            try
            {
                WorldConfig cfg = WorldLibrary.Load(WorldLibrary.Reef);
                Assert.IsNotNull(cfg, "the Reef config must load");
                Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);

                pathGo = new GameObject("MV1653-backyard-path");
                BackyardPathMapField.SetValue(pathGo.AddComponent<BackyardPath>(), map);

                WorldArea a2 = cfg.Area("a2");
                Assert.IsNotNull(a2, "setup failure: the Reef must author area 'a2'");
                WorldSludge s1 = Array.Find(a2.sludge, s => s.id == "a2_s1");
                Assert.IsNotNull(s1, "setup failure: a2 must author sludge 'a2_s1'");
                Rect rect = a2.WorldRectOf(s1.x, s1.z, s1.w, s1.d);

                playerGo = new GameObject("Player") { tag = "Player" };
                var cc = playerGo.AddComponent<CharacterController>();
                cc.height = 2f; cc.radius = 0.5f; cc.skinWidth = 0.08f; cc.center = Vector3.zero; // as Backyard_Slice
                playerGo.AddComponent<PlayerController>();
                playerGo.AddComponent<PlayerAbilities>();
                var health = playerGo.AddComponent<PlayerHealth>();
                health.Initialize();
                // Resting on the floor (y 0): capsule centre = half height + skin.
                playerGo.transform.position = new Vector3(rect.center.x, cc.height * 0.5f + cc.skinWidth, rect.center.y);

                runnerGo = new GameObject("MV1653 sludge runner");
                var runner = runnerGo.AddComponent<MapSludgeDamageRunner>();

                float before = health.Current;
                for (float t = 0f; t < 1f; t += 0.1f) runner.TickSludgeDamage(0.1f);
                Assert.AreEqual(0.08f * health.Max, before - health.Current, 3f,
                    "Max standing in Reef sludge a2_s1 for 1.0 s must lose 8% of max health");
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
