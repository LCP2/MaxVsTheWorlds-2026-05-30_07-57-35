using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Pickups;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1635 (the one new test): Lee's V14 sheet is in world2_config.json exactly (the 14 area objects equal docs/world2/MV-1635-areas.txt
    /// text-for-text), and World 2's tether plan puts a booster at each authored boosterSpot (within 0.01 m) on its own replicator and
    /// only there, in every area that authors one. Tier 2: resolved plan values.
    /// </summary>
    public sealed class MV1635World2V14SheetTests
    {
        private static Dictionary<string, string> Blocks(string[] lines)
        {
            var map = new Dictionary<string, string>();
            for (int i = 1; i < lines.Length; i++)
            {
                string l = lines[i].TrimEnd('\r');
                if (!l.StartsWith("      \"id\": \"a") || lines[i - 1].TrimEnd('\r') != "    {") continue;
                int j = i;
                while (!lines[j].TrimEnd('\r').StartsWith("    }")) j++;
                // MV-1684: the placer-owned "pylons" key is not part of Lee's sheet object, so it is left out of both sides.
                var kept = new List<string>();
                string skipIndent = null;
                foreach (string raw in lines.Skip(i - 1).Take(j - i + 2))
                {
                    string t = raw.TrimEnd('\r').TrimEnd(',');
                    if (skipIndent != null) { if (t == skipIndent + "]") skipIndent = null; continue; }
                    if (t.TrimStart().StartsWith("\"pylons\": ["))
                    {
                        skipIndent = t.Substring(0, t.Length - t.TrimStart().Length);
                        if (t.TrimEnd().EndsWith("]")) skipIndent = null;
                        continue;
                    }
                    kept.Add(t);
                }
                string body = string.Join("\n", kept);
                map[l.Trim().Split('"')[3]] = body;
            }
            return map;
        }

        [TearDown]
        public void TearDown() { ShedDeviceTethers.Reset(); }

        [Test]
        public void World2_V14AreasMatchTheSheet_AndBoostersSitOnlyAtAuthoredSpots()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            Dictionary<string, string> sheet = Blocks(File.ReadAllLines(Path.Combine(root, "docs", "world2", "MV-1635-areas.txt")));
            Dictionary<string, string> live = Blocks(File.ReadAllLines(Path.Combine(root, "Assets", "_Project", "Resources", "Worlds", "world2_config.json")));
            Assert.AreEqual(14, sheet.Count, "sheet area count");
            foreach (var kv in sheet)
            {
                Assert.IsTrue(live.ContainsKey(kv.Key), kv.Key + " missing from world2_config.json");
                Assert.AreEqual(kv.Value, live[kv.Key], kv.Key + " differs from Lee's V14 sheet object");
            }

            WorldDefinition w2 = WorldCatalog.Get(WorldCatalog.IndexOf(WorldIds.Stormdrain));
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World2);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
            List<ShedDeviceTethers.Assignment> plan = ShedDeviceTethers.Plan(map, 2, allSheds: true, thinning: w2.BoosterThinning);
            int authoredAreas = 0;
            foreach (WorldArea a in cfg.areas)
            {
                WorldReplicator[] reps = a.replicators ?? new WorldReplicator[0];
                bool any = reps.Any(r => r != null && r.boosterSpot != null && (r.boosterSpot.x != 0f || r.boosterSpot.z != 0f));
                if (!any) continue;
                authoredAreas++;
                foreach (WorldReplicator r in reps)
                {
                    ShedDeviceTethers.Assignment asg = plan.FirstOrDefault(p => p.Shed != null && p.Shed.id == r.id);
                    Assert.IsNotNull(asg.Shed, r.id + " not in plan");
                    bool authored = r.boosterSpot != null && (r.boosterSpot.x != 0f || r.boosterSpot.z != 0f);
                    Assert.AreEqual(authored, asg.HasBooster, r.id + " booster presence");
                    if (authored)
                    {
                        Assert.AreEqual(r.boosterSpot.x, asg.Spot.x, 0.01f, r.id + " spot x");
                        Assert.AreEqual(r.boosterSpot.z, asg.Spot.z, 0.01f, r.id + " spot z");
                    }
                }
            }
            Assert.AreEqual(10, authoredAreas, "areas authoring booster spots");
        }
    }
}
