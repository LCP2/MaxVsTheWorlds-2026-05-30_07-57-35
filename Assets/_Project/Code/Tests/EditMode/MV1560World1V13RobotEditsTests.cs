using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1560: Lee's World 1 workbook V13 changed only robot digits on a3, a7, a12, a16 and a24. The
    /// shipped world1_config.json must carry exactly those compositions and garrison positions.
    /// The two a24 Heavy ADDs at x=258.5 sit 0.5 m from cover a24_h8 (needs 0.7 m), so MapValidation
    /// forced a 0.3 m nudge to x=258.8 (rule: nudge within 1.0 m, keep the count exact).
    /// </summary>
    public sealed class MV1560World1V13RobotEditsTests
    {
        private static readonly string[] Kinds =
            { "rusher", "bruiser", "heavy", "brute", "gunner", "launcher", "blinker", "bolter" };

        private static int[] C(params int[] v) => v;

        private static (string area, int[] comp, (string k, float x, float z)[] rem, (string k, float x, float z)[] add)[] Cases =
        {
            ("a3", C(5, 0, 0, 0, 0, 0, 0, 4),
                new[] { ("bolter", 47.5f, 133.5f) },
                new (string, float, float)[0]),
            ("a7", C(0, 2, 0, 0, 0, 0, 2, 0),
                new[] { ("blinker", 96.5f, 121.5f), ("blinker", 96.5f, 119.5f), ("blinker", 96.5f, 117.5f) },
                new (string, float, float)[0]),
            ("a12", C(0, 4, 0, 0, 9, 3, 2, 16),
                new[] { ("bolter", 141.5f, 23.5f), ("bolter", 141.5f, 21.5f) },
                new (string, float, float)[0]),
            ("a16", C(0, 4, 3, 1, 0, 0, 4, 3),
                new[] { ("bolter", 178.5f, 129.5f), ("bolter", 178.5f, 127.5f), ("bolter", 178.5f, 125.5f),
                        ("blinker", 183.5f, 127.5f), ("blinker", 184.5f, 127.5f), ("blinker", 171.5f, 124.5f),
                        ("blinker", 178.5f, 123.5f) },
                new[] { ("blinker", 178.5f, 121.5f), ("blinker", 179.5f, 121.5f), ("blinker", 178.5f, 119.5f),
                        ("blinker", 179.5f, 119.5f), ("bolter", 169.5f, 115.5f), ("bolter", 169.5f, 113.5f),
                        ("bolter", 169.5f, 111.5f) }),
            ("a24", C(0, 4, 7, 0, 0, 0, 4, 4),
                new[] { ("brute", 239.5f, 121.5f), ("brute", 240.5f, 121.5f), ("brute", 241.5f, 121.5f),
                        ("bolter", 244.45f, 120.496f), ("bolter", 245.45f, 120.496f), ("bolter", 246.45f, 120.496f),
                        ("bolter", 247.45f, 120.496f), ("heavy", 253.5f, 118.5f), ("heavy", 253.568f, 117.688f),
                        ("blinker", 243.5f, 116.5f), ("blinker", 246.838f, 117.225f), ("blinker", 242.428f, 115.4f),
                        ("blinker", 247.875f, 116.882f), ("blinker", 242.231f, 110.908f), ("blinker", 246.74f, 108.76f) },
                new[] { ("bolter", 244.5f, 122.5f), ("bolter", 245.5f, 122.5f), ("bolter", 246.5f, 122.5f),
                        ("bolter", 247.5f, 122.5f), ("heavy", 258.8f, 117.5f), ("heavy", 258.8f, 115.5f),
                        ("blinker", 250.5f, 109.5f), ("blinker", 253.5f, 109.5f), ("blinker", 250.5f, 107.5f),
                        ("blinker", 253.5f, 107.5f) }),
        };

        private static string Key(string kind, float x, float z) =>
            $"{kind}@{System.Math.Round(x, 1):F1},{System.Math.Round(z, 1):F1}";

        [Test]
        public void V13RobotEdits_AreInWorld1Config()
        {
            WorldConfig cfg = WorldLibrary.Load("world1_config");
            Assert.NotNull(cfg, "world1_config must load");
            var problems = new List<string>();
            foreach (var c in Cases)
            {
                WorldArea area = cfg.areas.First(a => a.id == c.area);
                WorldComposition comp = area.composition;
                int[] have = { comp.rusher, comp.bruiser, comp.heavy, comp.brute, comp.gunner, comp.launcher, comp.blinker, comp.bolter };
                if (!have.SequenceEqual(c.comp))
                    problems.Add($"{c.area} composition {string.Join(",", have)} != {string.Join(",", c.comp)} ({string.Join("/", Kinds)})");
                if (area.garrison.Length != c.comp.Sum())
                    problems.Add($"{c.area} garrison.Count {area.garrison.Length} != composition total {c.comp.Sum()}");
                var keys = area.garrison.Select(e => Key(e.kind, e.x, e.z)).ToList();
                foreach (var r in c.rem)
                    if (keys.Contains(Key(r.k, r.x, r.z))) problems.Add($"{c.area} still has removed {Key(r.k, r.x, r.z)}");
                foreach (var a in c.add)
                    if (!keys.Contains(Key(a.k, a.x, a.z))) problems.Add($"{c.area} is missing added {Key(a.k, a.x, a.z)}");
            }
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }
    }
}
