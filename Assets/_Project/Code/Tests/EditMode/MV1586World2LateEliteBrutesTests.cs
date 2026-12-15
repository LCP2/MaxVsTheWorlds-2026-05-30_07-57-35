using System.Linq;
using NUnit.Framework;
using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1586 (the one new test): World 2 a22-a31 roll elites at 25% with a live cap of 10 (a1-a21 stay 10% / cap 3),
    /// and each of a22-a31 has 2 more Brutes converted in place from chargers (rushers in a25), exactly one garrison
    /// brute flagged elite, composition equal to the garrison's kind counts. Tier 2: resolved dial lookups + loaded data.
    /// </summary>
    public sealed class MV1586World2LateEliteBrutesTests
    {
        // area -> { brutes today, chargers today, rushers today } read from world2_config.json before MV-1586.
        private static readonly int[][] Before =
        {
            new[] { 22, 0, 6, 7 }, new[] { 23, 1, 7, 9 }, new[] { 24, 2, 10, 5 }, new[] { 25, 0, 0, 10 }, new[] { 26, 1, 3, 7 },
            new[] { 27, 3, 10, 15 }, new[] { 28, 6, 14, 9 }, new[] { 29, 4, 11, 11 }, new[] { 30, 6, 9, 13 }, new[] { 31, 0, 6, 6 },  // a31: MV-1635 re-authored it (Lee V14), so its row is re-based to what the V14 sheet holds (2 brutes incl. the elite, 4 chargers, 6 rushers)
           
        };

        [Test]
        public void LateBandDialsAndConvertedBrutes()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World2);
            Assert.AreEqual(10f, cfg.dials.EliteChancePctForArea(21), 0.001f);
            Assert.AreEqual(25f, cfg.dials.EliteChancePctForArea(22), 0.001f);
            Assert.AreEqual(25f, cfg.dials.EliteChancePctForArea(31), 0.001f);
            Assert.AreEqual(3, cfg.dials.EliteMaxPerAreaFor(21));
            Assert.AreEqual(10, cfg.dials.EliteMaxPerAreaFor(22));

            foreach (int[] row in Before)
            {
                int n = row[0];
                WorldArea a = cfg.AreaByIndex(n);
                int Count(string k) => a.garrison.Count(g => g.kind == k);
                int brutes = Count("brute");
                Assert.AreEqual(row[1] + 2, brutes, "a" + n + " brutes");
                bool noChargers = row[2] < 2;
                Assert.AreEqual(noChargers ? 0 : row[2] - 2, Count("charger"), "a" + n + " chargers");
                Assert.AreEqual(noChargers ? row[3] - 2 : row[3], Count("rusher"), "a" + n + " rushers");
                Assert.AreEqual(1, a.garrison.Count(g => g.elite), "a" + n + " elite entries");
                Assert.AreEqual("brute", a.garrison.Single(g => g.elite).kind, "a" + n + " elite is a brute");
                foreach (var kv in a.garrison.GroupBy(g => g.kind))
                    Assert.AreEqual(kv.Count(), (int)typeof(WorldComposition).GetField(kv.Key).GetValue(a.composition), "a" + n + " composition " + kv.Key);
            }
        }
    }
}
