using System.Collections.Generic;
using NUnit.Framework;
using MaxWorlds.Arena;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1645 - ONE test (MV-465 Rule 1), Tier 2 resolved values, on the real City (V17). The City loads through
    /// WorldMapLoader.TryLoad with no violations; a18 is the pylon vault holding a pylon for each of a16_rep1,
    /// a16_rep2, a17_rep2 and a19_rep1; and every a22 pylon gets >= 240 total Canister.BlastDamageAt from the
    /// canisters chain-reachable (links of <= 5 m) from one within blast radius of it.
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

            WorldCanister[] cs = a22.canisters;
            Assert.Greater(cs.Length, 0, "a22 has no canisters");
            var comp = new int[cs.Length];
            for (int i = 0; i < cs.Length; i++) comp[i] = i;
            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int i = 0; i < cs.Length; i++)
                    for (int j = 0; j < cs.Length; j++)
                    {
                        if (comp[j] >= comp[i] || Dist(cs[i].x, cs[i].z, cs[j].x, cs[j].z) > 5f) continue;
                        comp[i] = comp[j]; changed = true;
                    }
            }

            Assert.Greater(a22.pylons.Length, 0, "a22 has no pylons");
            foreach (WorldPylon p in a22.pylons)
            {
                var live = new HashSet<int>();
                for (int i = 0; i < cs.Length; i++)
                    if (Canister.BlastDamageAt(Dist(p.x, p.z, cs[i].x, cs[i].z)) > 0f) live.Add(comp[i]);
                float total = 0f;
                for (int i = 0; i < cs.Length; i++)
                    if (live.Contains(comp[i])) total += Canister.BlastDamageAt(Dist(p.x, p.z, cs[i].x, cs[i].z));
                Assert.GreaterOrEqual(total, 240f, $"a22 pylon {p.id} at ({p.x},{p.z}) takes only {total} from its fuse");
            }
        }

        private static float Dist(float ax, float az, float bx, float bz)
        {
            float dx = ax - bx, dz = az - bz;
            return (float)System.Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
