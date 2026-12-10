using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using MaxWorlds.Arena;
using MaxWorlds.Enemies;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1593: Lee's V12 sheet edits to World 2 a21 (The Wet Well) — 207 added robots (158 Pipe Turret,
    /// 26 Bruiser, 15 Bolter, 8 Launcher), none removed. Asserts every add is in a21's garrison at its exact
    /// kind/x/z/level 0, that a21's composition equals its garrison kind counts, that the loaded map still
    /// validates, and that no robot cap was raised. One test (Rule 1).
    ///
    /// Fails on base commit eee49a0: none of the 207 adds are in a21's garrison.
    /// </summary>
    public sealed class MV1593A21SheetAddsTests
    {
        // kind -> "x,z x,z ..." (absolute world coordinates, as listed on the ticket)
        static readonly Dictionary<string, string> Adds = new Dictionary<string, string>
        {
            { "bolter", "165.5,62.5 157.5,-3.5 160.5,-3.5 162.5,-3.5 164.5,-3.5 166.5,-3.5 157.5,-5.5 160.5,-5.5 165.5,-5.5 159.5,-7.5 165.5,-7.5 159.5,-9.5 161.5,-9.5 163.5,-9.5 165.5,-9.5" },
            { "bruiser", "100.5,60.5 96.5,59.5 96.5,57.5 96.5,55.5 102.5,55.5 96.5,53.5 98.5,53.5 100.5,53.5 102.5,53.5 94.5,-3.5 96.5,-3.5 97.5,-3.5 98.5,-3.5 99.5,-3.5 93.5,-5.5 99.5,-5.5 99.5,-6.5 101.5,-6.5 93.5,-7.5 99.5,-7.5 101.5,-7.5 99.5,-8.5 93.5,-9.5 95.5,-10.5 97.5,-10.5 99.5,-10.5" },
            { "turret", "104.5,56.5 105.5,56.5 106.5,56.5 107.5,56.5 108.5,56.5 109.5,56.5 110.5,56.5 111.5,56.5 112.5,56.5 113.5,56.5 114.5,56.5 115.5,56.5 116.5,56.5 117.5,56.5 118.5,56.5 119.5,56.5 120.5,56.5 121.5,56.5 122.5,56.5 123.5,56.5 124.5,56.5 125.5,56.5 126.5,56.5 127.5,56.5 128.5,56.5 125.5,55.5 128.5,55.5 104.5,54.5 105.5,54.5 106.5,54.5 107.5,54.5 108.5,54.5 109.5,54.5 110.5,54.5 111.5,54.5 112.5,54.5 113.5,54.5 114.5,54.5 115.5,54.5 116.5,54.5 117.5,54.5 118.5,54.5 119.5,54.5 120.5,54.5 121.5,54.5 122.5,54.5 123.5,54.5 124.5,54.5 125.5,54.5 128.5,54.5 125.5,53.5 128.5,53.5 125.5,52.5 128.5,52.5 125.5,51.5 128.5,51.5 125.5,50.5 128.5,50.5 125.5,49.5 128.5,49.5 125.5,48.5 128.5,48.5 125.5,47.5 128.5,47.5 125.5,46.5 128.5,46.5 125.5,45.5 128.5,45.5 125.5,44.5 128.5,44.5 125.5,43.5 128.5,43.5 125.5,42.5 128.5,42.5 125.5,41.5 128.5,41.5 125.5,40.5 128.5,40.5 125.5,39.5 128.5,39.5 125.5,38.5 128.5,38.5 125.5,37.5 128.5,37.5 125.5,36.5 128.5,36.5 125.5,35.5 128.5,35.5 125.5,34.5 128.5,34.5 125.5,33.5 128.5,33.5 125.5,32.5 128.5,32.5 125.5,31.5 128.5,31.5 125.5,30.5 128.5,30.5 99.5,29.5 100.5,29.5 101.5,29.5 102.5,29.5 103.5,29.5 104.5,29.5 105.5,29.5 106.5,29.5 107.5,29.5 108.5,29.5 109.5,29.5 110.5,29.5 111.5,29.5 112.5,29.5 113.5,29.5 114.5,29.5 115.5,29.5 116.5,29.5 117.5,29.5 118.5,29.5 119.5,29.5 120.5,29.5 121.5,29.5 122.5,29.5 123.5,29.5 124.5,29.5 125.5,29.5 128.5,29.5 125.5,28.5 128.5,28.5 99.5,27.5 100.5,27.5 101.5,27.5 102.5,27.5 103.5,27.5 104.5,27.5 105.5,27.5 106.5,27.5 107.5,27.5 108.5,27.5 109.5,27.5 110.5,27.5 111.5,27.5 112.5,27.5 113.5,27.5 114.5,27.5 115.5,27.5 116.5,27.5 117.5,27.5 118.5,27.5 119.5,27.5 120.5,27.5 121.5,27.5 122.5,27.5 123.5,27.5 124.5,27.5 125.5,27.5 126.5,27.5 127.5,27.5 128.5,27.5" },
            { "launcher", "112.5,14.5 118.5,14.5 114.5,12.5 116.5,12.5 114.5,10.5 116.5,10.5 112.5,8.5 118.5,8.5" },
        };

        [Test]
        public void A21_HoldsEverySheetAdd_CompositionMatches_AndNoCapRaised()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World2);
            Assert.IsNotNull(cfg, "world2_config.json failed to load");
            WorldArea a21 = cfg.Area("a21");
            Assert.IsNotNull(a21, "area 'a21' not found");

            var have = new HashSet<string>(a21.garrison.Where(g => g.level == 0)
                .Select(g => g.kind + "|" + g.x.ToString("R", CultureInfo.InvariantCulture) + "," + g.z.ToString("R", CultureInfo.InvariantCulture)));
            var missing = new List<string>();
            int expected = 0;
            foreach (var kv in Adds)
                foreach (string xz in kv.Value.Split(' '))
                {
                    expected++;
                    string[] p = xz.Split(',');
                    string key = kv.Key + "|" + float.Parse(p[0], CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture)
                                 + "," + float.Parse(p[1], CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture);
                    if (!have.Contains(key)) missing.Add(key);
                }
            Assert.AreEqual(207, expected);
            Assert.IsEmpty(missing, missing.Count + " of 207 sheet adds missing from a21's garrison, first: " + string.Join("; ", missing.Take(5)));

            var counts = a21.garrison.GroupBy(g => g.kind).ToDictionary(g => g.Key, g => g.Count());
            WorldComposition c = a21.composition;
            Assert.AreEqual(counts.GetValueOrDefault("rusher"), c.rusher, "rusher");
            Assert.AreEqual(counts.GetValueOrDefault("charger"), c.charger, "charger");
            Assert.AreEqual(counts.GetValueOrDefault("sludger"), c.sludger, "sludger");
            Assert.AreEqual(counts.GetValueOrDefault("bruiser"), c.bruiser, "bruiser");
            Assert.AreEqual(counts.GetValueOrDefault("bolter"), c.bolter, "bolter");
            Assert.AreEqual(counts.GetValueOrDefault("turret"), c.turret, "turret");
            Assert.AreEqual(counts.GetValueOrDefault("launcher"), c.launcher, "launcher");
            Assert.AreEqual(a21.garrison.Length, c.rusher + c.charger + c.sludger + c.bruiser + c.bolter + c.turret + c.launcher, "composition total");

            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string loadReason), loadReason);
            Assert.IsTrue(MapValidation.Validate(map, out string mapReason), mapReason);

            Assert.AreEqual(0, cfg.dials.aliveCap, "aliveCap must stay unset");
            Assert.AreEqual(18f, RobotCompositionTuning.DefaultMaxActiveRobots, "MaxActiveRobots");
            Assert.AreEqual(24f, RobotCompositionTuning.DefaultGlobalRobotBudget, "GlobalRobotBudget");
        }
    }
}
