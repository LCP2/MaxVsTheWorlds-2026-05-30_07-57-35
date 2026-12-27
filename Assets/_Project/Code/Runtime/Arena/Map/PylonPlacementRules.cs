using System;
using System.Collections.Generic;
using UnityEngine;

namespace MaxWorlds.Arena
{
    /// <summary>
    /// MV-1684: where a device's pylon may stand. One static check per pylon that returns the reasons it fails (empty =
    /// valid), shared by <see cref="MapValidation.ValidateWorldConfig"/> (the content gate every shipped config passes) and
    /// the Editor-only PylonPlacer (which proposes positions from the same rules, so a proposal cannot disagree with the gate).
    ///
    /// A pylon feeds a device (shed, replicator/relay, cradle). Taking one is meant to be a separate trip, so:
    ///   1. WALKING distance from the device's foot is at least <see cref="MinWalkingM"/>, measured on
    ///      <see cref="ZoneRouteGrid"/> (the robots' own path grid; cover only). Straight line is a lower bound on walking
    ///      distance, so a pylon at least 10 m away in a straight line passes without a path solve. For a pylon in another area
    ///      the walk goes through the resolved door of each gate on the way (never one area's own <c>pos</c>).
    ///   2. Its 2.6 x 2.6 m footprint clears every cover piece and every wall of its area by at least 1.6 m.
    ///   3. At least 2 m from every gate mouth of its area; not on sludge.
    ///   4. At least 8 m (straight line) from every other pylon in the world.
    ///   5. Never nearer (straight line) to another device than to its own, unless it stays at least
///      <see cref="CrowdedWalkingM"/> by walking distance from every device it does not feed (Lee, 27 Dec: crowded areas).
    /// A pylon whose <c>feeds</c> is not a device (a boss, or nothing) is outside these rules: the ticket is about devices.
    /// </summary>
    public static class PylonPlacementRules
    {
        public const float MinWalkingM = 10f;
        public const float FootprintM = 2.6f;
        public const float MinCoverWallClearanceM = 1.6f;
        public const float MinGateMouthM = 2f;
        public const float MinPylonSeparationM = 8f;
        public const float CrowdedWalkingM = 6f;
        /// <summary>City only (<see cref="WorldConfig.pylonCoverRelaxed"/>): the pylon's centre this far from every cover rect.</summary>
        public const float CityCentreCoverM = 0.85f;

        /// <summary>One device a pylon can feed: a shed, a replicator (City: relay) or a cradle.</summary>
        public sealed class Device
        {
            public string id;
            public string area;
            public Vector2 pos;
            public string kind;
        }

        private sealed class Door
        {
            public string gate;
            public string areaA, areaB;
            public Vector2 pos;
        }

        /// <summary>Everything the rules need about one <see cref="WorldConfig"/>, built once and reused for every pylon.</summary>
        public sealed class Context
        {
            private readonly WorldConfig _cfg;
            private readonly Dictionary<string, WorldArea> _areas = new Dictionary<string, WorldArea>();
            private readonly Dictionary<string, Device> _devices = new Dictionary<string, Device>();
            private readonly List<Device> _deviceList = new List<Device>();
            private readonly List<WorldPylon> _pylons = new List<WorldPylon>();
            private readonly List<Door> _doors = new List<Door>();
            private readonly Dictionary<string, ZoneRouteGrid.WalkMeasure> _measures = new Dictionary<string, ZoneRouteGrid.WalkMeasure>();

            internal Context(WorldConfig cfg)
            {
                _cfg = cfg;
                foreach (WorldArea a in cfg.areas)
                {
                    if (a == null) continue;
                    _areas[a.id] = a;
                    WorldShed[] sheds = a.Sheds();
                    for (int i = 0; i < sheds.Length; i++)
                        AddDevice(a.ShedId(i, sheds.Length), a.id, new Vector2(sheds[i].x, sheds[i].z), "shed");
                    if (a.replicators != null)
                        foreach (WorldReplicator r in a.replicators)
                            if (r != null && !string.IsNullOrEmpty(r.id)) AddDevice(r.id, a.id, new Vector2(r.x, r.z), "replicator");
                    if (a.cradles != null)
                        foreach (WorldCradle c in a.cradles)
                            if (c != null && !string.IsNullOrEmpty(c.id)) AddDevice(c.id, a.id, new Vector2(c.x, c.z), "cradle");
                    if (a.pylons != null)
                        foreach (WorldPylon p in a.pylons) if (p != null) _pylons.Add(p);
                }

                foreach (WorldGate g in cfg.gates ?? Array.Empty<WorldGate>())
                {
                    if (g?.from == null || g.to == null) continue;
                    if (!_areas.TryGetValue(g.from.area ?? "", out WorldArea fa) || !_areas.TryGetValue(g.to.area ?? "", out WorldArea ta)) continue;
                    if (!WallEnums.TryParse(g.from.wall, out Wall fw) || !WallEnums.TryParse(g.to.wall, out Wall tw)) continue;
                    WorldMapLoader.ResolveDoorPosition(fa, fw, g.from.pos, ta, tw, g.to.pos, out float gx, out float gz);
                    _doors.Add(new Door { gate = g.id, areaA = fa.id, areaB = ta.id, pos = new Vector2(gx, gz) });
                }
            }

            private void AddDevice(string id, string area, Vector2 pos, string kind)
            {
                var d = new Device { id = id, area = area, pos = pos, kind = kind };
                _devices[id] = d;
                _deviceList.Add(d);
            }

            public IReadOnlyList<Device> Devices => _deviceList;

            public Device DeviceById(string id) => !string.IsNullOrEmpty(id) && _devices.TryGetValue(id, out Device d) ? d : null;

            public WorldArea AreaById(string id) => id != null && _areas.TryGetValue(id, out WorldArea a) ? a : null;

            /// <summary>A pylon added to the config after this context was built (the placer does this as it goes).</summary>
            public void Register(WorldPylon p) { if (p != null && !_pylons.Contains(p)) _pylons.Add(p); }

            public void Unregister(WorldPylon p) { _pylons.Remove(p); }

            /// <summary>Smallest gap in metres from a 2.6 m footprint centred at <paramref name="pos"/> to any cover piece of the area (large when none).</summary>
            public float CoverGap(WorldArea area, Vector2 pos)
            {
                WorldArea src = !string.IsNullOrEmpty(area.overlays) && _areas.TryGetValue(area.overlays, out WorldArea t) ? t : area;
                float half = _cfg.pylonCoverRelaxed ? 0f : FootprintM * 0.5f;
                var foot = new Rect(pos.x - half, pos.y - half, half * 2f, half * 2f);
                float worst = 9999f;
                foreach ((string id, Rect fp) c in CoverOf(src)) worst = Mathf.Min(worst, RectGap(foot, c.fp));
                return worst;
            }

            /// <summary>Walking measure of one area's floor: its authored cover (an overlay area shares its target's), nothing else.</summary>
            public ZoneRouteGrid.WalkMeasure MeasureOf(WorldArea area)
            {
                if (_measures.TryGetValue(area.id, out ZoneRouteGrid.WalkMeasure cached)) return cached;
                WorldArea src = !string.IsNullOrEmpty(area.overlays) && _areas.TryGetValue(area.overlays, out WorldArea t) ? t : area;
                var ents = new List<MapEntity>();
                foreach (WorldCover c in src.cover ?? Array.Empty<WorldCover>())
                {
                    if (c == null) continue;
                    ents.Add(new MapEntity
                    {
                        id = c.id, kind = "cover", x = c.x, z = c.z, width = c.width, height = c.height, depth = c.depth,
                        shape = c.shape, dressing = c.dressing, coverKind = c.coverKind, corner = c.corner, hp = c.hp,
                    });
                }
                Vector2 centre = area.CenterXz;
                var zone = new MapZone { id = area.id, x = centre.x, z = centre.y, width = area.size.w, depth = area.size.d };
                var m = ZoneRouteGrid.BuildMeasure(new MapData { entities = ents.ToArray() }, zone);
                _measures[area.id] = m;
                return m;
            }

            /// <summary>The reasons <paramref name="p"/> (standing in <paramref name="area"/>) fails the placement rules; empty = valid.</summary>
            public List<string> Check(WorldArea area, WorldPylon p)
            {
                List<string> reasons = CheckGeometry(area, p);
                Device own = DeviceById(p?.feeds);
                if (own == null) return reasons;

                var pos = new Vector2(p.x, p.z);
                if (Vector2.Distance(pos, own.pos) < MinWalkingM)
                {
                    float? w = Walking(area, pos, own, MinWalkingM);
                    float straight = Vector2.Distance(pos, own.pos);
                    if (w.HasValue && w.Value < MinWalkingM)
                        reasons.Insert(0, $"walking-distance rule: {w.Value:0.##} m on foot to {own.id}, needs at least {MinWalkingM:0.##} m ({w.Value:0.##})");
                    else if (!w.HasValue)
                        reasons.Insert(0, $"walking-distance rule: no walking route found to {own.id} and only {straight:0.##} m in a straight line, needs at least {MinWalkingM:0.##} m ({straight:0.##})");
                }
                return reasons;
            }

            /// <summary>Every rule except walking distance (cover, walls, gate mouths, sludge, pylon spacing, nearest device).</summary>
            public List<string> CheckGeometry(WorldArea area, WorldPylon p)
            {
                var reasons = new List<string>();
                Geometry(area, p, reasons);
                return reasons;
            }

            /// <summary>True when <see cref="CheckGeometry"/> would return nothing (no strings built; the placer calls this per candidate).</summary>
            public bool GeometryOk(WorldArea area, WorldPylon p, bool strictOwn = false) => Geometry(area, p, null, strictOwn);

            /// <summary>Straight-line distance from <paramref name="pos"/> to the nearest gate mouth of <paramref name="area"/> (large when it has none).</summary>
            public float NearestDoor(WorldArea area, Vector2 pos)
            {
                float best = 9999f;
                foreach (Door d in _doors)
                    if (d.areaA == area.id || d.areaB == area.id) best = Mathf.Min(best, Vector2.Distance(pos, d.pos));
                return best;
            }

            /// <summary>The areas joined to <paramref name="areaId"/> by a gate (either direction), in gate order, no duplicates.</summary>
            public List<string> Neighbours(string areaId)
            {
                var r = new List<string>();
                foreach (Door d in _doors)
                {
                    string o = d.areaA == areaId ? d.areaB : d.areaB == areaId ? d.areaA : null;
                    if (o != null && o != areaId && !r.Contains(o)) r.Add(o);
                }
                return r;
            }

            /// <summary>Shortest walking distance (any bound) from <paramref name="from"/> in <paramref name="area"/> to the device; null if no route.</summary>
            public float? WalkingAny(WorldArea area, Vector2 from, Device dev) => Walking(area, from, dev, float.MaxValue);

            private readonly Dictionary<string, List<(string id, Rect fp)>> _cover = new Dictionary<string, List<(string, Rect)>>();

            private List<(string id, Rect fp)> CoverOf(WorldArea src)
            {
                if (_cover.TryGetValue(src.id, out var list)) return list;
                list = new List<(string, Rect)>();
                foreach (WorldCover c in src.cover ?? Array.Empty<WorldCover>())
                {
                    if (c == null) continue;
                    Rect fp = new MapEntity { id = c.id, kind = "cover", x = c.x, z = c.z, width = c.width, height = c.height, depth = c.depth,
                        shape = c.shape, dressing = c.dressing, coverKind = c.coverKind, corner = c.corner }.ToCover().Footprint;
                    list.Add((c.id, fp));
                }
                _cover[src.id] = list;
                return list;
            }

            private bool Geometry(WorldArea area, WorldPylon p, List<string> reasons, bool strictOwn = false)
            {
                Device own = DeviceById(p?.feeds);
                if (own == null || area == null) return true;

                bool ok = true;
                var pos = new Vector2(p.x, p.z);
                float half = FootprintM * 0.5f;
                var foot = new Rect(pos.x - half, pos.y - half, FootprintM, FootprintM);

                float wall = Mathf.Min(Mathf.Min(foot.xMin - area.XMin, area.XMax - foot.xMax), Mathf.Min(foot.yMin - area.ZMin, area.ZMax - foot.yMax));
                if (wall < MinCoverWallClearanceM)
                {
                    ok = false;
                    if (reasons == null) return false;
                    reasons.Add($"wall clearance rule: footprint {wall:0.##} m from the nearest wall, needs at least {MinCoverWallClearanceM:0.##} m ({wall:0.##})");
                }

                WorldArea src = !string.IsNullOrEmpty(area.overlays) && _areas.TryGetValue(area.overlays, out WorldArea t) ? t : area;
                string worstCover = null;
                float worstGap = float.MaxValue;
                foreach ((string id, Rect fp) c in CoverOf(src))
                {
                    float gap = RectGap(foot, c.fp);
                    if (gap < worstGap) { worstGap = gap; worstCover = c.id; }
                }
                float needCover = _cfg.pylonCoverRelaxed ? CityCentreCoverM : MinCoverWallClearanceM;
                if (_cfg.pylonCoverRelaxed)
                {
                    worstGap = float.MaxValue;
                    foreach ((string id, Rect fp) c in CoverOf(src))
                    {
                        float gap = RectGap(new Rect(pos.x, pos.y, 0f, 0f), c.fp);
                        if (gap < worstGap) { worstGap = gap; worstCover = c.id; }
                    }
                }
                if (worstGap < needCover)
                {
                    ok = false;
                    if (reasons == null) return false;
                    reasons.Add($"cover clearance rule: {(_cfg.pylonCoverRelaxed ? "centre" : "footprint")} {worstGap:0.##} m from cover {worstCover}, needs at least {needCover:0.##} m ({worstGap:0.##})");
                }

                foreach (Door d in _doors)
                {
                    if (d.areaA != area.id && d.areaB != area.id) continue;
                    float dist = Vector2.Distance(pos, d.pos);
                    if (dist >= MinGateMouthM) continue;
                    ok = false;
                    if (reasons == null) return false;
                    reasons.Add($"gate mouth rule: {dist:0.##} m from {d.gate}, needs at least {MinGateMouthM:0.##} m ({dist:0.##})");
                }

                foreach (WorldSludge s in src.sludge ?? Array.Empty<WorldSludge>())
                {
                    if (s == null || !src.WorldRectOf(s.x, s.z, s.w, s.d).Overlaps(foot)) continue;
                    ok = false;
                    if (reasons == null) return false;
                    reasons.Add($"sludge rule: footprint is on sludge {s.id}");
                }

                float nearestPylon = float.MaxValue;
                string nearestId = null;
                foreach (WorldPylon o in _pylons)
                {
                    if (ReferenceEquals(o, p)) continue;
                    float dist = Vector2.Distance(pos, new Vector2(o.x, o.z));
                    if (dist < nearestPylon) { nearestPylon = dist; nearestId = o.id; }
                }
                if (nearestPylon < MinPylonSeparationM)
                {
                    ok = false;
                    if (reasons == null) return false;
                    reasons.Add($"pylon spacing rule: {nearestPylon:0.##} m from pylon {nearestId}, needs at least {MinPylonSeparationM:0.##} m ({nearestPylon:0.##})");
                }

                float ownDist = Vector2.Distance(pos, own.pos);
                foreach (Device d in _deviceList)
                {
                    if (d == own) continue;
                    float dist = Vector2.Distance(pos, d.pos);
                    if (dist >= ownDist) continue;
                    if (!strictOwn)
                    {
                        // crowded-area relaxation: nearer another device is fine while at least CrowdedWalkingM on foot from it
                        if (dist >= CrowdedWalkingM) continue;
                        WorldArea da = AreaById(d.area);
                        float? w = da == null ? (float?)null : Walking(area, pos, d, CrowdedWalkingM);
                        if (!w.HasValue || w.Value >= CrowdedWalkingM) continue;
                    }
                    ok = false;
                    if (reasons == null) return false;
                    reasons.Add($"own-device rule: nearer to {d.id} ({dist:0.##} m) than to {own.id} ({ownDist:0.##} m)");
                }
                return ok;
            }

            /// <summary>Shortest walking distance from <paramref name="from"/> (standing in <paramref name="area"/>) to the device's foot,
            /// or null when there is no route at all. A result at or above <paramref name="bound"/> only means "at least that far".
            /// Same area: one path on that floor's grid. Another area: Dijkstra over the gates' resolved doors, each leg measured on
            /// its own area's grid.</summary>
            public float? Walking(WorldArea area, Vector2 from, Device dev, float bound)
            {
                if (area.id == dev.area) return MeasureOf(area).Length(from, dev.pos);

                // nodes: 0 = the pylon, 1 = the device, 2+i = door i
                int n = 2 + _doors.Count;
                var dist = new float[n];
                var done = new bool[n];
                for (int i = 0; i < n; i++) dist[i] = float.PositiveInfinity;
                dist[0] = 0f;
                while (true)
                {
                    int cur = -1;
                    for (int i = 0; i < n; i++) if (!done[i] && !float.IsInfinity(dist[i]) && (cur < 0 || dist[i] < dist[cur])) cur = i;
                    if (cur < 0) return null;
                    if (cur == 1 || dist[cur] >= bound) return dist[cur];
                    done[cur] = true;

                    Vector2 here = NodePos(cur, from, dev);
                    foreach (string aid in NodeAreas(cur, area, dev))
                    {
                        WorldArea a = AreaById(aid);
                        if (a == null) continue;
                        ZoneRouteGrid.WalkMeasure m = MeasureOf(a);
                        for (int j = 0; j < n; j++)
                        {
                            if (done[j] || j == cur) continue;
                            if (!NodeInArea(j, aid, area, dev)) continue;
                            float? leg = m.Length(here, NodePos(j, from, dev));
                            if (leg.HasValue && dist[cur] + leg.Value < dist[j]) dist[j] = dist[cur] + leg.Value;
                        }
                    }
                }
            }

            private Vector2 NodePos(int node, Vector2 from, Device dev) => node == 0 ? from : node == 1 ? dev.pos : _doors[node - 2].pos;

            private IEnumerable<string> NodeAreas(int node, WorldArea pylonArea, Device dev)
            {
                if (node == 0) { yield return pylonArea.id; yield break; }
                if (node == 1) { yield return dev.area; yield break; }
                yield return _doors[node - 2].areaA;
                yield return _doors[node - 2].areaB;
            }

            private bool NodeInArea(int node, string areaId, WorldArea pylonArea, Device dev)
            {
                if (node == 0) return pylonArea.id == areaId;
                if (node == 1) return dev.area == areaId;
                return _doors[node - 2].areaA == areaId || _doors[node - 2].areaB == areaId;
            }
        }

        /// <summary>Build the rule context for one world config.</summary>
        public static Context Begin(WorldConfig cfg) => new Context(cfg);

        /// <summary>Convenience for one-off checks: the reasons <paramref name="p"/> in <paramref name="area"/> fails; empty = valid.</summary>
        public static List<string> Check(WorldConfig cfg, WorldArea area, WorldPylon p) => Begin(cfg).Check(area, p);

        private static float RectGap(Rect a, Rect b)
        {
            float dx = Mathf.Max(0f, Mathf.Max(b.xMin - a.xMax, a.xMin - b.xMax));
            float dz = Mathf.Max(0f, Mathf.Max(b.yMin - a.yMax, a.yMin - b.yMax));
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
