using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1569 (the one new test): Lee's V12 sheet robot edits (71 garrison changes across a3, a4, a6, a7,
    /// a8, a9, a13, a19, a26) are present in the shipped <c>world2_config.json</c>, entry by entry, and each
    /// edited area's composition equals its garrison kind counts. Resolved values read through
    /// <see cref="WorldLibrary"/>, not authored constants.
    /// </summary>
    public sealed class MV1569World2V12RobotEditsTests
    {
        // (area, op, kind, x, z). remove: kind = the removed kind. change: kind = the NEW kind. add: kind added.
        private static readonly (string area, string op, string kind, float x, float z)[] Ops =
        {
            ("a3", "remove", "charger", 80.5f, 124.5f),
            ("a3", "remove", "charger", 78.5f, 123.5f),
            ("a3", "add", "turret", 77.5f, 122.5f),
            ("a3", "remove", "charger", 78.5f, 122.5f),
            ("a3", "remove", "charger", 80.5f, 122.5f),
            ("a3", "add", "turret", 77.5f, 120.5f),
            ("a3", "add", "turret", 76.5f, 118.5f),
            ("a4", "remove", "blinker", 93.5f, 79.5f),
            ("a4", "remove", "blinker", 94.5f, 79.5f),
            ("a4", "remove", "blinker", 95.5f, 79.5f),
            ("a4", "remove", "blinker", 93.5f, 78.5f),
            ("a4", "remove", "blinker", 94.5f, 78.5f),
            ("a4", "remove", "blinker", 95.5f, 78.5f),
            ("a6", "remove", "sludger", 153.5f, 92.5f),
            ("a6", "remove", "charger", 143.5f, 87.5f),
            ("a6", "remove", "charger", 143.5f, 85.5f),
            ("a6", "remove", "charger", 136.5f, 80.5f),
            ("a6", "remove", "charger", 136.5f, 78.5f),
            ("a7", "remove", "bruiser", 173.5f, 79.33f),
            ("a7", "remove", "bruiser", 174.5f, 78.5f),
            ("a7", "remove", "bruiser", 173.5f, 77.5f),
            ("a7", "remove", "bruiser", 174.5f, 76.5f),
            ("a7", "remove", "bruiser", 173.5f, 75.5f),
            ("a8", "change", "bruiser", 197.5f, 73.5f),
            ("a8", "change", "bruiser", 198.5f, 72.5f),
            ("a9", "remove", "charger", 213.5f, 80.5f),
            ("a9", "add", "bolter", 218.5f, 78.5f),
            ("a9", "remove", "charger", 220.5f, 78.5f),
            ("a9", "change", "bolter", 218.5f, 76.5f),
            ("a13", "change", "heavy", 280.72f, 111.28f),
            ("a13", "change", "heavy", 281.5f, 111.28f),
            ("a13", "change", "heavy", 280.72f, 110.5f),
            ("a13", "change", "heavy", 281.5f, 110.5f),
            ("a13", "change", "heavy", 277.75f, 106.5f),
            ("a13", "change", "heavy", 278.25f, 106.5f),
            ("a13", "change", "heavy", 277.72f, 99.5f),
            ("a13", "change", "heavy", 278.5f, 99.5f),
            ("a13", "change", "heavy", 277.72f, 98.72f),
            ("a13", "change", "heavy", 278.5f, 98.72f),
            ("a19", "remove", "charger", 65.75f, 60.5f),
            ("a19", "remove", "charger", 66.5f, 60.5f),
            ("a19", "remove", "charger", 65.75f, 59.5f),
            ("a19", "remove", "charger", 66.5f, 59.5f),
            ("a19", "remove", "charger", 65.75f, 58.5f),
            ("a19", "remove", "charger", 66.5f, 58.5f),
            ("a19", "remove", "charger", 65.75f, 57.5f),
            ("a19", "remove", "charger", 66.5f, 57.5f),
            ("a19", "remove", "charger", 65.75f, 56.5f),
            ("a19", "remove", "charger", 66.5f, 56.5f),
            ("a19", "remove", "charger", 71.5f, 47.5f),
            ("a19", "remove", "charger", 71.5f, 44.25f),
            ("a19", "remove", "charger", 72.5f, 44.25f),
            ("a19", "remove", "charger", 72.5f, 43.5f),
            ("a19", "remove", "charger", 72.5f, 42.5f),
            ("a19", "remove", "charger", 71.5f, 41.75f),
            ("a19", "remove", "charger", 72.5f, 41.75f),
            ("a19", "remove", "charger", 65.75f, 29.5f),
            ("a19", "remove", "charger", 66.5f, 29.5f),
            ("a19", "remove", "charger", 65.75f, 28.5f),
            ("a19", "remove", "charger", 66.5f, 28.5f),
            ("a19", "remove", "charger", 65.75f, 27.5f),
            ("a19", "remove", "charger", 66.5f, 27.5f),
            ("a19", "remove", "charger", 65.75f, 26.5f),
            ("a19", "remove", "charger", 66.5f, 26.5f),
            ("a19", "remove", "charger", 65.75f, 25.5f),
            ("a19", "remove", "charger", 66.5f, 25.5f),
            ("a26", "remove", "charger", 226.5f, 68.5f),
            ("a26", "remove", "charger", 229.5f, 68.5f),
            ("a26", "remove", "charger", 232.5f, 68.5f),
            ("a26", "remove", "charger", 222.5f, 62.5f),
            ("a26", "remove", "charger", 224.5f, 62.5f),
        };

        // change ops: the OLD kind must be gone from that cell (distinguished from a plain presence check).
        private static readonly Dictionary<string, Dictionary<string, int>> CompositionAfter = new Dictionary<string, Dictionary<string, int>>
        {
            { "a3", new Dictionary<string,int>{ {"turret", 6}, {"rusher", 6}, {"charger", 2}, {"lurker", 1}, {"bolter", 1} } },
            { "a4", new Dictionary<string,int>{ {"lurker", 4}, {"rusher", 4}, {"blinker", 2}, {"gunner", 1}, {"turret", 1} } },
            { "a6", new Dictionary<string,int>{ {"rusher", 7}, {"charger", 3}, {"sludger", 3}, {"heavy", 2} } },   // MV-1635: V14 removes 1 Heavy
            { "a7", new Dictionary<string,int>{ {"bruiser", 3}, {"bolter", 2}, {"charger", 2}, {"blinker", 2} } },
            { "a8", new Dictionary<string,int>{ {"launcher", 2}, {"heavy", 2}, {"gunner", 2}, {"turret", 4}, {"rusher", 5}, {"lurker", 1}, {"sludger", 1}, {"bruiser", 2} } },
            { "a9", new Dictionary<string,int>{ {"brute", 1}, {"charger", 3}, {"rusher", 4}, {"bolter", 2} } },
            { "a13", new Dictionary<string,int>{ {"rusher", 4}, {"bruiser", 12}, {"heavy", 18}, {"blinker", 16}, {"sludger", 11} } },
            { "a19", new Dictionary<string,int>{ {"turret", 7}, {"lurker", 2}, {"charger", 11}, {"sludger", 5}, {"bolter", 2}, {"bruiser", 2}, {"brute", 1}, {"blinker", 1}, {"heavy", 1} } },
            { "a26", new Dictionary<string,int>{ {"rusher", 7}, {"heavy", 6}, {"brute", 3}, {"gunner", 8}, {"launcher", 4}, {"blinker", 4}, {"bolter", 3}, {"turret", 2}, {"sludger", 11}, {"charger", 1} } }, // MV-1586: 2 chargers -> brutes
        };

        private static readonly Dictionary<string, int> GarrisonCountAfter = new Dictionary<string, int>
        {
            { "a3", 16 },
            { "a4", 12 },
            { "a6", 15 },   // MV-1635: V14 removes 1 Heavy
            { "a7", 9 },
            { "a8", 19 },
            { "a9", 10 },
            { "a13", 61 },
            { "a19", 32 },
            { "a26", 49 },
        };

        [Test]
        public void World2GarrisonCarriesEveryV12RobotEdit()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World2);
            Assert.IsNotNull(cfg, "World 2's shipped config must load");

            foreach (var op in Ops)
            {
                WorldArea area = cfg.Area(op.area);
                Assert.IsNotNull(area, op.area);
                var atCell = area.garrison.Where(e => e.level == 0 && e.x == op.x && e.z == op.z).ToArray();
                if (op.op == "remove")
                    Assert.IsFalse(atCell.Any(e => e.kind == op.kind), $"{op.area}: {op.kind}@({op.x},{op.z}) must be removed");
                else
                    Assert.AreEqual(1, atCell.Count(e => e.kind == op.kind), $"{op.area}: {op.kind}@({op.x},{op.z}) must be present exactly once");
            }

            foreach (var kv in CompositionAfter)
            {
                WorldArea area = cfg.Area(kv.Key);
                Assert.AreEqual(GarrisonCountAfter[kv.Key], area.garrison.Length, kv.Key + " garrison count");
                var actual = area.garrison.GroupBy(e => e.kind).ToDictionary(g => g.Key, g => g.Count());
                CollectionAssert.AreEquivalent(kv.Value, actual, kv.Key + " garrison kind counts");
                foreach (var pair in kv.Value)
                {
                    FieldInfo f = typeof(WorldComposition).GetField(pair.Key);
                    Assert.IsNotNull(f, "WorldComposition has no field " + pair.Key);
                    Assert.AreEqual(pair.Value, (int)f.GetValue(area.composition), kv.Key + " composition." + pair.Key);
                }
            }
        }
    }
}
