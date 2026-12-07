using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Player;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1536: the ENERGY HEALTH node (<c>e_hp</c>, 8 levels) raises Max's maximum health +6.25% of
    /// the authored 500 per level (L0 500, L4 625, L8 750) on every board, and a purchase raises
    /// current HP by the same amount the max rose. Asserts resolved <see cref="PlayerHealth"/> values.
    ///
    /// Fails on base (this test added alone): World 1 has no <c>e_hp</c> node, so the first
    /// AcquireCap fails ("sanity: e_hp must be acquirable ... Expected: True But was: False").
    /// </summary>
    public sealed class MV1536HealthAbilityTests
    {
        [SetUp]
        [TearDown]
        public void Clear() => WeaponSystemState.Reset();   // also resets RigState and RigBoard to World 1

        [TestCase(WorldIds.Backyard)]
        [TestCase(WorldIds.Mothership)]
        public void HealthLevels_RaiseMax_AndABoughtLevelKeepsMaxAtFullHealth(string worldId)
        {
            RigBoard.UseWorld(WorldCatalog.IndexOf(worldId));
            RigState.UnlockCategory("ENERGY");

            var go = new GameObject("MV-1536 test", typeof(CharacterController));
            try
            {
                var health = go.AddComponent<PlayerHealth>();
                health.Initialize();
                Assert.That(health.Max, Is.EqualTo(500f).Within(0.01f), $"{worldId}: e_hp L0");

                Assert.That(RigState.AcquireCap("e_hp"), Is.True, $"{worldId}: sanity: e_hp must be acquirable");
                Assert.That(RigBoard.MaxLevel("e_hp"), Is.EqualTo(8), $"{worldId}: sanity: e_hp has 8 levels");

                RaiseTo("e_hp", 2);
                health.Initialize();                 // full health at L2
                RigState.RaiseLevel("e_hp");         // L3
                Assert.That(health.Current, Is.EqualTo(health.Max).Within(0.01f),
                    $"{worldId}: raising e_hp 2 -> 3 at full health must leave Max at full health");

                RaiseTo("e_hp", 4);
                Assert.That(health.Max, Is.EqualTo(625f).Within(0.01f), $"{worldId}: e_hp L4");
                RaiseTo("e_hp", 8);
                Assert.That(health.Max, Is.EqualTo(750f).Within(0.01f), $"{worldId}: e_hp L8");
                Assert.That(health.Current, Is.EqualTo(750f).Within(0.01f), $"{worldId}: current rose with the max");
            }
            finally { Object.DestroyImmediate(go); }
        }

        private static void RaiseTo(string id, int level)
        {
            while (RigState.Level(id) < level) Assert.That(RigState.RaiseLevel(id), Is.True);
        }
    }
}
