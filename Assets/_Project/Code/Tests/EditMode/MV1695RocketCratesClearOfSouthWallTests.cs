using NUnit.Framework;
using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1695: a 3 m area wall hides the floor ~1.7 m north of it from the play camera, so no Rocket Crate
    /// may stand within 4.5 m of its area's south edge. One test (Rule 1), Tier 2 (reads each world's loaded
    /// config, the resolved area rect, not an authored constant). No crate id is exempt.
    /// </summary>
    public sealed class MV1695RocketCratesClearOfSouthWallTests
    {
        private const float MinFromSouthEdge = 4.5f;

        [Test]
        public void Worlds2CityReef_EveryRocketCrateIsAtLeast4p5MNorthOfItsAreaSouthWall_AndInsideItsArea()
        {
            string failures = "";
            foreach (string world in new[] { WorldLibrary.World2, WorldLibrary.City, WorldLibrary.Reef })
            {
                WorldConfig cfg = WorldLibrary.Load(world);
                Assert.IsNotNull(cfg, world + " config failed to load");
                foreach (WorldArea a in cfg.areas)
                {
                    foreach (WorldRocketCrate c in a.rocketCrates ?? new WorldRocketCrate[0])
                    {
                        float fromSouth = c.z - a.origin.z;
                        bool inside = c.x >= a.origin.x && c.x <= a.origin.x + a.size.w && c.z <= a.origin.z + a.size.d;
                        if (fromSouth < MinFromSouthEdge || !inside)
                            failures += $"\n{world} {a.id} {c.id} ({c.x}, {c.z}): {fromSouth} m from south edge, inside={inside}";
                    }
                }
            }
            Assert.AreEqual("", failures, "Rocket Crates closer than 4.5 m to their area's south wall (or outside the area):");
        }
    }
}
