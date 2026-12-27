using System;
using System.Collections.Generic;
using UnityEngine;

namespace MaxWorlds.Arena
{
    /// <summary>
    /// The way around a hedge, inside a single room (MV-476).
    ///
    /// <see cref="MapRoutes"/> answers "which doorway next" and says so out loud that it deliberately
    /// does NOT avoid cover — cover sits inside a room, it was sparse, and a chaser already rounded it
    /// (<see cref="MaxWorlds.Enemies.ObstacleSteering"/>). Areas now hold enough authored hedge to form
    /// a maze, so a beeline inside a room presses into a hedge instead of going round it. This is the
    /// thing that solves THAT, without replacing <see cref="MapRoutes"/>: it rasterises the current
    /// zone's own authored cover onto a coarse grid and runs A* across it, purely to get from wherever
    /// a robot stands to wherever <see cref="MapRoutes"/> says to head next.
    ///
    /// Not a NavMesh — no bake, no GameObject, no physics query, no clock. Just static maths over the
    /// same <see cref="MapData"/> everything else already reads, in the same idiom as
    /// <see cref="MapRoutes"/> itself: fully unit-testable without a single GameObject.
    /// </summary>
    public static class ZoneRouteGrid
    {
        /// <summary>Edge length of one occupancy cell, in metres. Coarse on purpose — this is "does a
        /// body fit here", not sub-metre placement.</summary>
        public const float CellSize = 0.5f;

        /// <summary>How far every obstacle is inflated so a path solved over cell CENTRES is one a
        /// body can actually walk without its edge clipping the real geometry — the widest melee
        /// archetype's own collider radius (Brute, 0.6 m, the same constant
        /// <see cref="MapRoutes.MinGateClearance"/> is derived from). Kept as a fixed number rather
        /// than a live reference for the same reason <c>MapRoutes.MinGateClearance</c> is: this class
        /// stays map maths, and enemy archetypes are Gameplay's concern.</summary>
        public const float ObstacleInflation = 0.6f;

        /// <summary>How many times a zone's occupancy grid has actually been rasterised from the map's
        /// cover entities. The performance claim is "once per zone per invalidation, not once per
        /// robot per frame" — this is how a test says so, the same idiom as <see cref="MapRoutes.Searches"/>.
        /// A* itself still runs fresh per call (the start is a moving robot, so there is nothing to
        /// cache there) — this counts only the expensive part, building the grid.</summary>
        public static int GridBuilds { get; private set; }

        /// <summary>How many times <see cref="ZoneGrid.FindPath"/> has actually run the A* search
        /// (MV-611) — incremented once per call that reaches it (a call resolved by
        /// <see cref="ZoneGrid.LineClear"/> alone never reaches this, so it doesn't count). What proves
        /// a caller is budgeting its re-solves rather than asking fresh every Chase tick — see
        /// <see cref="ZoneRouteBudget"/>.</summary>
        public static int PathSolves { get; private set; }

        private static MapData _solvedFor;
        private static readonly Dictionary<string, ZoneGrid> _grids = new Dictionary<string, ZoneGrid>(8);

        /// <summary>Drop every solved grid. A level that is rebuilt or re-gated has to be re-rasterised
        /// — <see cref="MaxWorlds.Enemies.EnemyNavigation"/> calls this everywhere it calls
        /// <see cref="MapRoutes.Forget"/>, so the two caches never disagree about what the level looks
        /// like right now.</summary>
        public static void Forget()
        {
            _solvedFor = null;
            _grids.Clear();
        }

        /// <summary>
        /// The next point to walk toward, inside <paramref name="zone"/>, to make progress from
        /// <paramref name="from"/> toward <paramref name="target"/> — both read as world XZ (x = world
        /// X, y = world Z, the same convention <see cref="MapRoutes"/> uses). <paramref name="target"/>
        /// need not itself be inside the zone (<see cref="MapRoutes"/> aims a cross-room waypoint
        /// through the wall into the next room on purpose, MV-493) — it is used UNCLAMPED for the
        /// line-of-sight check and as the answer itself; it is only clamped into the zone to pick an
        /// A* goal CELL when the grid solver actually has to route around cover, because a cell index
        /// has to land inside the grid it indexes. The clamp never reaches the return value.
        ///
        /// Returns <paramref name="target"/> unchanged — byte-identical, no clamp, no grid built at all
        /// — when nothing authored in this zone stands between the two points: decision #5, a solved
        /// path must never add a detour on open ground, and MV-493's fix on top of it, a robot must
        /// never be aimed at the wall line it is meant to walk through.
        ///
        /// Returns null when the zone's grid has no route at all between the two points — a sealed
        /// pocket, or a target buried inside inflated cover. The caller falls back to today's direct
        /// steering (decision #10); this class never keeps a robot waiting and never invents a point to
        /// send it to that isn't actually reachable.
        /// </summary>
        public static Vector2? NextStep(MapData map, MapZone zone, Vector2 from, Vector2 target)
        {
            if (map == null || zone == null) return null;

            ZoneGrid grid = GetOrBuild(map, zone);
            if (grid == null) return null;

            if (grid.LineClear(from, target)) return target;

            // Only reached when cover is actually in the way: pick the in-zone cell nearest the
            // doorway mouth (or wherever target actually sits) to route the A* search at — never the
            // through-doorway target itself, which by construction sits outside this zone.
            Vector3 clamped = zone.Clamp(new Vector3(target.x, 0f, target.y), 0f);
            var approach = new Vector2(clamped.x, clamped.z);

            PathSolves++;
            List<Vector2Int> path = grid.FindPath(from, approach);
            if (path == null || path.Count == 0) return null;

            Vector2Int stepCell = path.Count > 1 ? path[1] : path[0];
            return grid.CellCenter(stepCell);
        }

        /// <summary>MV-1684: a zone's walking distances, measured on the robots' own occupancy grid. Built once per zone and
        /// kept by the caller (it never touches the static per-map cache above, so a placement check made at load time
        /// cannot invalidate the grids a running game has already solved). Nothing here changes how a robot paths.</summary>
        public sealed class WalkMeasure
        {
            private readonly ZoneGrid _grid;
            private WalkMeasure(ZoneGrid grid) { _grid = grid; }
            internal static WalkMeasure Build(MapData map, MapZone zone) => new WalkMeasure(ZoneGrid.Build(map, zone));

            /// <summary>Walking distance in metres from <paramref name="from"/> to <paramref name="to"/> (world XZ) inside the
            /// zone: the straight line when nothing blocks it, else the length of the A* path. Null when no route exists.</summary>
            public float? Length(Vector2 from, Vector2 to) => _grid.PathLength(from, to);

            /// <summary>Walking distance from <paramref name="from"/> to every cell centre in one pass (index = row * cols + col);
            /// <see cref="At"/> reads it back. Unreachable cells hold +infinity.</summary>
            public float[] Field(Vector2 from) => _grid.DistanceField(from);

            public float At(float[] field, Vector2 world) => _grid.FieldAt(field, world);

            public bool Blocked(Vector2 world) => _grid.IsBlockedAt(world);
        }

        /// <summary>MV-1684: rasterise <paramref name="zone"/>'s cover from <paramref name="map"/> (cover, replicators, pylons
        /// and parts caches that stand inside it) into a <see cref="WalkMeasure"/>.</summary>
        public static WalkMeasure BuildMeasure(MapData map, MapZone zone) => WalkMeasure.Build(map, zone);

        private static ZoneGrid GetOrBuild(MapData map, MapZone zone)
        {
            if (!ReferenceEquals(_solvedFor, map))
            {
                _grids.Clear();
                _solvedFor = map;
            }

            if (_grids.TryGetValue(zone.id, out ZoneGrid grid)) return grid;

            grid = ZoneGrid.Build(map, zone);
            _grids[zone.id] = grid;
            GridBuilds++;
            return grid;
        }

        /// <summary>One zone's rasterised cover, and the A* over it. Everything here is plain arrays
        /// and value maths — no GameObject ever enters this class.</summary>
        private sealed class ZoneGrid
        {
            private const float Sqrt2 = 1.41421356f;

            private readonly int _cols;
            private readonly int _rows;
            private readonly float _originX;
            private readonly float _originZ;
            private readonly bool[] _blocked;

            /// <summary>MV-611: reused across every <see cref="FindPath"/> call on this instance instead
            /// of allocated fresh each time — a robot navigating around this zone's own cover called
            /// FindPath every single Chase tick pre-fix, each call allocating ~15 KB of scratch
            /// (<c>CellSize = 0.5f</c> makes a 20x24 m room 1920 cells) that became garbage the instant
            /// the method returned. Sized once, in <see cref="Build"/>, and never resized after — this
            /// instance's own <see cref="_cols"/>/<see cref="_rows"/> never change once built.</summary>
            private readonly float[] _gScoreScratch;
            private readonly int[] _cameFromScratch;
            private readonly bool[] _visitedScratch;

            private ZoneGrid(int cols, int rows, float originX, float originZ, bool[] blocked)
            {
                _cols = cols; _rows = rows; _originX = originX; _originZ = originZ; _blocked = blocked;
                int count = cols * rows;
                _gScoreScratch = new float[count];
                _cameFromScratch = new int[count];
                _visitedScratch = new bool[count];
            }

            public static ZoneGrid Build(MapData map, MapZone zone)
            {
                int cols = Mathf.Max(1, Mathf.CeilToInt(zone.width / CellSize));
                int rows = Mathf.Max(1, Mathf.CeilToInt(zone.depth / CellSize));
                var blocked = new bool[cols * rows];
                var grid = new ZoneGrid(cols, rows, zone.XMin, zone.ZMin, blocked);

                if (map.entities != null)
                {
                    foreach (MapEntity e in map.entities)
                    {
                        if (e == null) continue;
                        // MV-1501: a relay, pylon or Parts Cache is robot-proof too - a robot may not walk through
                        // it, so the route must go round it (the relay's own slot is outside its footprint).
                        bool body = e.Kind == EntityKind.Replicator || e.Kind == EntityKind.Pylon || e.Kind == EntityKind.PartsCache;
                        if (e.Kind != EntityKind.Cover && !body) continue;
                        if (e.broken) continue;   // MV-1298: a broken destructible piece no longer blocks
                        if (!zone.Contains(e.x, e.z)) continue;   // cover sits inside a room (MapRoutes)

                        Rect fp = body
                            ? new Rect(e.x - e.width * 0.5f, e.z - e.depth * 0.5f, e.width, e.depth)
                            : e.ToCover().Footprint;
                        var inflated = new Rect(
                            fp.xMin - ObstacleInflation, fp.yMin - ObstacleInflation,
                            fp.width + ObstacleInflation * 2f, fp.height + ObstacleInflation * 2f);

                        grid.Rasterise(inflated);
                    }
                }

                return grid;
            }

            private void Rasterise(Rect inflated)
            {
                for (int row = 0; row < _rows; row++)
                for (int col = 0; col < _cols; col++)
                {
                    if (_blocked[Index(col, row)]) continue;
                    if (inflated.Contains(CellCenter(new Vector2Int(col, row)))) _blocked[Index(col, row)] = true;
                }
            }

            public Vector2 CellCenter(Vector2Int cell) =>
                new Vector2(_originX + (cell.x + 0.5f) * CellSize, _originZ + (cell.y + 0.5f) * CellSize);

            private Vector2Int CellOf(Vector2 world)
            {
                int col = Mathf.Clamp(Mathf.FloorToInt((world.x - _originX) / CellSize), 0, _cols - 1);
                int row = Mathf.Clamp(Mathf.FloorToInt((world.y - _originZ) / CellSize), 0, _rows - 1);
                return new Vector2Int(col, row);
            }

            private int Index(int col, int row) => row * _cols + col;
            private bool IsBlocked(int col, int row) => _blocked[Index(col, row)];
            private Vector2Int CellFromIndex(int idx) => new Vector2Int(idx % _cols, idx / _cols);

            /// <summary>True when a straight line from <paramref name="from"/> to <paramref name="to"/>
            /// crosses no blocked cell — sampled well inside a single cell's width so a wall it skims
            /// past can't be stepped over between samples.</summary>
            public bool LineClear(Vector2 from, Vector2 to)
            {
                float dist = Vector2.Distance(from, to);
                if (dist < 1e-4f) return true;

                int steps = Mathf.Max(1, Mathf.CeilToInt(dist / (CellSize * 0.5f)));
                for (int i = 0; i <= steps; i++)
                {
                    Vector2 p = Vector2.Lerp(from, to, (float)i / steps);
                    Vector2Int cell = CellOf(p);
                    if (IsBlocked(cell.x, cell.y)) return false;
                }
                return true;
            }

            /// <summary>8-connected A*, Euclidean heuristic, no corner-cutting: a diagonal step is only
            /// taken when both of its orthogonal flanks are open, so a path can never squeeze through
            /// the gap between two blocked cells that only touch at a corner. Returns the cell path
            /// from <paramref name="fromWorld"/>'s own cell to <paramref name="toWorld"/>'s, inclusive
            /// of both — or null if no such path exists at all.</summary>
            public List<Vector2Int> FindPath(Vector2 fromWorld, Vector2 toWorld)
            {
                Vector2Int start = CellOf(fromWorld);
                Vector2Int goal = CellOf(toWorld);

                if (start == goal) return new List<Vector2Int> { start };
                if (IsBlocked(goal.x, goal.y)) return null;

                int count = _cols * _rows;
                float[] gScore = _gScoreScratch;
                int[] cameFrom = _cameFromScratch;
                bool[] visited = _visitedScratch;
                Array.Clear(visited, 0, count);
                for (int i = 0; i < count; i++) { gScore[i] = float.PositiveInfinity; cameFrom[i] = -1; }

                int startIdx = Index(start.x, start.y);
                int goalIdx = Index(goal.x, goal.y);
                gScore[startIdx] = 0f;

                // (f, idx): idx is unique per node, so this never collides on equal f — a plain
                // balanced-tree open set with O(log n) insert/remove/min, no bespoke heap needed for a
                // grid this small (a fight room, not a level).
                var open = new SortedSet<(float f, int idx)> { (Heuristic(start, goal), startIdx) };

                while (open.Count > 0)
                {
                    (float f, int idx) current = open.Min;
                    open.Remove(current);

                    int curIdx = current.idx;
                    if (curIdx == goalIdx) return Reconstruct(cameFrom, curIdx);
                    if (visited[curIdx]) continue;
                    visited[curIdx] = true;

                    Vector2Int cur = CellFromIndex(curIdx);

                    for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (dx == 0 && dz == 0) continue;

                        int nc = cur.x + dx, nr = cur.y + dz;
                        if (nc < 0 || nc >= _cols || nr < 0 || nr >= _rows) continue;
                        if (IsBlocked(nc, nr)) continue;

                        // No corner-cutting: a diagonal move needs BOTH orthogonal flanks open, not
                        // just the diagonal target cell, or a path could thread the gap between two
                        // obstacles that only touch at their corners.
                        if (dx != 0 && dz != 0 && (IsBlocked(cur.x + dx, cur.y) || IsBlocked(cur.x, cur.y + dz)))
                            continue;

                        int neighborIdx = Index(nc, nr);
                        if (visited[neighborIdx]) continue;

                        float stepCost = (dx != 0 && dz != 0) ? CellSize * Sqrt2 : CellSize;
                        float tentativeG = gScore[curIdx] + stepCost;

                        if (tentativeG < gScore[neighborIdx])
                        {
                            var neighborCell = new Vector2Int(nc, nr);
                            if (!float.IsPositiveInfinity(gScore[neighborIdx]))
                                open.Remove((gScore[neighborIdx] + Heuristic(neighborCell, goal), neighborIdx));

                            gScore[neighborIdx] = tentativeG;
                            cameFrom[neighborIdx] = curIdx;
                            open.Add((tentativeG + Heuristic(neighborCell, goal), neighborIdx));
                        }
                    }
                }

                return null;   // no path at all — a sealed pocket
            }

            /// <summary>MV-1684: walking distance, straight when the line is clear (that is exact), else the A* path's length
            /// (never less than the straight line). Null when the goal is buried in cover or sealed off.</summary>
            public float? PathLength(Vector2 from, Vector2 to)
            {
                float straight = Vector2.Distance(from, to);
                if (LineClear(from, to)) return straight;
                // A device's foot can stand inside inflated cover (a City relay ringed by cover): the walk then ends at the
                // nearest open cell, plus the short hop to the foot itself.
                float hop = 0f;
                Vector2Int g = CellOf(to);
                if (IsBlocked(g.x, g.y))
                {
                    Vector2 snapped = default;
                    float best = float.MaxValue;
                    for (int dc = -4; dc <= 4; dc++)
                    for (int dr = -4; dr <= 4; dr++)
                    {
                        int c = g.x + dc, r = g.y + dr;
                        if (c < 0 || c >= _cols || r < 0 || r >= _rows || IsBlocked(c, r)) continue;
                        float dd = dc * dc + dr * dr;
                        if (dd < best) { best = dd; snapped = CellCenter(new Vector2Int(c, r)); }
                    }
                    if (best == float.MaxValue) return null;
                    hop = Vector2.Distance(snapped, to);
                    to = snapped;
                }
                List<Vector2Int> path = FindPath(from, to);
                if (path == null) return null;
                float len = 0f;
                for (int i = 1; i < path.Count; i++)
                    len += (path[i].x != path[i - 1].x && path[i].y != path[i - 1].y) ? CellSize * Sqrt2 : CellSize;
                return Mathf.Max(len + hop, straight);
            }

            /// <summary>MV-1684: Dijkstra over the same 8-connected, no-corner-cutting graph as <see cref="FindPath"/>, from one
            /// start to every cell. Cost is the cell-step length, so a cell's value is the A* path length to it.</summary>
            public float[] DistanceField(Vector2 fromWorld)
            {
                int count = _cols * _rows;
                var dist = new float[count];
                for (int i = 0; i < count; i++) dist[i] = float.PositiveInfinity;
                Vector2Int start = CellOf(fromWorld);
                int startIdx = Index(start.x, start.y);
                dist[startIdx] = 0f;
                var open = new SortedSet<(float d, int idx)> { (0f, startIdx) };
                while (open.Count > 0)
                {
                    (float d, int idx) cur = open.Min;
                    open.Remove(cur);
                    if (cur.d > dist[cur.idx]) continue;
                    Vector2Int c = CellFromIndex(cur.idx);
                    for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int nc = c.x + dx, nr = c.y + dz;
                        if (nc < 0 || nc >= _cols || nr < 0 || nr >= _rows) continue;
                        if (IsBlocked(nc, nr)) continue;
                        if (dx != 0 && dz != 0 && (IsBlocked(c.x + dx, c.y) || IsBlocked(c.x, c.y + dz))) continue;
                        int ni = Index(nc, nr);
                        float nd = cur.d + ((dx != 0 && dz != 0) ? CellSize * Sqrt2 : CellSize);
                        if (nd < dist[ni]) { dist[ni] = nd; open.Add((nd, ni)); }
                    }
                }
                return dist;
            }

            public float FieldAt(float[] field, Vector2 world)
            {
                Vector2Int c = CellOf(world);
                return field[Index(c.x, c.y)];
            }

            public bool IsBlockedAt(Vector2 world)
            {
                Vector2Int c = CellOf(world);
                return IsBlocked(c.x, c.y);
            }

            private static float Heuristic(Vector2Int a, Vector2Int b)
            {
                float dx = a.x - b.x, dz = a.y - b.y;
                return Mathf.Sqrt(dx * dx + dz * dz) * CellSize;
            }

            private List<Vector2Int> Reconstruct(int[] cameFrom, int endIdx)
            {
                var path = new List<Vector2Int>();
                for (int cur = endIdx; cur != -1; cur = cameFrom[cur]) path.Add(CellFromIndex(cur));
                path.Reverse();
                return path;
            }
        }
    }
}
