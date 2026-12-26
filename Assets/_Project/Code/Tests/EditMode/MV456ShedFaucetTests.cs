using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-456, retargeted by MV-1681: the post-destruction trickle is gone. A destroyed Mower Hutch makes
    /// nothing more - its <see cref="EnemySpawner"/> is stopped for good (Stop is owned state, YT-100, so dev
    /// mode re-asserting <c>enabled</c> cannot resurrect it) and emits no robot over a simulated 60 s.
    /// </summary>
    public sealed class MV456ShedFaucetTests
    {
        // Awake isn't reliably invoked for AddComponent outside Play mode (same note
        // WaterBlasterGateDamageTests/AreaGateTests carry for MV-386) — drive it directly so the
        // hutch's DestructibleHealth actually exists before TakeDamage is exercised.
        private static void InvokeAwake(Object component) =>
            component.GetType().GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(component, null);

        [Test]
        public void FactoryDestruction_StopsTheSpawnerForGood_NoTrickle()
        {
            var go = new GameObject("Hutch");
            try
            {
                // MowerHutch.BuildCore destroys the primitive core's stock collider via Object.Destroy,
                // which is edit-mode-illegal and logs an [Error] regardless of who calls Awake — same
                // shape as WaterBlasterGateDamageTests' cleanup, just triggered on the way in here
                // instead of on the way out.
                LogAssert.ignoreFailingMessages = true;

                var hutch = go.AddComponent<MowerHutch>();   // RequireComponent brings EnemySpawner
                InvokeAwake(hutch);
                var spawner = go.GetComponent<EnemySpawner>();
                hutch.TakeDamage(new DamageInfo(hutch.AuthoredMax + 1f, Vector3.zero, Vector3.forward, Team.Player));

                Assert.That(hutch.IsAlive, Is.False, "the hutch must actually be dead for this test to mean anything");
                int emittedAtDeath = spawner.Emitted;
                spawner.enabled = true; // dev mode re-asserts this every frame - it must not matter
                for (int i = 0; i < 600; i++) spawner.Tick(0.1f);
                Assert.That(spawner.IsRunning, Is.False,
                    "MV-1681: a destroyed device makes nothing more - no post-destruction trickle");
                Assert.That(spawner.Emitted, Is.EqualTo(emittedAtDeath),
                    "no robot may be emitted over 60 simulated seconds after destruction");
            }
            finally
            {
                Object.DestroyImmediate(go);
                LogAssert.ignoreFailingMessages = false;
            }
        }
    }
}
