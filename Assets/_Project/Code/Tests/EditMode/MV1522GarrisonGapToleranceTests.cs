using NUnit.Framework;
using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1522 — guards MV-1521 (City V15 drop-in). A Brute authored exactly 0.7 m (its 0.6 m collider
    /// radius + 0.1 m margin) from a cover face was refused purely by float rounding of the absolute
    /// coordinate: 70.7f - 70.0f = 0.69999695f, below the 0.70000005f threshold. The garrison clearance
    /// check now has a 1 mm tolerance, so the authored-at-threshold relation passes.
    /// </summary>
    public sealed class MV1522GarrisonGapToleranceTests
    {
        [Test]
        public void BruteAuthoredExactlyAtClearance_IsNotRefusedByFloatRounding()
        {
            var area = new WorldArea
            {
                id = "a11", index = 1, role = "normal",
                origin = new WorldAreaOrigin { x = 60f, z = 170f },
                size = new WorldAreaSize { w = 30f, d = 30f },
                composition = new WorldComposition { brute = 1 },
                garrison = new[] { new WorldGarrisonEntry { kind = "brute", x = 70.7f, z = 183f } },
                cover = new[]
                {
                    new WorldCover { id = "a11_w5", shape = "wedge", corner = "SE", x = 69.5f, z = 182.5f, width = 1f, height = 1f, depth = 1f },
                },
            };
            var cfg = new WorldConfig
            {
                world = "Test World",
                dials = new WorldDials { areaCount = 1, baseThreat = 1f, threatGrowth = 0f, pacingRhythm = new[] { 1f } },
                areas = new[]
                {
                    new WorldArea
                    {
                        id = "stub", role = "entry",
                        origin = new WorldAreaOrigin { x = 73f, z = 164f },
                        size = new WorldAreaSize { w = 4f, d = 6f },
                    },
                    area,
                },
                gates = new[]
                {
                    new WorldGate
                    {
                        id = "g0", width = 3f, opensWith = "start",
                        from = new WorldGateEndpoint { area = "stub", wall = "N", pos = 0.5f },
                        to = new WorldGateEndpoint { area = "a11", wall = "S", pos = 0.5f },
                    },
                },
            };

            MapValidation.ValidateWorldConfig(cfg, out string reason);
            StringAssert.DoesNotContain("clearance", reason ?? string.Empty);
        }
    }
}
