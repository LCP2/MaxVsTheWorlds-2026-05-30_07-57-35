using System.Collections.Generic;
using NUnit.Framework;
using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1546: the Reef carried 13 robot-making sheds against 34/57/58/47 in the other
    /// worlds. Seven more were added; the shipped world3_config.json must carry at least 20, every
    /// one valid, with no more than 3 areas between shed areas in play order.</summary>
    public sealed class MV1546ReefShedCountTests
    {
        [Test]
        public void Reef_HasAtLeastTwentyValidShedsWithNoGapOverThreeAreas()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World3);
            Assert.IsNotNull(cfg, "the shipped world3_config.json failed to load");

            var shedIndices = new List<int>();
            int sheds = 0;
            foreach (WorldArea a in cfg.areas)
            {
                if (a == null || !a.hasShed) continue;
                shedIndices.Add(a.index);
                sheds += a.Sheds().Length;
            }
            shedIndices.Sort();
            Assert.That(sheds, Is.GreaterThanOrEqualTo(20), "the Reef must carry at least 20 sheds");

            Assert.IsTrue(MapValidation.ValidateWorldConfig(cfg, out string cfgWhy), cfgWhy);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
            Assert.IsTrue(MapValidation.Validate(map, out string why), why);

            // Play order is area index; the boss areas and the final area never need a shed, so the walk
            // runs from the first shed area to the last shed area before the final area.
            for (int i = 1; i < shedIndices.Count; i++)
            {
                Assert.That(shedIndices[i] - shedIndices[i - 1], Is.LessThanOrEqualTo(3),
                    $"shed areas {shedIndices[i - 1]} and {shedIndices[i]} are more than 3 areas apart");
            }
        }
    }
}
