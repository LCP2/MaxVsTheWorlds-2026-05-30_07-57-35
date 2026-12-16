using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Combat;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1650 (the one new test): Undertow latches a live Team.Neutral Canister like a robot.</summary>
    public sealed class MV1650UndertowLatchesCanisterTests
    {
        private static readonly BindingFlags NonPublicInstance = BindingFlags.NonPublic | BindingFlags.Instance;

        [SetUp]
        public void SetUp() { WeaponSystemState.Reset(); EnemyNavigation.Reset(); RobotEnemy.ResetRegistry(); DevMode.Reset(); DevTuning.Reset(); }

        [TearDown]
        public void TearDown()
        {
            WeaponSystemState.Reset(); EnemyNavigation.Reset(); RobotEnemy.ResetRegistry(); DevMode.Reset(); DevTuning.Reset();
            // MapRuntime.Build fills these process-wide registries; never leave a built world's actors behind
            // for the next fixture (shard neighbours such as MV1442RobotSpacingTests measure real spacing).
            Canister.ResetRegistry(); Pylon.ResetRegistry(); DestructibleCover.ResetRegistry();
            AirlockPanel.ResetRegistry(); ChallengePad.ResetRegistry(); RepairBay.ResetRegistry(); Vault.ResetRegistry();
        }

        [Test]
        public void UndertowLatchesCanisterTwentyDegreesOffAim()
        {
            if (!CoverLayer.Exists) Assert.Ignore("no Cover layer in this project");
            LogAssert_Ignore();

            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.Reef);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);

            var before0 = new System.Collections.Generic.HashSet<GameObject>(
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects());
            var root = new GameObject("MV1650 Root");
            var undertowGo = new GameObject("MV1650 Undertow");
            try
            {
                MapBuild built = MapRuntime.Build(map, root.transform);
                Physics.SyncTransforms();
                Assert.Greater(built.Canisters.Count, 0, "no canister built");
                Canister canister = built.Canisters[0];
                canister.Build();
                var col = canister.GetComponent<Collider>();
                Vector3 target = col != null ? col.bounds.center : canister.transform.position;

                // Stand 5 m off with a clear sight line, then aim 20 degrees away from the drum.
                Vector3 origin = Vector3.zero; Vector3 toward = Vector3.forward; bool found = false;
                foreach (Vector3 d in new[] { Vector3.back, Vector3.forward, Vector3.left, Vector3.right })
                {
                    Vector3 o = target - d * 5f;
                    if (!Physics.Linecast(o, target, out RaycastHit h, CoverLayer.Mask, QueryTriggerInteraction.Ignore)
                        || h.collider == col) { origin = o; toward = d; found = true; break; }
                }
                Assert.IsTrue(found, "no clear approach to the first canister");

                WeaponSystemState.ApplyWorldLoadout(WorldCatalog.IndexOf(WorldIds.Reef));
                Vector3 aim = Quaternion.Euler(0f, 20f, 0f) * toward;
                undertowGo.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(aim, Vector3.up));
                var undertow = undertowGo.AddComponent<Undertow>();
                typeof(Undertow).GetMethod("Awake", NonPublicInstance).Invoke(undertow, null);
                undertow.SetFiring(true);
                DevMode.Enabled = true;
                Physics.SyncTransforms();

                var tick = typeof(Undertow).GetMethod("Tick", NonPublicInstance);
                for (int i = 0; i < 4; i++) tick.Invoke(undertow, new object[] { 0.05f });

                Assert.IsTrue(undertow.IsLatched, "Undertow must latch a live canister 20 degrees off aim within 0.2 s");
                Assert.AreSame(canister.gameObject, undertow.LatchedTransform.gameObject, "the latch must be the canister");
            }
            finally
            {
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;
                Object.DestroyImmediate(undertowGo);
                Object.DestroyImmediate(root);
                foreach (GameObject g in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
                    if (!before0.Contains(g)) Object.DestroyImmediate(g);
            }
        }

        private static void LogAssert_Ignore() => UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
    }
}
