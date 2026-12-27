using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1418: Lee's City V5.1 map (23 Nov 2026) - pylons moved away from (and sometimes out of the
    /// area of) their relays, a7's ricochet corridor, a13 redrawn as nested walls. One test (Rule 1),
    /// failing on the pre-change main: the old city_config.json carries the old per-area counts.
    /// Tier 2: loaded-and-validated data, measured counts and distances.
    /// </summary>
    public sealed class MV1418CityV51LayoutTests
    {
        // area, non-wedge cover, wedges, relays, pylons standing here, garrison, canisters
        // MV-1645: City V17 values (MV-1660: a13 wedges 18 -> 19 for V18) (generated from city_config.json). MV-1477: the garrison column for a6+ holds the post-cut counts (City 918 -> ~640); a2/a3/a5 are untouched.
        private static readonly object[][] Expected =
        {
            new object[] { "a2", 42, 5, 1, 1, 8, 4 },
            new object[] { "a3", 44, 6, 1, 1, 20, 16 },
            new object[] { "a5", 36, 4, 2, 2, 15, 11 },
            new object[] { "a6", 58, 0, 1, 1, 16, 13 }, // MV-1426: +1 arcstriker at the back wall; MV-1430: -1 cut kind (a welder/jammer/projector)
            new object[] { "a7", 33, 11, 2, 1, 44, 11 },
            new object[] { "a8", 117, 0, 3, 4, 61, 16 },
            new object[] { "a9", 34, 0, 2, 0, 16, 2 },
            new object[] { "a10", 43, 1, 1, 3, 20, 3 },
            new object[] { "a11", 128, 12, 2, 2, 24, 2 },
            new object[] { "a13", 22, 19, 2, 4, 39, 4 },
        };

        [Test]
        public void City_MatchesV51Layout()
        {
            WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsNotNull(city, "city_config.json failed to load");
            Assert.IsTrue(WorldMapLoader.TryLoad(city, out MapData map, out string loadReason), loadReason);
            Assert.IsTrue(MapValidation.Validate(map, out string valReason), valReason);

            foreach (object[] row in Expected)
            {
                string id = (string)row[0];
                WorldArea a = city.areas.First(x => x.id == id);
                int wedges = a.cover.Count(c => c.shape == "wedge");
                Assert.AreEqual((int)row[1], a.cover.Length - wedges, id + " non-wedge cover");
                Assert.AreEqual((int)row[2], wedges, id + " wedges");
                Assert.AreEqual((int)row[3], a.replicators.Length, id + " relays");
                Assert.AreEqual((int)row[4], a.pylons.Length, id + " pylons");
                Assert.AreEqual((int)row[5], a.garrison.Length, id + " garrison");
                Assert.AreEqual((int)row[6], a.canisters.Length, id + " canisters");
            }

            AssertInside(city, "a9_rep1_pylon1", "a10");
            AssertInside(city, "a9_rep2_pylon1", "a10");
            AssertInside(city, "a7_rep2_pylon1", "a8");

            Vector2 centre = new Vector2(115f, 230f);
            foreach (string id in new[] { "a13_rep1_pylon1", "a13_rep2_pylon2" })
            {
                WorldPylon p = city.areas.SelectMany(a => a.pylons).First(x => x.id == id);
                // MV-1684: the placer moved a13_rep2_pylon2 5 m (8 m pylon spacing / 10 m walking rule), so it still stands in the middle of a13 but no longer within 3 m of its centre.
                Assert.LessOrEqual(Vector2.Distance(new Vector2(p.x, p.z), centre), 10f, id + " distance from a13 centre");
            }
        }

        private static void AssertInside(WorldConfig city, string pylonId, string areaId)
        {
            WorldPylon p = city.areas.SelectMany(a => a.pylons).First(x => x.id == pylonId);
            WorldArea a = city.areas.First(x => x.id == areaId);
            Assert.IsTrue(p.x >= a.origin.x && p.x <= a.origin.x + a.size.w
                          && p.z >= a.origin.z && p.z <= a.origin.z + a.size.d,
                pylonId + " at (" + p.x + ", " + p.z + ") is outside " + areaId);
        }
    }
}
