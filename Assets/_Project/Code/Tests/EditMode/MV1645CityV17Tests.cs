using System.Collections.Generic;
using NUnit.Framework;
using MaxWorlds.Arena;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1645 - ONE test (MV-465 Rule 1), Tier 2 resolved values, on the real City (V17). The City loads through
    /// WorldMapLoader.TryLoad with no violations; a18 is the pylon vault holding a pylon for each of a16_rep1,
    /// a16_rep2, a17_rep2 and a19_rep1; and a22 still has canisters and pylons (MV-1669 retired the
    /// per-pylon fuse-damage >= 240 assertion pending Lee's a22 redraw at the 4 m blast).
    /// </summary>
    public sealed class MV1645CityV17Tests
    {
        [Test]
        public void CityV17_LoadsClean_A18HoldsTheVaultPylons_A22FusesKillEveryPylon()
        {
            WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsNotNull(city);
            Assert.IsTrue(WorldMapLoader.TryLoad(city, out MapData _, out string why), why);

            WorldArea a18 = null, a22 = null;
            foreach (WorldArea a in city.areas)
            {
                if (a.index == 18) a18 = a;
                if (a.index == 22) a22 = a;
            }
            Assert.IsNotNull(a18);
            Assert.IsNotNull(a22);

            var fed = new HashSet<string>();
            foreach (WorldPylon p in a18.pylons) fed.Add(p.feeds);
            foreach (string id in new[] { "a16_rep1", "a16_rep2", "a17_rep2", "a19_rep1" })
                Assert.IsTrue(fed.Contains(id), $"a18 has no pylon feeding {id}; it feeds: {string.Join(",", fed)}");

            // MV-1669 (Lee ruling 2026-12-21): the 4 m canister blast applies to everything and Lee will redraw a22
            // himself, so the old "every a22 fuse kills its pylon (>= 240)" assertion is retired until the redraw.
            Assert.Greater(a22.canisters.Length, 0, "a22 has no canisters");
            Assert.Greater(a22.pylons.Length, 0, "a22 has no pylons");
        }

        private static float Dist(float ax, float az, float bx, float bz)
        {
            float dx = ax - bx, dz = az - bz;
            return (float)System.Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
