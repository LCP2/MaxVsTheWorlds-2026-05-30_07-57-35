using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using MaxWorlds.Arena;
using UnityEditor;
using UnityEngine;

namespace MaxWorlds.Editor
{
    /// <summary>
    /// MV-1684: the pylon PROPOSER. Editor-only, re-runnable, deterministic. For every shed / replicator / cradle in the
    /// world1, world2, reef and mothership configs that has no pylon feeding it, it writes the per-world count of pylons
    /// into <c>WorldArea.pylons</c> (the device's own area; else, per Lee's 27 Dec fallback, an adjacent area; else relaxed
    /// own-device rule; else the device is listed NEEDS HAND PLACEMENT). It also moves every City pylon that fails
    /// <see cref="PylonPlacementRules"/> to the nearest valid spot in its own area. Lee's workbooks are the source of
    /// truth: this only proposes. It never edits cover, garrison, gates or any other field: the JSON is patched as text, so
    /// everything it does not own stays byte-for-byte as authored.
    /// Run: Tools/MV-1684/Place Pylons, or <c>Unity -batchmode -executeMethod MaxWorlds.Editor.PylonPlacer.Run</c>.
    /// </summary>
    public static class PylonPlacer
    {
        private const string WorldsDir = "Assets/_Project/Resources/Worlds/";
        private const string DefaultCsvDir = @"C:\Dev\MaxVsTheWorlds-Images\pylons\";
        private const float Step = 0.5f;
        private const float WallMargin = 2.9f;
        private const float TargetWalkM = 15f;
        private const float GateApproachM = 10f;
        /// <summary>A pylon's centre stays this far from an authored Parts Cache, Rocket Crate, canister or repair bay (MV-1479 holds a cache 1.6 m
        /// from a pylon body; the 2.6 m footprint adds 1.3 m).</summary>
        private const float PickupClearM = 3.5f;

        /// <summary>Lanes a pylon's 2.6 m footprint must never cover, per world: authored walking lanes other guards walk a probe along.
        /// World 2 a4: MV831World2ColliderAuditTests walks a 1 m CharacterController from (83, 91.6) to (76, 91.6).</summary>
        private static readonly (string world, Rect lane, string why)[] KeepOut =
        {
            ("world2", new Rect(75.5f, 89.6f, 8.5f, 4f), "MV-831 a4 collider-audit probe lane"),
        };

        private sealed class Row
        {
            public string world, area, pylonId, feeds, note, after, guns;
            public float x, z, walking, straight;
            public bool moved, hand, hasPos;
        }

        private sealed class Placed
        {
            public WorldArea area;
            public WorldPylon pylon;
        }

        [MenuItem("Tools/MV-1684/Place Pylons")]
        public static void Menu() => Run();

        public static void Run()
        {
            string csvDir = Environment.GetEnvironmentVariable("MV1684_CSV_DIR");
            if (string.IsNullOrEmpty(csvDir)) csvDir = DefaultCsvDir;
            Directory.CreateDirectory(csvDir);
            var report = new StringBuilder();
            int hand = 0;
            foreach (string world in new[] { "world1", "world2", "reef", "mothership", "city" })
                hand += RunWorld(world, csvDir, report);
            Debug.Log("[PylonPlacer]\n" + report + $"\nNEEDS HAND PLACEMENT total: {hand}");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        private static int RunWorld(string world, string csvDir, StringBuilder report)
        {
            string path = WorldsDir + world + "_config.json";
            string text = File.ReadAllText(path, new UTF8Encoding(false));
            WorldConfig cfg = JsonUtility.FromJson<WorldConfig>(text);
            cfg.areas ??= Array.Empty<WorldArea>();
            cfg.gates ??= Array.Empty<WorldGate>();
            PylonPlacementRules.Context ctx = PylonPlacementRules.Begin(cfg);
            var rows = new List<Row>();
            var placedByArea = new Dictionary<string, List<WorldPylon>>();
            var moves = new Dictionary<string, (float x, float z)>();
            var afters = new Dictionary<string, string>();
            int handCount = 0;

            if (world == "city")
            {
                MoveCityPylons(cfg, ctx, rows, moves, report);
                ChainCityPylons(cfg, ctx, afters);
            }
            else
            {
                handCount = PlaceWorld(world, cfg, ctx, rows, placedByArea, report);
                if (world == "reef") RelocateReefDrift(cfg, ctx, placedByArea, moves, report);
            }

            // the CSV is the whole picture: every pylon now in the config that feeds a device (placed, authored, or moved)
            foreach (WorldArea a in cfg.areas)
                foreach (WorldPylon p in a?.pylons ?? Array.Empty<WorldPylon>())
                {
                    PylonPlacementRules.Device dev = p == null ? null : ctx.DeviceById(p.feeds);
                    if (dev == null) continue;
                    var pos = new Vector2(p.x, p.z);
                    float? w = ctx.WalkingAny(a, pos, dev);
                    rows.Add(new Row { world = world, area = a.id, pylonId = p.id, feeds = p.feeds, x = p.x, z = p.z, walking = w.HasValue ? Mathf.Max(w.Value, Vector2.Distance(pos, dev.pos)) : Vector2.Distance(pos, dev.pos), // no route on the path grid: the straight line is the lower bound
                        straight = Vector2.Distance(pos, dev.pos), moved = moves.ContainsKey(p.id), hasPos = true, after = p.after, guns = string.Join("|", p.guns ?? Array.Empty<string>()) });
                }

            // MV-1686: World 1 gun pass - deterministic, positions untouched; the guns come from WorldPacingRules (config dials)
            var gunsById = new Dictionary<string, string[]>();
            if (world == "world1")
                foreach (WorldArea a in cfg.areas)
                    foreach (WorldPylon p in a?.pylons ?? Array.Empty<WorldPylon>())
                    {
                        string[] g = WorldPacingRules.PylonGunsFor(cfg.dials, WorldPacingRules.AreaNumber(a.id));
                        if (p == null || g == null) continue;
                        p.guns = g;
                        gunsById[p.id] = g;
                    }

            string patched = Patch(text, cfg, placedByArea, moves);
            if (gunsById.Count > 0) patched = PatchGuns(patched, gunsById);
            if (afters.Count > 0) patched = PatchAfter(patched, afters);
            if (!Regex.IsMatch(patched, "\"pylonRules\"\\s*:\\s*true"))
                patched = Regex.Replace(patched, "^([ \\t]*)(\"world\"\\s*:\\s*\"[^\"]*\",)(\\r?\\n)", "$1$2$3$1\"pylonRules\": true,$3", RegexOptions.Multiline);
            if (patched != text) File.WriteAllText(path, patched, new UTF8Encoding(false));

            WriteCsv(Path.Combine(csvDir, world + "_pylons.csv"), world, rows, world == "city", world == "world1");
            report.AppendLine($"{world}: {rows.FindAll(r => !r.hand).Count} pylon rows, {handCount} device(s) NEEDS HAND PLACEMENT" + (world == "city" ? $", {moves.Count} moved" : ""));
            foreach (Row r in rows) if (r.hand) report.AppendLine($"  NEEDS HAND PLACEMENT {r.feeds} (area {r.area}) {r.note}");
            return handCount;
        }

        // ---------------------------------------------------------------- placement

        private static int RequiredCount(string world, string areaId)
        {
            int n = AreaNumber(areaId);
            switch (world)
            {
                case "world1": return 1;
                case "world2": return n >= 15 ? 2 : 1;
                case "reef": return 2;
                case "mothership": return n >= 16 ? 3 : 2;
            }
            return 0;
        }

        private static int AreaNumber(string id)
        {
            var m = Regex.Match(id ?? "", @"\d+");
            return m.Success ? int.Parse(m.Value, CultureInfo.InvariantCulture) : 0;
        }

        private static int PlaceWorld(string world, WorldConfig cfg, PylonPlacementRules.Context ctx, List<Row> rows,
            Dictionary<string, List<WorldPylon>> placedByArea, StringBuilder report)
        {
            var devices = new List<PylonPlacementRules.Device>();
            foreach (PylonPlacementRules.Device d in ctx.Devices) devices.Add(d);
            var fedAlready = new HashSet<string>();
            foreach (WorldArea a in cfg.areas) foreach (WorldPylon p in a?.pylons ?? Array.Empty<WorldPylon>()) if (p != null) fedAlready.Add(p.feeds ?? "");

            var todo = new List<PylonPlacementRules.Device>();
            foreach (PylonPlacementRules.Device d in devices) if (!fedAlready.Contains(d.id)) todo.Add(d);

            var placed = new Dictionary<string, List<Placed>>();
            foreach (var d in todo) placed[d.id] = new List<Placed>();

            // Round 1: every device, own area, strict own-device rule. Round 2+: whoever is short escalates (adjacent, then crowded).
            for (int round = 0; round < 5; round++)
            {
                foreach (PylonPlacementRules.Device d in todo)
                {
                    int need = RequiredCount(world, d.area);
                    List<Placed> mine = placed[d.id];
                    while (mine.Count < need)
                    {
                        Placed pl = TryPlace(world, cfg, ctx, d, mine, mine.Count + 1, round);
                        if (pl == null) break;
                        mine.Add(pl);
                    }
                }
            }

            int hand = 0;
            foreach (PylonPlacementRules.Device d in todo)
            {
                int need = RequiredCount(world, d.area);
                List<Placed> mine = placed[d.id];
                if (mine.Count < need)
                {
                    foreach (Placed pl in mine) Remove(cfg, ctx, pl);
                    mine.Clear();
                    hand++;
                    rows.Add(new Row { world = world, area = d.area, pylonId = "NEEDS HAND PLACEMENT", feeds = d.id, hand = true, note = $"(needs {need})" });
                }
            }
            foreach (PylonPlacementRules.Device d in todo)
                foreach (Placed pl in placed[d.id])
                {
                    if (!placedByArea.TryGetValue(pl.area.id, out List<WorldPylon> l)) placedByArea[pl.area.id] = l = new List<WorldPylon>();
                    l.Add(pl.pylon);
                }
            return hand;
        }

        private static void Remove(WorldConfig cfg, PylonPlacementRules.Context ctx, Placed pl)
        {
            ctx.Unregister(pl.pylon);
            var l = new List<WorldPylon>(pl.area.pylons ?? Array.Empty<WorldPylon>());
            l.Remove(pl.pylon);
            pl.area.pylons = l.ToArray();
        }

        private static void Add(WorldConfig cfg, PylonPlacementRules.Context ctx, WorldArea area, WorldPylon p)
        {
            var l = new List<WorldPylon>(area.pylons ?? Array.Empty<WorldPylon>()) { p };
            area.pylons = l.ToArray();
            ctx.Register(p);
        }

        /// <summary>One pylon (the <paramref name="ordinal"/>th) for <paramref name="d"/>, at the escalation level of <paramref name="round"/>:
        /// 0 own area strict, 1 adjacent strict, 2 own area crowded, 3 adjacent crowded, 4 (same as 3, spacing now settled).</summary>
        private static Placed TryPlace(string world, WorldConfig cfg, PylonPlacementRules.Context ctx, PylonPlacementRules.Device d,
            List<Placed> mine, int ordinal, int round)
        {
            bool strict = round < 2;
            bool adjacent = round == 1 || round >= 3;
            WorldArea own = ctx.AreaById(d.area);
            var areas = new List<WorldArea>();
            if (!adjacent) areas.Add(own);
            else foreach (string n in ctx.Neighbours(d.area)) { WorldArea a = ctx.AreaById(n); if (a != null) areas.Add(a); }

            var cands = new List<(float score, float x, float z, WorldArea area)>();
            foreach (WorldArea a in areas)
            {
                ZoneRouteGrid.WalkMeasure measure = ctx.MeasureOf(a);
                float[] field = a.id == d.area ? measure.Field(d.pos) : null;
                float x0 = Mathf.Ceil((a.XMin + WallMargin) / Step) * Step;
                float z0 = Mathf.Ceil((a.ZMin + WallMargin) / Step) * Step;
                for (float x = x0; x <= a.XMax - WallMargin + 1e-3f; x += Step)
                for (float z = z0; z <= a.ZMax - WallMargin + 1e-3f; z += Step)
                {
                    var pos = new Vector2(x, z);
                    float straight = Vector2.Distance(pos, d.pos);
                    float walk;
                    if (field != null)
                    {
                        if (measure.Blocked(pos)) continue;
                        walk = measure.At(field, pos);
                        if (float.IsInfinity(walk) || walk < PylonPlacementRules.MinWalkingM) continue;
                    }
                    else
                    {
                        if (straight < PylonPlacementRules.MinWalkingM) continue; // across a gate only the straight-line lower bound is used to propose
                        walk = straight;
                    }
                    var probe = new WorldPylon { id = d.id + "_py" + ordinal, x = x, z = z, feeds = d.id };
                    bool inLane = false;
                    foreach (var k in KeepOut)
                        if (k.world == world && new Rect(x - 1.3f, z - 1.3f, 2.6f, 2.6f).Overlaps(k.lane)) { inLane = true; break; }
                    if (inLane || NearPickup(a, x, z)) continue;
                    if (!ctx.GeometryOk(a, probe, strict)) continue;
                    float score = Mathf.Abs(walk - TargetWalkM) + Flavour(world, a, d, pos, mine, ctx);
                    // keep the approach to every gate clear where there is room: a soft penalty inside GateApproachM (MV-831's audit lane runs in from a gate)
                    float door = ctx.NearestDoor(a, pos);
                    if (door < GateApproachM) score += (GateApproachM - door) * 2f;
                    cands.Add((score, x, z, a));
                }
            }
            cands.Sort((p, q) =>
            {
                int c = p.score.CompareTo(q.score);
                if (c != 0) return c;
                c = p.x.CompareTo(q.x);
                return c != 0 ? c : p.z.CompareTo(q.z);
            });

            int tried = 0;
            foreach (var c in cands)
            {
                if (++tried > 60) break;
                var p = new WorldPylon { id = d.id + "_py" + ordinal, x = c.x, z = c.z, feeds = d.id };
                if (ctx.Check(c.area, p).Count > 0) continue;
                Add(cfg, ctx, c.area, p);
                if (MapValidation.PylonReachabilityViolations(cfg).Count > 0)
                {
                    Remove(cfg, ctx, new Placed { area = c.area, pylon = p });
                    continue;
                }
                return new Placed { area = c.area, pylon = p };
            }
            return null;
        }

        private static bool NearPickup(WorldArea a, float x, float z)
        {
            var p = new Vector2(x, z);
            foreach (WorldPartsCache c in a.partsCaches ?? Array.Empty<WorldPartsCache>())
                if (c != null && Vector2.Distance(p, new Vector2(c.x, c.z)) < PickupClearM) return true;
            foreach (WorldRocketCrate c in a.rocketCrates ?? Array.Empty<WorldRocketCrate>())
                if (c != null && Vector2.Distance(p, new Vector2(c.x, c.z)) < PickupClearM) return true;
            foreach (WorldCanister c in a.canisters ?? Array.Empty<WorldCanister>())
                if (c != null && Vector2.Distance(p, new Vector2(c.x, c.z)) < PickupClearM) return true;
            foreach (WorldRepairBay c in a.repairBays ?? Array.Empty<WorldRepairBay>())
                if (c != null && Vector2.Distance(p, new Vector2(c.x, c.z)) < PickupClearM) return true;
            return false;
        }

        /// <summary>Score adjustments (lower is better): flavour bonuses, and later pylons prefer the side of the device away from the first.</summary>
        private static float Flavour(string world, WorldArea a, PylonPlacementRules.Device d, Vector2 pos, List<Placed> mine, PylonPlacementRules.Context ctx)
        {
            float s = 0f;
            WorldArea src = !string.IsNullOrEmpty(a.overlays) && ctx.AreaById(a.overlays) != null ? ctx.AreaById(a.overlays) : a;
            if (world == "world2")
            {
                foreach (WorldDeck dk in src.decks ?? Array.Empty<WorldDeck>())
                    if (dk != null && a.WorldRectOf(dk.x, dk.z, dk.w, dk.d).Contains(pos)) { s -= 3f; break; }
                foreach (WorldGrate g in src.grates ?? Array.Empty<WorldGrate>())
                    if (g != null && Vector2.Distance(pos, new Vector2(g.x, g.z)) < 3f) { s -= 3f; break; }
                foreach (WorldSludge sl in src.sludge ?? Array.Empty<WorldSludge>())
                {
                    if (sl == null) continue;
                    Rect r = a.WorldRectOf(sl.x, sl.z, sl.w, sl.d);
                    r.xMin -= 1f; r.yMin -= 1f; r.width += 2f; r.height += 2f;
                    if (SegmentHitsRect(d.pos, pos, r)) { s -= 3f; break; }
                }
            }
            else if (world == "reef")
            {
                foreach (WorldCurrent c in src.currents ?? Array.Empty<WorldCurrent>())
                    if (c != null && a.WorldRectOf(c.x, c.z, c.w, c.d).Contains(pos)) { s -= 3f; break; }
            }
            if (mine.Count > 0)
            {
                Vector2 dir = (pos - d.pos).normalized;
                foreach (Placed pl in mine)
                {
                    Vector2 other = (new Vector2(pl.pylon.x, pl.pylon.z) - d.pos).normalized;
                    s += 4f * (Vector2.Dot(dir, other) + 1f) * 0.5f;
                }
            }
            return s;
        }

        private static bool SegmentHitsRect(Vector2 a, Vector2 b, Rect r)
        {
            float t0 = 0f, t1 = 1f;
            Vector2 d = b - a;
            for (int axis = 0; axis < 2; axis++)
            {
                float p0 = axis == 0 ? a.x : a.y, dd = axis == 0 ? d.x : d.y;
                float lo = axis == 0 ? r.xMin : r.yMin, hi = axis == 0 ? r.xMax : r.yMax;
                if (Mathf.Abs(dd) < 1e-6f) { if (p0 < lo || p0 > hi) return false; continue; }
                float ta = (lo - p0) / dd, tb = (hi - p0) / dd;
                if (ta > tb) { float t = ta; ta = tb; tb = t; }
                t0 = Mathf.Max(t0, ta); t1 = Mathf.Min(t1, tb);
                if (t0 > t1) return false;
            }
            return true;
        }

        // ---------------------------------------------------------------- City move

        /// <summary>City (Lee, 27 Dec 20:36): only a pylon under 10 m WALKING from its relay moves. It goes to the nearest 0.5 m cell of the area it
        /// is authored in that is 10 m on foot from its relay, keeps the MV-1315 cover clearance (centre to cover rect, 1.85 m for a5_rep1 else
        /// 2 m), 2 m from gates and 1.6 m from other pylons (MV1308's rules), and passes the MV-1680 reachability walk. Every other pylon is untouched.</summary>
        private static void MoveCityPylons(WorldConfig cfg, PylonPlacementRules.Context ctx, List<Row> rows,
            Dictionary<string, (float x, float z)> moves, StringBuilder report)
        {
            foreach (WorldArea a in cfg.areas)
            {
                if (a?.pylons == null) continue;
                foreach (WorldPylon p in a.pylons)
                {
                    if (p == null || ctx.DeviceById(p.feeds) == null) continue;
                    if (ctx.Check(a, p).Count == 0) continue; // 10 m on foot already: stays byte-for-byte
                    float need = MapValidation.RequiredPylonCoverClearance(p.feeds);
                    float ox = p.x, oz = p.z;
                    Vector2 from = new Vector2(ox, oz);
                    float bestD = float.MaxValue, bx = ox, bz = oz;
                    bool found = false;
                    float x0 = Mathf.Ceil((a.XMin + CityWallMargin) / Step) * Step, z0 = Mathf.Ceil((a.ZMin + CityWallMargin) / Step) * Step;
                    for (float x = x0; x <= a.XMax - CityWallMargin + 1e-3f; x += Step)
                    for (float z = z0; z <= a.ZMax - CityWallMargin + 1e-3f; z += Step)
                    {
                        float disp = Vector2.Distance(from, new Vector2(x, z));
                        if (disp >= bestD) continue;
                        if (NearPickup(a, x, z)) continue;
                        if (CoverGapPoint(a, x, z) < need - 1e-4f) continue;
                        if (ctx.NearestDoor(a, new Vector2(x, z)) < 2f) continue;
                        if (NearOtherPylon(a, p, x, z)) continue;
                        p.x = x; p.z = z;
                        if (ctx.Check(a, p).Count > 0) continue;
                        if (MapValidation.PylonReachabilityViolations(cfg).Count > 0) continue;
                        bestD = disp; bx = x; bz = z; found = true;
                    }
                    p.x = ox; p.z = oz;
                    if (!found) report.AppendLine($"  CITY: no valid spot for {p.id} in {a.id}; left as authored ({string.Join(" | ", ctx.Check(a, p))})");
                    else { p.x = bx; p.z = bz; moves[p.id] = (bx, bz); }
                }
            }
        }

        private const float CityWallMargin = 1.0f;

        // ---------------------------------------------------------------- City chains (MV-1685)

        /// <summary>For every City relay fed by 2 or more pylons: order them nearest first by distance from the entry area along the
        /// area graph (area-to-area centre distances over the gates, then the straight run from that area's centre to the pylon),
        /// ties by pylon id; the 2nd pylon is chained <c>after</c> the 1st, the 3rd after the 2nd. Deterministic; no other field changes.</summary>
        private static void ChainCityPylons(WorldConfig cfg, PylonPlacementRules.Context ctx, Dictionary<string, string> afters)
        {
            WorldArea entry = Array.Find(cfg.areas, q => q != null && q.IsEntryRole);
            if (entry == null) return;
            var center = new Dictionary<string, Vector2>();
            foreach (WorldArea a in cfg.areas) if (a != null) center[a.id] = new Vector2((a.XMin + a.XMax) * 0.5f, (a.ZMin + a.ZMax) * 0.5f);
            var dist = new Dictionary<string, float> { [entry.id] = 0f };
            var open = new List<string> { entry.id };
            while (open.Count > 0)
            {
                open.Sort((l, r) => dist[l] != dist[r] ? dist[l].CompareTo(dist[r]) : string.CompareOrdinal(l, r));
                string cur = open[0]; open.RemoveAt(0);
                foreach (WorldGate g in cfg.gates ?? Array.Empty<WorldGate>())
                {
                    if (g?.from == null || g.to == null) continue;
                    string other = g.from.area == cur ? g.to.area : g.to.area == cur ? g.from.area : null;
                    if (other == null || !center.ContainsKey(other)) continue;
                    float nd = dist[cur] + Vector2.Distance(center[cur], center[other]);
                    if (dist.TryGetValue(other, out float old) && old <= nd) continue;
                    dist[other] = nd;
                    if (!open.Contains(other)) open.Add(other);
                }
            }

            var byRelay = new Dictionary<string, List<(WorldPylon p, float d)>>();
            foreach (WorldArea a in cfg.areas)
            {
                if (a?.pylons == null) continue;
                foreach (WorldPylon p in a.pylons)
                {
                    PylonPlacementRules.Device dev = p == null ? null : ctx.DeviceById(p.feeds);
                    if (dev == null || dev.kind != "replicator") continue;
                    float d = (dist.TryGetValue(a.id, out float ad) ? ad : 9999f) + Vector2.Distance(center[a.id], new Vector2(p.x, p.z));
                    if (!byRelay.TryGetValue(p.feeds, out var list)) byRelay[p.feeds] = list = new List<(WorldPylon, float)>();
                    list.Add((p, d));
                }
            }
            foreach (var kv in byRelay)
            {
                if (kv.Value.Count < 2) continue;
                kv.Value.Sort((l, r) => l.d != r.d ? l.d.CompareTo(r.d) : string.CompareOrdinal(l.p.id, r.p.id));
                kv.Value[0].p.after = "";
                for (int i = 1; i < kv.Value.Count; i++)
                {
                    kv.Value[i].p.after = kv.Value[i - 1].p.id;
                    afters[kv.Value[i].p.id] = kv.Value[i].p.after;
                }
            }
        }

        /// <summary>Writes <c>"after": "id"</c> into each named pylon object (replacing an existing value), touching nothing else.</summary>
        private static string PatchAfter(string text, Dictionary<string, string> afters)
        {
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            var ids = new List<string>(afters.Keys);
            ids.Sort(string.CompareOrdinal);
            foreach (string pid in ids)
            {
                Match m = Regex.Match(text, "\"id\"\\s*:\\s*\"" + Regex.Escape(pid) + "\"");
                if (!m.Success) throw new InvalidOperationException("pylon " + pid + " not found for chain patching");
                int objStart = text.LastIndexOf('{', m.Index);
                int objEnd = MatchClose(text, objStart);
                string obj = text.Substring(objStart, objEnd - objStart + 1);
                Match ex = Regex.Match(obj, "\"after\"\\s*:\\s*\"([^\"]*)\"");
                if (ex.Success)
                {
                    text = text.Substring(0, objStart + ex.Groups[1].Index) + afters[pid] + text.Substring(objStart + ex.Groups[1].Index + ex.Groups[1].Length);
                    continue;
                }
                Match fm = Regex.Match(obj, "\"feeds\"\\s*:\\s*\"[^\"]*\"");
                if (!fm.Success) throw new InvalidOperationException("pylon " + pid + " has no feeds to chain after");
                int lineStart = obj.LastIndexOf('\n', fm.Index) + 1;
                string lead = obj.Substring(lineStart, fm.Index - lineStart);
                string sep = string.IsNullOrWhiteSpace(lead) && lineStart > 0 ? nl + lead : " ";
                text = text.Insert(objStart + fm.Index + fm.Length, "," + sep + "\"after\": \"" + afters[pid] + "\"");
            }
            return text;
        }

        /// <summary>MV-1686: writes <c>"guns": ["laser"]</c> into each named pylon object (replacing an existing array), touching nothing else.
        /// An empty list removes nothing and adds nothing (no guns is the default).</summary>
        private static string PatchGuns(string text, Dictionary<string, string[]> guns)
        {
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            var ids = new List<string>(guns.Keys);
            ids.Sort(string.CompareOrdinal);
            foreach (string pid in ids)
            {
                string[] g = guns[pid];
                if (g.Length == 0) continue;
                string arr = "[" + string.Join(", ", Array.ConvertAll(g, x => "\"" + x + "\"")) + "]";
                Match m = Regex.Match(text, "\"id\"\\s*:\\s*\"" + Regex.Escape(pid) + "\"");
                if (!m.Success) throw new InvalidOperationException("pylon " + pid + " not found for gun patching");
                int objStart = text.LastIndexOf('{', m.Index);
                int objEnd = MatchClose(text, objStart);
                string obj = text.Substring(objStart, objEnd - objStart + 1);
                Match ex = Regex.Match(obj, "\"guns\"\\s*:\\s*\\[[^\\]]*\\]");
                if (ex.Success)
                {
                    int vs = objStart + ex.Index + ex.Value.IndexOf('[');
                    text = text.Substring(0, vs) + arr + text.Substring(objStart + ex.Index + ex.Length);
                    continue;
                }
                Match fm = Regex.Match(obj, "\"feeds\"\\s*:\\s*\"[^\"]*\"");
                if (!fm.Success) throw new InvalidOperationException("pylon " + pid + " has no feeds to add guns after");
                int lineStart = obj.LastIndexOf('\n', fm.Index) + 1;
                string lead = obj.Substring(lineStart, fm.Index - lineStart);
                string sep = string.IsNullOrWhiteSpace(lead) && lineStart > 0 ? nl + lead : " ";
                text = text.Insert(objStart + fm.Index + fm.Length, "," + sep + "\"guns\": " + arr);
            }
            return text;
        }

        // ---------------------------------------------------------------- Reef drift (MV-1685)

        /// <summary>A Reef pylon on a current lane drifts, so BOTH ends of its span must pass the placement rules. One that fails moves to
        /// the nearest 0.5 m lane spot (any lane of its own area) whose own spot and both span ends pass, keeping id and feeds.</summary>
        private static void RelocateReefDrift(WorldConfig cfg, PylonPlacementRules.Context ctx, Dictionary<string, List<WorldPylon>> placedByArea,
            Dictionary<string, (float x, float z)> moves, StringBuilder report)
        {
            int baseline = MapValidation.PylonReachabilityViolations(cfg).Count;
            foreach (WorldArea a in cfg.areas)
            {
                if (a?.pylons == null) continue;
                foreach (WorldPylon p in a.pylons)
                {
                    if (p == null || ctx.DeviceById(p.feeds) == null) continue;
                    if (!PylonDrift.TryLane(a, p.x, p.z, out _, out _, out _, out _)) continue;
                    if (DriftSpanOk(ctx, a, p)) continue;
                    float ox = p.x, oz = p.z, bestD = float.MaxValue, bx = ox, bz = oz;
                    bool found = false;
                    foreach (WorldCurrent c in a.currents)
                    {
                        if (c == null) continue;
                        Rect r = a.WorldRectOf(c.x, c.z, c.w, c.d);
                        for (float x = Mathf.Ceil(r.xMin / Step) * Step; x <= r.xMax; x += Step)
                        for (float z = Mathf.Ceil(r.yMin / Step) * Step; z <= r.yMax; z += Step)
                        {
                            float disp = Vector2.Distance(new Vector2(ox, oz), new Vector2(x, z));
                            if (disp >= bestD || NearPickup(a, x, z)) continue;
                            p.x = x; p.z = z;
                            if (!DriftSpanOk(ctx, a, p) || !PylonDrift.TryLane(a, x, z, out _, out _, out _, out _)) continue;
                            if (MapValidation.PylonReachabilityViolations(cfg).Count > baseline) continue;
                            bestD = disp; bx = x; bz = z; found = true;
                        }
                    }
                    p.x = ox; p.z = oz;
                    if (!found)
                    {
                        // No lane of this area has a span clear of cover/walls/sludge, so this pylon cannot drift: it goes to the nearest
                        // valid spot OFF every lane (it then stands still, like any pylon on no lane). Id and feeds are kept.
                        string why = DriftWhy(ctx, a, p);
                        float x0 = Mathf.Ceil((a.XMin + WallMargin) / Step) * Step, z0 = Mathf.Ceil((a.ZMin + WallMargin) / Step) * Step;
                        for (float x = x0; x <= a.XMax - WallMargin; x += Step)
                        for (float z = z0; z <= a.ZMax - WallMargin; z += Step)
                        {
                            float disp = Vector2.Distance(new Vector2(ox, oz), new Vector2(x, z));
                            if (disp >= bestD || NearPickup(a, x, z) || PylonDrift.TryLane(a, x, z, out _, out _, out _, out _)) continue;
                            p.x = x; p.z = z;
                            if (!ctx.GeometryOk(a, p, false) || ctx.Check(a, p).Count > 0) continue;
                            if (MapValidation.PylonReachabilityViolations(cfg).Count > baseline) continue;
                            bestD = disp; bx = x; bz = z; found = true;
                        }
                        p.x = ox; p.z = oz;
                        report.AppendLine(found
                            ? $"  REEF: {p.id} in {a.id} cannot drift on any lane ({why}); moved off the lanes to {F(bx)},{F(bz)} ({F(bestD)} m)"
                            : $"  REEF: no valid spot for {p.id} in {a.id}; left as authored ({why})");
                        if (!found) continue;
                    }
                    p.x = bx; p.z = bz;
                    if (!placedByArea.ContainsKey(a.id)) moves[p.id] = (bx, bz);
                }
            }
        }

        private static string DriftWhy(PylonPlacementRules.Context ctx, WorldArea a, WorldPylon p)
        {
            PylonDrift.TryLane(a, p.x, p.z, out bool alongX, out float lo, out float hi, out _);
            float ox = p.x, oz = p.z;
            var sb = new StringBuilder();
            try
            {
                foreach (float end in new[] { lo, hi })
                {
                    if (alongX) p.x = end; else p.z = end;
                    sb.Append($"[end {F(p.x)},{F(p.z)}: {string.Join(" | ", ctx.Check(a, p))}] ");
                }
            }
            finally { p.x = ox; p.z = oz; }
            return sb.ToString();
        }

        private static bool DriftSpanOk(PylonPlacementRules.Context ctx, WorldArea a, WorldPylon p)
        {
            if (!PylonDrift.TryLane(a, p.x, p.z, out bool alongX, out float lo, out float hi, out _)) return ctx.Check(a, p).Count == 0;
            float ox = p.x, oz = p.z;
            try
            {
                if (ctx.Check(a, p).Count > 0) return false;
                foreach (float end in new[] { lo, hi })
                {
                    if (alongX) p.x = end; else p.z = end;
                    if (ctx.Check(a, p).Count > 0) return false;
                }
                return true;
            }
            finally { p.x = ox; p.z = oz; }
        }

        private static float CoverGapPoint(WorldArea a, float x, float z)
        {
            float worst = 9999f;
            foreach (WorldCover c in a.cover ?? Array.Empty<WorldCover>())
            {
                if (c == null) continue;
                float dx = Mathf.Max(0f, Mathf.Max(c.x - c.width * 0.5f - x, x - (c.x + c.width * 0.5f)));
                float dz = Mathf.Max(0f, Mathf.Max(c.z - c.depth * 0.5f - z, z - (c.z + c.depth * 0.5f)));
                worst = Mathf.Min(worst, Mathf.Sqrt(dx * dx + dz * dz));
            }
            return worst;
        }

        private static bool NearOtherPylon(WorldArea a, WorldPylon self, float x, float z)
        {
            foreach (WorldPylon o in a.pylons ?? Array.Empty<WorldPylon>())
                if (o != null && !ReferenceEquals(o, self) && Vector2.Distance(new Vector2(x, z), new Vector2(o.x, o.z)) < 1.6f) return true;
            return false;
        }

        // ---------------------------------------------------------------- CSV

        private static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        private static void WriteCsv(string path, string world, List<Row> rows, bool withAfter, bool withGuns = false)
        {
            var sb = new StringBuilder("world,area,pylonId,feeds,x,z,walkingM,straightM,moved" + (withAfter ? ",after" : "") + (withGuns ? ",guns" : "") + "\r\n");
            foreach (Row r in rows)
            {
                if (r.hand) sb.Append($"{world},{r.area},NEEDS HAND PLACEMENT,{r.feeds},,,,,{(withAfter ? "," : "")}{(withGuns ? "," : "")}\r\n");
                else sb.Append($"{world},{r.area},{r.pylonId},{r.feeds},{F(r.x)},{F(r.z)},{F(r.walking)},{F(r.straight)},{(r.moved ? 1 : 0)}{(withAfter ? "," + r.after : "")}{(withGuns ? "," + r.guns : "")}\r\n");
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        // ---------------------------------------------------------------- JSON text patching (only pylons change; nothing else is rewritten)

        private static string Patch(string text, WorldConfig cfg, Dictionary<string, List<WorldPylon>> placedByArea,
            Dictionary<string, (float x, float z)> moves)
        {
            if (placedByArea.Count == 0 && moves.Count == 0) return text;
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            int areasKey = text.IndexOf("\"areas\"", StringComparison.Ordinal);
            int arrStart = text.IndexOf('[', areasKey);
            var spans = new List<(int start, int end)>();
            int i = arrStart + 1;
            while (true)
            {
                i = NextNonSpace(text, i);
                if (text[i] == ']') break;
                if (text[i] == ',') { i++; continue; }
                int end = MatchClose(text, i);
                spans.Add((i, end));
                i = end + 1;
            }

            var edits = new List<(int pos, int removeLen, string insert)>();
            foreach ((int start, int end) in spans)
            {
                string areaId = Regex.Match(text.Substring(start, Math.Min(400, end - start)), "\"id\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
                if (placedByArea.ContainsKey(areaId))
                {
                    WorldArea pa = Array.Find(cfg.areas, q => q != null && q.id == areaId);
                    WorldPylon[] list = pa.pylons;
                    int existing = FindKey(text, start, end, "pylons");
                    // indentation follows the file: the area's own indent, its keys one unit deeper, the pylon fields two
                    int lineStart = text.LastIndexOf('\n', start) + 1;
                    string areaIndent = text.Substring(lineStart, start - lineStart);
                    int firstKey = NextNonSpace(text, start + 1);
                    int keyLineStart = text.LastIndexOf('\n', firstKey) + 1;
                    string keyIndent = text.Substring(keyLineStart, firstKey - keyLineStart);
                    string unit = keyIndent.Length > areaIndent.Length ? keyIndent.Substring(areaIndent.Length) : " ";
                    string i1 = keyIndent, i2 = keyIndent + unit, i3 = keyIndent + unit + unit;
                    var sb = new StringBuilder();
                    sb.Append("[").Append(nl);
                    for (int k = 0; k < list.Length; k++)
                    {
                        WorldPylon p = list[k];
                        sb.Append(i2).Append("{").Append(nl)
                          .Append(i3).Append("\"id\": \"").Append(p.id).Append("\",").Append(nl)
                          .Append(i3).Append("\"x\": ").Append(F(p.x)).Append(',').Append(nl)
                          .Append(i3).Append("\"z\": ").Append(F(p.z)).Append(',').Append(nl)
                          .Append(i3).Append("\"feeds\": \"").Append(p.feeds).Append('"').Append(nl)
                          .Append(i2).Append("}").Append(k < list.Length - 1 ? "," : "").Append(nl);
                    }
                    sb.Append(i1).Append("]");
                    if (existing >= 0)
                    {
                        int vs = text.IndexOf('[', existing);
                        edits.Add((vs, MatchClose(text, vs) - vs + 1, sb.ToString()));
                    }
                    else
                    {
                        int back = end - 1;
                        while (char.IsWhiteSpace(text[back])) back--;
                        edits.Add((back + 1, 0, "," + nl + i1 + "\"pylons\": " + sb));
                    }
                }
                if (moves.Count > 0)
                {
                    WorldArea a = Array.Find(cfg.areas, q => q != null && q.id == areaId);
                    foreach (WorldPylon p in a?.pylons ?? Array.Empty<WorldPylon>())
                    {
                        if (p == null || !moves.ContainsKey(p.id)) continue;
                        int idAt = text.IndexOf("\"id\": \"" + p.id + "\"", start, end - start, StringComparison.Ordinal);
                        if (idAt < 0) throw new InvalidOperationException("pylon " + p.id + " not found for patching");
                        int objEnd = text.IndexOf('}', idAt);
                        Match mx = Regex.Match(text.Substring(idAt, objEnd - idAt), "\"x\"\\s*:\\s*(-?[0-9.eE+-]+)");
                        Match mz = Regex.Match(text.Substring(idAt, objEnd - idAt), "\"z\"\\s*:\\s*(-?[0-9.eE+-]+)");
                        edits.Add((idAt + mx.Groups[1].Index, mx.Groups[1].Length, F(p.x)));
                        edits.Add((idAt + mz.Groups[1].Index, mz.Groups[1].Length, F(p.z)));
                    }
                }
            }
            edits.Sort((a, b) => b.pos.CompareTo(a.pos));
            var outText = new StringBuilder(text);
            foreach (var e in edits) { outText.Remove(e.pos, e.removeLen); outText.Insert(e.pos, e.insert); }
            return outText.ToString();
        }

        private static int NextNonSpace(string t, int i) { while (char.IsWhiteSpace(t[i])) i++; return i; }

        /// <summary>Index of the brace / bracket matching the opener at <paramref name="open"/> (string-aware).</summary>
        private static int MatchClose(string t, int open)
        {
            int depth = 0;
            bool inStr = false;
            for (int i = open; i < t.Length; i++)
            {
                char c = t[i];
                if (inStr) { if (c == '\\') i++; else if (c == '"') inStr = false; continue; }
                if (c == '"') inStr = true;
                else if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']') { depth--; if (depth == 0) return i; }
            }
            throw new InvalidOperationException("unbalanced JSON");
        }

        /// <summary>Start index of the value of a depth-1 key inside the object spanning [start, end], or -1.</summary>
        private static int FindKey(string t, int start, int end, string key)
        {
            int depth = 0;
            bool inStr = false;
            for (int i = start; i <= end; i++)
            {
                char c = t[i];
                if (inStr) { if (c == '\\') i++; else if (c == '"') inStr = false; continue; }
                if (c == '"')
                {
                    if (depth == 1 && string.CompareOrdinal(t, i + 1, key, 0, key.Length) == 0 && t[i + 1 + key.Length] == '"')
                        return i;
                    inStr = true;
                }
                else if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']') depth--;
            }
            return -1;
        }
    }
}
