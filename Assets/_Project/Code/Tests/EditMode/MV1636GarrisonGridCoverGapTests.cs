using NUnit.Framework;
using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1636 — Lee's V14 a31 draws Sludger/Heavy garrison entries on the 0.5 m design grid, exactly
    /// 0.5 m from cover. The per-robot gap (collider radius + 0.1 m: Sludger 0.6, Heavy 0.7) refused them.
    /// Authored data is authority, so the gap is capped at the 0.5 m half-cell; a genuinely too-close
    /// placement (0.3 m) still fails.
    /// </summary>
    public sealed class MV1636GarrisonGridCoverGapTests
    {
        private static WorldConfig World(string kind, float entryZ) => new WorldConfig
        {
            world = "Test World",
            dials = new WorldDials { areaCount = 1, baseThreat = 1f, threatGrowth = 0f, pacingRhythm = new[] { 1f } },
            areas = new[]
            {
                new WorldArea { id = "stub", role = "entry",
                    origin = new WorldAreaOrigin { x = 13f, z = -6f }, size = new WorldAreaSize { w = 4f, d = 6f } },
                new WorldArea
                {
                    id = "a1", index = 1, role = "normal",
                    origin = new WorldAreaOrigin { x = 0f, z = 0f }, size = new WorldAreaSize { w = 30f, d = 30f },
                    composition = new WorldComposition { heavy = kind == "heavy" ? 1 : 0, sludger = kind == "sludger" ? 1 : 0 },
                    garrison = new[] { new WorldGarrisonEntry { kind = kind, x = 15f, z = entryZ } },
                    cover = new[] { new WorldCover { id = "wall", x = 15f, z = 16f, width = 1f, height = 1f, depth = 1f } },
                },
            },
            gates = new[]
            {
                new WorldGate { id = "g0", width = 3f, opensWith = "start",
                    from = new WorldGateEndpoint { area = "stub", wall = "N", pos = 0.5f },
                    to = new WorldGateEndpoint { area = "a1", wall = "S", pos = 0.5f } },
            },
        };

        [Test]
        public void HeavyAndSludgerHalfCellFromCover_Validate_ButThirtyCentimetresStillFails()
        {
            // Cover face at z=15.5, so z=15 is exactly 0.5 m clear.
            foreach (string kind in new[] { "heavy", "sludger" })
                Assert.IsTrue(MapValidation.ValidateWorldConfig(World(kind, 15f), out string r), $"{kind}: {r}");

            Assert.IsFalse(MapValidation.ValidateWorldConfig(World("heavy", 15.2f), out _));
        }
    }
}
