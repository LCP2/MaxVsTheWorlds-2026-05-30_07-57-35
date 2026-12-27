using System.Collections.Generic;
using NUnit.Framework;
using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1684 (the one new test): a pylon must be at least 10 m from its device by WALKING distance. One open-floor area, a shed
    /// at (0, 0). A pylon feeding it at (9, 0) is 9 m on foot and fails with a reason naming the walking-distance rule and the
    /// measured 9; the same pylon at (12, 0) is valid. Tier 2: the assertions read the rule's own measured distance.
    /// Fail-first: on the base commit PylonPlacementRules does not exist, so this does not compile.
    /// </summary>
    public sealed class MV1684PylonPlacementRulesTests
    {
        private static (WorldConfig cfg, WorldArea area, WorldPylon pylon) Fixture(float pylonX)
        {
            var pylon = new WorldPylon { id = "s1_py1", x = pylonX, z = 0f, feeds = "a1_shed" };
            var area = new WorldArea
            {
                id = "a1", index = 1, role = "entry",
                origin = new WorldAreaOrigin { x = -30f, z = -30f },
                size = new WorldAreaSize { w = 60f, d = 60f },
                hasShed = true,
                sheds = new[] { new WorldShed { id = "s1", x = 0f, z = 0f } },
                pylons = new[] { pylon },
            };
            var cfg = new WorldConfig { world = "MV1684", areas = new[] { area }, gates = new WorldGate[0] };
            return (cfg, area, pylon);
        }

        [Test]
        public void PylonNineMetresOnFoot_FailsWalkingRule_TwelveMetresPasses()
        {
            var near = Fixture(9f);
            List<string> nearReasons = PylonPlacementRules.Check(near.cfg, near.area, near.pylon);
            Assert.AreEqual(1, nearReasons.Count, "9 m pylon: " + string.Join(" | ", nearReasons));
            StringAssert.Contains("walking-distance", nearReasons[0]);
            StringAssert.Contains("9", nearReasons[0]);

            var far = Fixture(12f);
            List<string> farReasons = PylonPlacementRules.Check(far.cfg, far.area, far.pylon);
            Assert.AreEqual(0, farReasons.Count, "12 m pylon: " + string.Join(" | ", farReasons));
        }
    }
}
