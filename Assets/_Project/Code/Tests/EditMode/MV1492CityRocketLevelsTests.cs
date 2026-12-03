using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1492 (the one new test): City ROCKETS (<c>s_rkt</c>) runs to level 8, deals +10 per level past
    /// 4, and the rocket's look changes with the level it is FIRED at (red from L2, longer flame from L5).
    /// World 2 (Stormdrain) keeps its 4 levels and old damage.
    /// </summary>
    public sealed class MV1492CityRocketLevelsTests
    {
        [SetUp]
        public void SetUp()
        {
            WeaponSystemState.Reset();
            RigState.Reset();
            PlayerRocket.DestroyAllActive();
        }

        [TearDown]
        public void TearDown()
        {
            PlayerRocket.DestroyAllActive();
            WeaponSystemState.Reset();
            RigState.Reset();
            RigBoard.ResetForTests();
        }

        private static PlayerRocket FireAt(int level)
        {
            RigState.RestoreSnapshot(new Dictionary<string, int> { { "s_rkt", level } }, new[] { "SECONDARY" });
            return PlayerRocket.Fire(Vector3.zero, null, 12f, 1f, 1f, false, true);
        }

        [Test]
        public void CityRocketsRunToLevel8_StrongerLate_AndLookChangesByFiredLevel()
        {
            int stormdrain = WorldCatalog.IndexOf(WorldIds.Stormdrain);
            int city = WorldCatalog.IndexOf(WorldIds.City);

            RigBoard.UseWorld(city);
            Assert.AreEqual(8, RigBoard.MaxLevel("s_rkt"), "City s_rkt maxLevel");
            Assert.AreEqual(32f, AbilityTuning.ShoulderRackRocketDamageAt(city, 4), "City L4 damage");
            Assert.AreEqual(72f, AbilityTuning.ShoulderRackRocketDamageAt(city, 8), "City L8 damage");

            PlayerRocket l1 = FireAt(1);
            Color l1Body = l1.BodyColorResolved;
            float l1Flame = l1.OuterFlameLengthResolved;
            Assert.AreEqual(0.35f, l1Body.r, 1e-4f, "L1 keeps the old gunmetal body (r)");
            Assert.AreEqual(0.36f, l1Body.g, 1e-4f, "L1 keeps the old gunmetal body (g)");
            Assert.Greater(l1Flame, 0f, "L1 flame length must resolve");

            PlayerRocket l2 = FireAt(2);
            Assert.Greater(l2.BodyColorResolved.r, 0.6f, "L2 body must be red (r)");
            Assert.Less(l2.BodyColorResolved.g, 0.15f, "L2 body must be red (g)");

            PlayerRocket l5 = FireAt(5);
            Assert.GreaterOrEqual(l5.OuterFlameLengthResolved, l1Flame * 2.4f,
                "L5 outer flame must be >= 2.4x the L1 length");

            // World 2 is untouched.
            RigBoard.UseWorld(stormdrain);
            Assert.AreEqual(4, RigBoard.MaxLevel("s_rkt"), "World 2 s_rkt maxLevel stays 4");
            Assert.AreEqual(48f, AbilityTuning.ShoulderRackRocketDamageAt(stormdrain, 4), "World 2 L4 damage stays 30 + 6*3");
            Assert.AreEqual(0, PlayerRocket.LookTierFor(stormdrain, 8), "World 2 rockets keep the old look");
        }
    }
}
