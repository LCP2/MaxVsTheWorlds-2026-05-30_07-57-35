using System;
using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.VFX;

namespace MaxWorlds.Pickups
{
    /// <summary>MV-1532: one shed's tethered ability Device - pre-placed in the shed's own area under a green shield,
    /// joined to the shed by a green line, and released (shield shatters, line fades, Device collectable) only when
    /// the shed dies. State is derived from the shed: alive = sealed; destroyed and not collected = open;
    /// collected = gone (<see cref="ShedDeviceTethers.IsCollected"/>).</summary>
    public sealed class ShedDeviceTether
    {
        public string ShedId;
        public Transform Shed;
        public Func<bool> Alive;
        public int Area;
        public Vector3 DevicePos;
        public bool UsedFallback;

        /// <summary>MV-1573: the machine whose death drops the NEW ABILITY (Device) at the shed. The tethered pickup is
        /// a BOOSTER, never the Device.</summary>
        public bool GrantsDevice;
        /// <summary>MV-1573: the booster kind chosen at build time (kept with the tether so a rebuild/resume is stable).</summary>
        public BoosterKind BoosterKind;

        /// <summary>The tethered BOOSTER pickup (field name kept from MV-1532, when it held the Device).</summary>
        public Pickup Device;
        public bool Released;
        public bool Collected;

        /// <summary>True once the shed has been seen alive - a shed whose health is not built yet (an EditMode fixture where
        /// Awake never ran) reads not-alive, which must never count as "destroyed".</summary>
        public bool SeenAlive;

        public GameObject Root;
        public LineRenderer Line;
        /// <summary>MV-1571: the dark under-stroke that lets the neon cable read on bright floors.</summary>
        public LineRenderer LineUnder;
        public Transform CableRoot;
        public Transform[] Dots;
        public Material CableMaterial, CableUnderMaterial;
        public Vector3 CablePathStart, CablePathBend, CablePathEnd;
        /// <summary>MV-1602: the cable vertices (L-shaped path draped over static surfaces) and the shed position they were built for.</summary>
        public Vector3[] DrapedPoints;
        public bool SurfaceProbe;
        public Vector3 DrapedFor;
        public float DotTravel;
        /// <summary>The shield capsule (its parent group also holds the rim rings).</summary>
        public Renderer Dome;
        public float LineFadeLeft = -1f;

        public bool IsSealed => !Released && !Collected;
    }

    /// <summary>MV-1532: which sheds grant a Device (decided once, at world load, from the shed play order) and where
    /// that Device stands; plus the live registry of tethers. Pure planning lives in <see cref="Plan"/> so it is
    /// testable without a built scene.</summary>
    public static class ShedDeviceTethers
    {
        /// <summary>The Device stands this far (metres) from its shed's centre: 5 to 8.</summary>
        public const float MinRing = 5f, MaxRing = 8f;
        /// <summary>The shed's own drops scatter this far out (PickupDirector.ScatterRadius); the Device keeps +1.5 m beyond.</summary>
        public const float ShedScatterRadius = 0.9f, ExtraGap = 1.5f;
        /// <summary>Metres kept clear of every solid entity rect and the zone's walls.</summary>
        public const float Clearance = 0.8f;
        public const float GridCell = 0.5f;
        public const float LineFadeSeconds = 0.3f;

        public struct Assignment
        {
            public MapEntity Shed;
            public int Area;
            public Vector3 Spot;
            public bool Fallback;
            /// <summary>MV-1573: this machine is one of the planned ability-Device machines (the Device drops at the shed).</summary>
            public bool GrantsDevice;
            /// <summary>MV-1585: this machine carries a tethered booster. False = the machine is still planned (a Device machine
            /// still drops its Device) but nothing is placed or tethered for a booster.</summary>
            public bool HasBooster;
        }

        private static readonly List<ShedDeviceTether> _all = new List<ShedDeviceTether>();
        private static readonly HashSet<string> _collectedShedIds = new HashSet<string>();

        public static IReadOnlyList<ShedDeviceTether> All => _all;

        /// <summary>True while a built level still has a tethered shed standing in the scene - from then on a destroyed
        /// shed's reward comes from its tether (or the cell cache), never the old destroy-order rule. Derived from live
        /// shed objects, so a torn-down level (or a fixture that never built a map) can never leave it stuck on.</summary>
        public static bool Active
        {
            get
            {
                for (int i = 0; i < _all.Count; i++) if (_all[i].Shed != null) return true;
                return false;
            }
        }

        public static void Reset()
        {
            foreach (ShedDeviceTether t in _all)
                if (t.Root != null) { if (Application.isPlaying) UnityEngine.Object.Destroy(t.Root); else UnityEngine.Object.DestroyImmediate(t.Root); }
            _all.Clear();
            _collectedShedIds.Clear();
            _scenery = null;
        }

        public static void Register(ShedDeviceTether t) { _all.Add(t); _scenery = null; }

        public static bool IsCollected(string shedId) => !string.IsNullOrEmpty(shedId) && _collectedShedIds.Contains(shedId);

        public static void MarkCollected(string shedId)
        {
            if (!string.IsNullOrEmpty(shedId)) _collectedShedIds.Add(shedId);
        }

        public static string[] CollectedIds()
        {
            var ids = new string[_collectedShedIds.Count];
            _collectedShedIds.CopyTo(ids);
            return ids;
        }

        public static ShedDeviceTether ForDevice(Pickup p)
        {
            if (p == null) return null;
            foreach (ShedDeviceTether t in _all) if (t.Device == p) return t;
            return null;
        }

        /// <summary>MV-1573: the tether of exactly this machine (by transform reference), whatever its position.</summary>
        public static ShedDeviceTether ForShed(Transform shed)
        {
            if (shed == null) return null;
            foreach (ShedDeviceTether t in _all) if (t.Shed == shed) return t;
            return null;
        }

        /// <summary>The unreleased tether whose shed stands at <paramref name="pos"/> (the position its destroy signal carries).</summary>
        public static ShedDeviceTether ForShedAt(Vector3 pos)
        {
            ShedDeviceTether best = null;
            float bestD = 1f;   // sheds are metres apart; 1 m is generous for a mobile shed's last step
            foreach (ShedDeviceTether t in _all)
            {
                if (t.Released || t.Collected || t.Shed == null) continue;
                float d = Vector3.Distance(t.Shed.position, pos);
                if (d <= bestD) { bestD = d; best = t; }
            }
            return best;
        }

        // ------------------------------------------------------------------ planning

        /// <summary>Walks the map's sheds (Factory / Replicator / Cradle entities) in area play order - area index, then
        /// authored order - and gives the 1st, 3rd, 5th... a Device spot until <paramref name="deviceBudget"/> are
        /// assigned (the locked RIG category count at world start). MV-1550: a map with authored
        /// <see cref="MapData.deviceAreas"/> instead gets the first shed of every listed area, whatever the budget -
        /// a rebuild before RESUME can still see the abandoned run's unlocks, which would cut off the later areas.</summary>
        public static List<Assignment> Plan(MapData map, int deviceBudget, bool allSheds = false, BoosterThinning thinning = null)
        {
            var result = new List<Assignment>();
            if (map == null || map.entities == null) return result;
            int[] authored = map.deviceAreas;
            bool isAuthored = authored != null && authored.Length > 0;
            if (!allSheds && !isAuthored && deviceBudget <= 0) return result;

            var sheds = new List<(MapEntity e, int area, int order)>();
            int order = 0;
            foreach (MapEntity e in map.entities)
            {
                if (e == null) continue;
                EntityKind k = e.Kind;
                if (k != EntityKind.Factory && k != EntityKind.Replicator && k != EntityKind.Cradle) continue;
                MapZone z = map.ZoneAt(e.x, e.z);
                sheds.Add((e, z != null ? z.AreaIndex : 0, order++));
            }
            sheds.Sort((a, b) => a.area != b.area ? a.area.CompareTo(b.area) : a.order.CompareTo(b.order));

            var taken = new List<Vector2>();
            var grids = new Dictionary<string, ZoneGrid>();
            // MV-1550: an authored deviceAreas list picks the first shed of each listed area instead of the parity walk.
            var picks = new List<int>();
            if (isAuthored)
            {
                foreach (int area in authored)
                    for (int i = 0; i < sheds.Count; i++)
                        if (sheds[i].area == area) { if (!picks.Contains(i)) picks.Add(i); break; }
                picks.Sort();
            }
            else
                for (int i = 0; i < sheds.Count; i += 2) { if (picks.Count >= deviceBudget) break; picks.Add(i); }

            // MV-1573: allSheds gives EVERY machine a booster spot; the Device picks above only flag GrantsDevice.
            var deviceSet = new HashSet<int>(picks);
            if (allSheds)
            {
                picks = new List<int>();
                for (int i = 0; i < sheds.Count; i++) picks.Add(i);
            }

            // MV-1635: an area where Lee authored any booster spot places exactly those boosters, at those spots.
            var authoredAreas = new HashSet<int>();
            foreach ((MapEntity e, int area, int order) s in sheds) if (s.e.hasBoosterSpot) authoredAreas.Add(s.area);

            // MV-1634: machine play order counted across each thinning BAND (per-area counting never thinned one-machine areas).
            var seenInBand = new Dictionary<int, int>();
            var perArea = new Dictionary<int, int>();
            foreach (int i in picks)
            {
                MapEntity shed = sheds[i].e;
                int area = sheds[i].area;
                bool hasBooster = true;
                if (allSheds && authoredAreas.Contains(area))
                {
                    Vector3 authoredSpot = shed.hasBoosterSpot ? new Vector3(shed.boosterX, 0f, shed.boosterZ) : default;
                    if (shed.hasBoosterSpot) taken.Add(new Vector2(authoredSpot.x, authoredSpot.z));
                    result.Add(new Assignment { Shed = shed, Area = area, Spot = authoredSpot, GrantsDevice = deviceSet.Contains(i), HasBooster = shed.hasBoosterSpot });
                    continue;
                }
                if (thinning != null && allSheds)
                {
                    int band = thinning.BandIndexOf(area);
                    seenInBand.TryGetValue(band, out int ord);
                    seenInBand[band] = ord + 1;
                    hasBooster = thinning.Carries(area, ord);
                    perArea.TryGetValue(area, out int inArea);
                    if (hasBooster && thinning.MaxPerArea > 0 && inArea >= thinning.MaxPerArea) hasBooster = false;
                    if (hasBooster) perArea[area] = inArea + 1;
                }
                Vector3 spot = default;
                bool fallback = false;
                if (hasBooster)
                {
                    MapZone zone = map.ZoneAt(shed.x, shed.z);
                    if (shed.hasTower)
                    {
                        // MV-1626: Lee placed this tower - use it exactly, warn (never move it) if it breaks the search's rules.
                        spot = new Vector3(shed.towerX, 0f, shed.towerZ);
                        MapZone tz = map.ZoneAt(spot.x, spot.z);
                        if (zone == null || tz == null || tz.id != zone.id)
                            Debug.LogWarning($"[ShedDeviceTethers] authored tower of shed '{shed.id}' at ({spot.x}, {spot.z}) is outside the shed's zone");
                        else
                            foreach (MapEntity e in map.entities)
                                if (e != null && Blocks(e.Kind) && e.width > 0f && e.depth > 0f && Hit(spot.x, spot.z, e.x, e.z, e.width * 0.5f, e.depth * 0.5f))
                                { Debug.LogWarning($"[ShedDeviceTethers] authored tower of shed '{shed.id}' is within clearance of '{e.id}'"); break; }
                    }
                    else
                        spot = FindSpot(map, shed, zone, taken, grids, out fallback);
                    taken.Add(new Vector2(spot.x, spot.z));
                }
                result.Add(new Assignment { Shed = shed, Area = area, Spot = spot, Fallback = fallback, GrantsDevice = deviceSet.Contains(i), HasBooster = hasBooster });
            }
            return result;
        }

        private static bool Blocks(EntityKind k) =>
            k != EntityKind.Unknown && k != EntityKind.PlayerSpawn && k != EntityKind.Gate && k != EntityKind.AreaGate;

        private static Vector2 EntryPoint(MapData map, MapZone zone)
        {
            int area = zone.AreaIndex;
            if (map.links != null)
            {
                foreach (MapLink l in map.links)
                {
                    if (l == null) continue;
                    string otherId = l.from == zone.id ? l.to : l.to == zone.id ? l.from : null;
                    if (otherId == null) continue;
                    MapZone other = null;
                    foreach (MapZone mz in map.zones) if (mz != null && mz.id == otherId) { other = mz; break; }
                    if (other == null || other.AreaIndex >= area) continue;
                    float x0 = Mathf.Max(zone.x - zone.width * 0.5f, other.x - other.width * 0.5f);
                    float x1 = Mathf.Min(zone.x + zone.width * 0.5f, other.x + other.width * 0.5f);
                    float z0 = Mathf.Max(zone.z - zone.depth * 0.5f, other.z - other.depth * 0.5f);
                    float z1 = Mathf.Min(zone.z + zone.depth * 0.5f, other.z + other.depth * 0.5f);
                    if (x1 >= x0 && z1 >= z0) return new Vector2((x0 + x1) * 0.5f, (z0 + z1) * 0.5f);
                }
            }
            foreach (MapEntity e in map.entities)
                if (e != null && e.Kind == EntityKind.PlayerSpawn && zone.Contains(e.x, e.z)) return new Vector2(e.x, e.z);
            return new Vector2(zone.x, zone.z);
        }

        /// <summary>MV-1596: everything about a zone's spot search that does not depend on which machines are already placed -
        /// built ONCE per zone per <see cref="Plan"/> call (the per-machine rebuild scanned every map entity and ran ZoneAt per
        /// cell, which made every World 2 / City map build, and so a large share of the EditMode suite, very slow).</summary>
        private sealed class ZoneGrid
        {
            public float MinX, MinZ;
            public int Nx, Nz;
            public bool[,] StaticFree;
        }

        /// <summary>Is the cell centre (px, pz) inside the rect (cx, cz, halfW, halfD) grown by <see cref="Clearance"/>? One shared,
        /// non-inlined test so every caller rounds the boundary cells (the grid sits exactly on clearance multiples) the same way.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool Hit(float px, float pz, float cx, float cz, float halfW, float halfD)
        {
            float dx = Mathf.Abs(px - cx), dz = Mathf.Abs(pz - cz);
            float lx = halfW + Clearance, lz = halfD + Clearance;
            return dx <= lx && dz <= lz;
        }

        private static ZoneGrid BuildZoneGrid(MapData map, MapZone zone)
        {
            var g = new ZoneGrid();
            g.MinX = zone.x - zone.width * 0.5f + Clearance;
            float maxX = zone.x + zone.width * 0.5f - Clearance;
            g.MinZ = zone.z - zone.depth * 0.5f + Clearance;
            float maxZ = zone.z + zone.depth * 0.5f - Clearance;
            g.Nx = Mathf.Max(1, Mathf.FloorToInt((maxX - g.MinX) / GridCell) + 1);
            g.Nz = Mathf.Max(1, Mathf.FloorToInt((maxZ - g.MinZ) / GridCell) + 1);
            float lastX = g.MinX + (g.Nx - 1) * GridCell, lastZ = g.MinZ + (g.Nz - 1) * GridCell;

            // Only entities whose clearance rect can touch a cell of this zone's grid.
            var blockers = new List<Vector4>();   // cx, cz, halfW, halfD
            foreach (MapEntity e in map.entities)
            {
                if (e == null || !Blocks(e.Kind) || e.width <= 0f || e.depth <= 0f) continue;
                float hw = e.width * 0.5f + Clearance, hd = e.depth * 0.5f + Clearance;
                if (e.x + hw < g.MinX || e.x - hw > lastX || e.z + hd < g.MinZ || e.z - hd > lastZ) continue;
                blockers.Add(new Vector4(e.x, e.z, e.width * 0.5f, e.depth * 0.5f));
            }

            // ZoneAt returns the FIRST listed zone containing the point, so only zones whose rect touches this grid can matter;
            // keeping them in list order keeps that first-match rule exactly.
            var nearZones = new List<MapZone>();
            if (map.zones != null)
                foreach (MapZone z in map.zones)
                    if (z != null && z.XMax >= g.MinX && z.XMin <= lastX && z.ZMax >= g.MinZ && z.ZMin <= lastZ) nearZones.Add(z);

            g.StaticFree = new bool[g.Nx, g.Nz];
            for (int ix = 0; ix < g.Nx; ix++)
                for (int iz = 0; iz < g.Nz; iz++)
                {
                    float px = g.MinX + ix * GridCell, pz = g.MinZ + iz * GridCell;
                    // Overlapping zones: only a cell the map itself resolves to the shed's own zone is "inside its area"
                    // (the area gate hides everything tagged to any other zone).
                    MapZone at = null;
                    for (int zi = 0; zi < nearZones.Count; zi++) if (nearZones[zi].Contains(px, pz)) { at = nearZones[zi]; break; }
                    g.StaticFree[ix, iz] = at != null && at.id == zone.id;
                }

            // Rasterise each blocker into just the cells its clearance rect can touch (+-1 cell margin, then the exact test,
            // written exactly as the original per-cell scan so boundary cells resolve identically).
            float minX = g.MinX, minZ = g.MinZ;
            for (int b = 0; b < blockers.Count; b++)
            {
                int x0 = Mathf.Max(0, Mathf.FloorToInt((blockers[b].x - blockers[b].z - Clearance - minX) / GridCell) - 1);
                int x1 = Mathf.Min(g.Nx - 1, Mathf.CeilToInt((blockers[b].x + blockers[b].z + Clearance - minX) / GridCell) + 1);
                int z0 = Mathf.Max(0, Mathf.FloorToInt((blockers[b].y - blockers[b].w - Clearance - minZ) / GridCell) - 1);
                int z1 = Mathf.Min(g.Nz - 1, Mathf.CeilToInt((blockers[b].y + blockers[b].w + Clearance - minZ) / GridCell) + 1);
                for (int ix = x0; ix <= x1; ix++)
                    for (int iz = z0; iz <= z1; iz++)
                    {
                        if (!g.StaticFree[ix, iz]) continue;
                        float px = minX + ix * GridCell, pz = minZ + iz * GridCell;
                        Vector4 r = blockers[b];
                        if (Hit(px, pz, r.x, r.y, r.z, r.w)) g.StaticFree[ix, iz] = false;
                    }
            }
            return g;
        }

        private static Vector3 FindSpot(MapData map, MapEntity shed, MapZone zone, List<Vector2> taken, Dictionary<string, ZoneGrid> grids, out bool fallback)
        {
            fallback = false;
            Vector3 shedPos = new Vector3(shed.x, 0f, shed.z);
            if (zone == null) { fallback = true; return shedPos + new Vector3(MinRing, 0f, 0f); }

            string gridKey = zone.id ?? "";
            if (!grids.TryGetValue(gridKey, out ZoneGrid zg)) { zg = BuildZoneGrid(map, zone); grids[gridKey] = zg; }
            float minX = zg.MinX, minZ = zg.MinZ;
            int nx = zg.Nx, nz = zg.Nz;

            var free = (bool[,])zg.StaticFree.Clone();
            foreach (Vector2 t in taken)
            {
                int x0 = Mathf.Max(0, Mathf.FloorToInt((t.x - 0.5f - Clearance - minX) / GridCell) - 1);
                int x1 = Mathf.Min(nx - 1, Mathf.CeilToInt((t.x + 0.5f + Clearance - minX) / GridCell) + 1);
                int z0 = Mathf.Max(0, Mathf.FloorToInt((t.y - 0.5f - Clearance - minZ) / GridCell) - 1);
                int z1 = Mathf.Min(nz - 1, Mathf.CeilToInt((t.y + 0.5f + Clearance - minZ) / GridCell) + 1);
                for (int ix = x0; ix <= x1; ix++)
                    for (int iz = z0; iz <= z1; iz++)
                    {
                        if (!free[ix, iz]) continue;
                        float px = minX + ix * GridCell, pz = minZ + iz * GridCell;
                        if (Hit(px, pz, t.x, t.y, 0.5f, 0.5f)) free[ix, iz] = false;
                    }
            }

            // Reachability: 4-connected flood from the free cell nearest the area's entry.
            Vector2 entry = EntryPoint(map, zone);
            var reach = new bool[nx, nz];
            int sx = -1, sz = -1;
            float sBest = float.MaxValue;
            for (int ix = 0; ix < nx; ix++)
                for (int iz = 0; iz < nz; iz++)
                {
                    if (!free[ix, iz]) continue;
                    float d = (new Vector2(minX + ix * GridCell, minZ + iz * GridCell) - entry).sqrMagnitude;
                    if (d < sBest) { sBest = d; sx = ix; sz = iz; }
                }
            if (sx >= 0)
            {
                var stack = new Stack<Vector2Int>();
                stack.Push(new Vector2Int(sx, sz));
                reach[sx, sz] = true;
                while (stack.Count > 0)
                {
                    Vector2Int c = stack.Pop();
                    for (int d = 0; d < 4; d++)
                    {
                        int ax = c.x + (d == 0 ? 1 : d == 1 ? -1 : 0), az = c.y + (d == 2 ? 1 : d == 3 ? -1 : 0);
                        if (ax < 0 || az < 0 || ax >= nx || az >= nz || !free[ax, az] || reach[ax, az]) continue;
                        reach[ax, az] = true;
                        stack.Push(new Vector2Int(ax, az));
                    }
                }
            }
            else reach = free;

            float minGap = ShedScatterRadius + ExtraGap;
            bool found = false;
            Vector3 best = shedPos;
            float bestScore = -1f;
            for (int ix = 0; ix < nx; ix++)
                for (int iz = 0; iz < nz; iz++)
                {
                    if (!reach[ix, iz]) continue;
                    Vector2 p = new Vector2(minX + ix * GridCell, minZ + iz * GridCell);
                    float dShed = Vector2.Distance(p, new Vector2(shed.x, shed.z));
                    if (dShed < MinRing || dShed > MaxRing) continue;
                    float score = Vector2.Distance(p, entry);   // farthest from the entry gate wins
                    if (score > bestScore) { bestScore = score; best = new Vector3(p.x, 0f, p.y); found = true; }
                }
            if (found) return best;

            // Documented fallback: the nearest clear, reachable cell beyond ScatterRadius + 1.5 m.
            fallback = true;
            float nearest = float.MaxValue;
            for (int ix = 0; ix < nx; ix++)
                for (int iz = 0; iz < nz; iz++)
                {
                    if (!reach[ix, iz]) continue;
                    Vector2 p = new Vector2(minX + ix * GridCell, minZ + iz * GridCell);
                    float dShed = Vector2.Distance(p, new Vector2(shed.x, shed.z));
                    if (dShed < minGap || dShed >= nearest) continue;
                    nearest = dShed;
                    best = new Vector3(p.x, 0f, p.y);
                    found = true;
                }
            return found ? best : shedPos + new Vector3(minGap, 0f, 0f);
        }

        // ------------------------------------------------------------------ visuals

        /// <summary>The same green as World 2's replicator pull line (<see cref="Replicator.ReplicationLightColor"/>).</summary>
        private static Color Green => MaxWorlds.Factories.Replicator.ReplicationLightColor;

        // MV-1571: the sealed booster stands on a mini tower (City pylon family), hugged by a glass capsule shield, and is
        // joined to its machine by a neon floor cable (Pylon.BuildCable's L-route + travelling dots).
        public const float TowerHeight = 1.7f, TowerBaseWidth = 0.5f;
        /// <summary>Booster hex is 0.8 m tall; its centre rests this far above the tower top.</summary>
        public const float BoosterAboveTower = 0.45f;
        public const float ShieldClearance = 0.25f, ShieldAlpha = 0.15f;
        public const float CableHeight = 0.12f, CableWidth = 0.16f, CableDotDiameter = 0.3f, CableDotSpeed = 1f;
        public const int CableDotCount = 3;
        /// <summary>MV-1602: the dark under-stroke runs this far (m) below the neon line.</summary>
        public const float UnderDrop = 0.01f;

        private static readonly Color ShaftColor = new Color(0.55f, 0.58f, 0.62f);
        private static readonly Color ShieldFill = new Color(0.75f, 1f, 0.85f);
        private static VfxBurst s_shards;

        private static void Part(Transform parent, string name, Vector3 pos, Vector3 size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Collider col = go.GetComponent<Collider>();
            if (col != null) { if (Application.isPlaying) UnityEngine.Object.Destroy(col); else UnityEngine.Object.DestroyImmediate(col); }
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = size;
            go.AddComponent<SelfDrivenTint>();
            var r = go.GetComponent<MeshRenderer>();
            if (mat != null) r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static void BuildTower(Transform root)
        {
            Material steel = MaxWorlds.Rendering.MaterialLibrary.Tinted(MaxWorlds.Rendering.SurfaceKind.Metal, ShaftColor);
            Material neon = VfxMaterials.AdditiveTinted(Green);
            var tower = new GameObject("Tower").transform;
            tower.SetParent(root, false);
            const float plinthH = 0.12f, shaftH = TowerHeight - plinthH, segH = shaftH * 0.5f;
            Part(tower, "Plinth", new Vector3(0f, plinthH * 0.5f, 0f), new Vector3(TowerBaseWidth, plinthH, TowerBaseWidth), steel);
            Part(tower, "ShaftLower", new Vector3(0f, plinthH + segH * 0.5f, 0f), new Vector3(0.34f, segH, 0.34f), steel);
            Part(tower, "ShaftUpper", new Vector3(0f, plinthH + segH * 1.5f, 0f), new Vector3(0.22f, segH, 0.22f), steel);
            for (int i = 0; i < 4; i++)
            {
                float y = plinthH + shaftH * (i + 0.6f) / 4.6f;
                float w = Mathf.Lerp(0.36f, 0.24f, y / TowerHeight);
                Part(tower, "Band" + i, new Vector3(0f, y, 0f), new Vector3(w, 0.035f, w), neon);
            }
        }

        private static void BuildShield(Transform root, ShedDeviceTether t)
        {
            float topY = TowerHeight + BoosterAboveTower + Pickup.BoosterHeight * 0.5f + 0.1f;   // booster top incl. its +-0.1 m bob
            float radius = 0.3f + ShieldClearance;                                                 // booster hex is 0.6 m across
            float height = topY + ShieldClearance;
            var group = new GameObject("ShieldGroup");
            group.transform.SetParent(root, false);

            var dome = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            dome.name = "ShieldDome";
            dome.AddComponent<KeepsOwnMaterial>();   // the scenery surface sweep must leave the translucent shield alone
            Collider c = dome.GetComponent<Collider>();
            if (Application.isPlaying) UnityEngine.Object.Destroy(c); else UnityEngine.Object.DestroyImmediate(c);
            dome.transform.SetParent(group.transform, false);
            dome.transform.localPosition = new Vector3(0f, height * 0.5f, 0f);
            dome.transform.localScale = new Vector3(radius * 2f, height * 0.5f, radius * 2f);   // a Capsule is 2 m tall, 1 m across
            var mr = dome.GetComponent<MeshRenderer>();
            Color fill = ShieldFill; fill.a = ShieldAlpha;
            mr.sharedMaterial = VfxMaterials.AlphaBlendTinted(VfxMaterials.Solid(), fill);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            t.Dome = mr;

            // Rim: bright rings at the capsule's two caps and equator-ends so the outline reads (no fresnel shader in the VFX set).
            Material rimMat = VfxMaterials.AdditiveTinted(new Color(0.7f, 1f, 0.85f));
            foreach (float y in new[] { radius, height - radius })
            {
                var ring = new GameObject("ShieldRim");
                ring.transform.SetParent(group.transform, false);
                ring.AddComponent<KeepsOwnMaterial>();
                var lr = ring.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.loop = true;
                lr.positionCount = 24;
                for (int i = 0; i < 24; i++)
                {
                    float a = i * Mathf.PI * 2f / 24f;
                    lr.SetPosition(i, new Vector3(Mathf.Cos(a) * radius, y, Mathf.Sin(a) * radius));
                }
                lr.widthMultiplier = 0.04f;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.sharedMaterial = rimMat;
            }
        }

        /// <summary>Builds the tower, hugging shield and neon floor cable for <paramref name="t"/>, and lifts the booster pickup
        /// onto the tower. No colliders, no components robots could read.</summary>
        public static void BuildVisuals(ShedDeviceTether t)
        {
            float groundY = t.Device != null ? t.Device.transform.position.y - Pickup.RestHeight : t.DevicePos.y;
            var root = new GameObject("ShedDeviceTether (" + t.ShedId + ")");
            root.transform.position = new Vector3(t.DevicePos.x, groundY, t.DevicePos.z);
            t.Root = root;

            BuildTower(root.transform);
            BuildShield(root.transform, t);
            if (t.Device != null) t.Device.MountOnTower(TowerHeight + BoosterAboveTower - Pickup.RestHeight);

            var cableGo = new GameObject("TetherCable");
            cableGo.transform.SetParent(root.transform, false);
            cableGo.AddComponent<KeepsOwnMaterial>();
            cableGo.AddComponent<ShedTetherCableMarker>();   // MV-1631: FactoryDoorway's dressing sweep must leave this alone
            t.CableRoot = cableGo.transform;
            // Private clones, never VfxMaterials' shared cache: the death fade mutates their colour.
            Material glow = VfxMaterials.AdditiveTinted(Green);
            t.CableMaterial = glow != null ? new Material(glow) { hideFlags = HideFlags.HideAndDontSave } : null;

            // Dark under-stroke so the neon reads on bright grass.
            var darkGo = new GameObject("CableUnder");
            darkGo.transform.SetParent(cableGo.transform, false);
            var dark = darkGo.AddComponent<LineRenderer>();
            ConfigureLine(dark, 0.3f);
            dark.sortingOrder = 0;
            Material under = VfxMaterials.AlphaBlendTinted(VfxMaterials.Solid(), new Color(0f, 0.08f, 0.03f, 0.55f));
            t.CableUnderMaterial = under != null ? new Material(under) { hideFlags = HideFlags.HideAndDontSave } : null;
            dark.sharedMaterial = t.CableUnderMaterial;
            t.LineUnder = dark;

            var lr = cableGo.AddComponent<LineRenderer>();
            ConfigureLine(lr, CableWidth);
            lr.sortingOrder = 1;   // MV-1602: always drawn after the under-stroke
            lr.sharedMaterial = t.CableMaterial;
            t.Line = lr;

            t.Dots = new Transform[CableDotCount];
            for (int i = 0; i < CableDotCount; i++)
            {
                var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                dot.name = "Dot" + i;
                Collider col = dot.GetComponent<Collider>();
                if (col != null) { if (Application.isPlaying) UnityEngine.Object.Destroy(col); else UnityEngine.Object.DestroyImmediate(col); }
                dot.transform.SetParent(cableGo.transform, false);
                dot.transform.localScale = Vector3.one * CableDotDiameter;
                var dr = dot.GetComponent<MeshRenderer>();
                dr.sharedMaterial = t.CableMaterial;
                dr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                dr.receiveShadows = false;
                t.Dots[i] = dot.transform;
            }
            UpdateLine(t);
        }

        private static void ConfigureLine(LineRenderer lr, float width)
        {
            lr.useWorldSpace = true;
            lr.positionCount = 3;
            lr.numCapVertices = 4;
            lr.numCornerVertices = 4;
            lr.widthMultiplier = width;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.textureMode = LineTextureMode.Stretch;
        }

        /// <summary>MV-1602: cable vertices every this many metres, and the world-up height the surface probe starts from.</summary>
        public const float DrapeStep = 0.1f, DrapeProbeTop = 4f;

        /// <summary>MV-1694: the cable lies on the level its own tower stands on; a surface or scenery whose top is more than this
        /// above the tower's floor is another level
        /// (ticket said 1.0 m, but City cover a8_r39 is 1.1 m and MV-1602 requires the cable to clear it; real decks stand at 2.5 m) (a deck, bridge, walkway, overlay) and never lifts the cable.</summary>
        public const float SameLevelRise = 1.25f;

        /// <summary>Re-routes the cable: tower foot -> bend -> the shed (L-shaped, just above the floor), draped over any static
        /// surface in its way (MV-1602). Kept current every tick so a mobile shed stays joined; the (physics-probing) drape is only
        /// recomputed when the shed has moved.</summary>
        public static void UpdateLine(ShedDeviceTether t)
        {
            if (t.Line == null || t.Shed == null || t.Root == null) return;
            Vector3 start = t.Root.transform.position; start.y += CableHeight;
            Vector3 end = t.Shed.position; end.y = start.y;
            Vector3 shedCentre = end;
            Vector3 bend = new Vector3(start.x, start.y, end.z);   // along z first, then x - the picture's route
            // MV-1624: the cable ends at the edge of the shed's visible footprint, not under its body.
            end = FootprintEdge(t, bend, shedCentre);
            if (end == shedCentre && FootprintContains(t, bend)) { end = FootprintEdge(t, start, bend); bend = end; }   // the tower stands in the shed's shadow line: the cable comes straight in along z
            t.CablePathStart = start; t.CablePathBend = bend; t.CablePathEnd = end;
            if (t.DrapedPoints != null && (t.DrapedFor - shedCentre).sqrMagnitude < 0.0025f && Mathf.Abs(t.DrapedFor.y - shedCentre.y) < 0.001f) return;
            t.DrapedFor = shedCentre;

            var pts = new List<Vector3>();
            AddLeg(pts, start, bend, true);
            AddLeg(pts, bend, end, false);
            // Lift every vertex over (surface probing starts on the first live tick - see EnableSurfaceDrape) the static surface under it (and under its neighbours, so a segment never cuts a cover's edge).
            //SYNC   // first build only: the map's colliders were just created (a per-tick sync perturbs live physics)
            var h = new float[pts.Count];
            if (t.SurfaceProbe)
            {
                List<Bounds> near = NearScenery(t, pts);
                for (int i = 0; i < pts.Count; i++)
                    h[i] = Mathf.Max(SurfaceHeight(t, pts[i]), SceneryTop(t, near, pts[i]));
            }
            var lifted = new Vector3[pts.Count];
            for (int i = 0; i < pts.Count; i++)
            {
                float y = Mathf.Max(pts[i].y, h[i] + CableHeight);
                if (i > 0) y = Mathf.Max(y, h[i - 1] + CableHeight);
                if (i < pts.Count - 1) y = Mathf.Max(y, h[i + 1] + CableHeight);
                lifted[i] = new Vector3(pts[i].x, y, pts[i].z);
            }
            t.DrapedPoints = lifted;
            t.Line.positionCount = lifted.Length;
            t.Line.SetPositions(lifted);
            // MV-1602: the dark under-stroke sits UnderDrop below the neon so depth and sortingOrder agree - the neon is never covered.
            if (t.LineUnder != null)
            {
                var under = new Vector3[lifted.Length];
                for (int i = 0; i < lifted.Length; i++) under[i] = lifted[i] - new Vector3(0f, UnderDrop, 0f);
                t.LineUnder.positionCount = under.Length;
                t.LineUnder.SetPositions(under);
            }
        }

        /// <summary>MV-1602: switches the cable to draping over static surfaces and re-routes it now. Called on the first live tick
        /// (the map's colliders are in the physics scene by then); never inside the map build, where syncing transforms perturbs
        /// live physics. <paramref name="syncTransforms"/> is for EditMode fixtures that never step physics.</summary>
        public static void EnableSurfaceDrape(ShedDeviceTether t, bool syncTransforms = false)
        {
            if (syncTransforms) Physics.SyncTransforms();
            t.SurfaceProbe = true;
            t.DrapedPoints = null;
            UpdateLine(t);
        }

        private static void AddLeg(List<Vector3> pts, Vector3 a, Vector3 b, bool includeFirst)
        {
            float len = Vector3.Distance(a, b);
            int n = Mathf.Max(1, Mathf.CeilToInt(len / DrapeStep));
            for (int i = includeFirst ? 0 : 1; i <= n; i++) pts.Add(Vector3.Lerp(a, b, i / (float)n));
        }

        /// <summary>Top of the first static surface under <paramref name="p"/> (the tether's own parts, its shed, pickups and
        /// damageable machines are not surfaces); 0 when nothing is hit.</summary>
        public static float SurfaceHeight(ShedDeviceTether t, Vector3 p)
        {
            RaycastHit[] hits = Physics.RaycastAll(new Vector3(p.x, DrapeProbeTop, p.z), Vector3.down, DrapeProbeTop + 1f, ~0, QueryTriggerInteraction.Ignore);
            if (hits.Length == 0) return 0f;
            Array.Sort(hits, (x, y) => x.distance.CompareTo(y.distance));
            foreach (RaycastHit hit in hits)
            {
                Transform ht = hit.collider.transform;
                if (ht.IsChildOf(t.Root.transform) || (t.Shed != null && (ht.IsChildOf(t.Shed) || t.Shed.IsChildOf(ht)))) continue;
                if (hit.collider.GetComponentInParent<Pickup>() != null) continue;
                if (hit.collider.GetComponentInParent<IDamageable>() != null) continue;
                float rise = hit.point.y - t.Root.transform.position.y;
                if (rise > SameLevelRise) continue;   // MV-1694: a level above this one - look through it to the floor below
                return Mathf.Max(0f, rise);
            }
            return 0f;
        }

        private static List<Bounds> _scenery;

        private static bool IsCableOrFx(Renderer r) => r is LineRenderer || r is ParticleSystemRenderer || r is TrailRenderer;

        /// <summary>MV-1624: renderer bounds of static scenery that can hide a cable - everything drawn that is not ground (a flat
        /// slab at or below <see cref="GroundTop"/>, or a huge backdrop), a tether, a shed, a pickup, a machine or Max.
        /// Built once per level (cleared by <see cref="Reset"/>/<see cref="Register"/>).</summary>
        public const float GroundTop = 0.2f, BackdropSize = 30f;

        private static List<Bounds> Scenery()
        {
            if (_scenery != null) return _scenery;
            var list = new List<Bounds>();
            foreach (Renderer r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (r == null || !r.gameObject.activeInHierarchy || IsCableOrFx(r)) continue;
                Bounds b = r.bounds;
                if (b.max.y <= GroundTop || b.size.x > BackdropSize || b.size.z > BackdropSize || b.size.y > 20f) continue;
                if (r.GetComponentInParent<Pickup>() != null || r.GetComponentInParent<IDamageable>() != null) continue;
                if (r.GetComponentInParent<MaxWorlds.Player.PlayerController>() != null) continue;
                bool own = false;
                foreach (ShedDeviceTether o in _all) if (o.Root != null && r.transform.IsChildOf(o.Root.transform)) { own = true; break; }
                if (!own) list.Add(b);
            }
            _scenery = list;
            return list;
        }

        /// <summary>Scenery bounds near the cable's path (and not part of its own shed).</summary>
        private static List<Bounds> NearScenery(ShedDeviceTether t, List<Vector3> pts)
        {
            var near = new List<Bounds>();
            if (pts.Count == 0) return near;
            Vector3 lo = pts[0], hi = pts[0];
            foreach (Vector3 p in pts) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            Renderer[] own = t.Shed != null ? t.Shed.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
            foreach (Bounds b in Scenery())
            {
                if (b.max.x < lo.x || b.min.x > hi.x || b.max.z < lo.z || b.min.z > hi.z) continue;
                bool isShed = false;
                foreach (Renderer r in own) if (r != null && r.bounds == b) { isShed = true; break; }
                if (!isShed) near.Add(b);
            }
            return near;
        }

        /// <summary>Top (relative to the tether root) of the highest scenery bounds covering the ground point of <paramref name="p"/>.</summary>
        private static float SceneryTop(ShedDeviceTether t, List<Bounds> near, Vector3 p)
        {
            float top = 0f;
            foreach (Bounds b in near)
                if (p.x >= b.min.x && p.x <= b.max.x && p.z >= b.min.z && p.z <= b.max.z)
                {
                    float rise = b.max.y - t.Root.transform.position.y;
                    if (rise <= SameLevelRise) top = Mathf.Max(top, rise);   // MV-1694: another level's scenery is not on this cable's level
                }
            return top;
        }

        /// <summary>MV-1624: where the cable's last leg meets the edge of the shed's visible footprint (union of its renderer bounds,
        /// a hair of margin); the shed's centre when it has no renderers or the bend already lies inside it.</summary>
        private static bool Footprint(ShedDeviceTether t, float y, out Bounds fp)
        {
            bool any = false;
            fp = default;
            foreach (Renderer r in t.Shed.GetComponentsInChildren<Renderer>(false))
            {
                if (r == null || IsCableOrFx(r)) continue;
                if (!any) { fp = r.bounds; any = true; } else fp.Encapsulate(r.bounds);
            }
            if (!any) return false;
            fp.Expand(new Vector3(0.1f, 0f, 0.1f));
            fp.center = new Vector3(fp.center.x, y, fp.center.z);
            fp.size = new Vector3(fp.size.x, 1000f, fp.size.z);
            return true;
        }

        private static bool FootprintContains(ShedDeviceTether t, Vector3 p) => Footprint(t, p.y, out Bounds fp) && fp.Contains(p);

        private static Vector3 FootprintEdge(ShedDeviceTether t, Vector3 bend, Vector3 shedCentre)
        {
            if (!Footprint(t, bend.y, out Bounds fp)) return shedCentre;
            Vector3 d = shedCentre - bend;
            float len = d.magnitude;
            if (len < 0.01f || fp.Contains(bend)) return shedCentre;
            var ray = new Ray(bend, d / len);
            if (fp.IntersectRay(ray, out float dist) && dist < len) return bend + ray.direction * dist;
            return shedCentre;
        }

        /// <summary>Where a dot carrying <paramref name="progress"/> metres (wrapped to the path length) sits on the cable.</summary>
        public static Vector3 PointAlongCable(ShedDeviceTether t, float progress)
        {
            Vector3[] pl = t.DrapedPoints;
            if (pl == null || pl.Length < 2) pl = new[] { t.CablePathStart, t.CablePathBend, t.CablePathEnd };
            float total = PolyLength(pl);
            if (total < 0.01f) return pl[0];
            float d = Mathf.Repeat(progress, total);
            for (int i = 1; i < pl.Length; i++)
            {
                float seg = Vector3.Distance(pl[i - 1], pl[i]);
                if (d <= seg || i == pl.Length - 1) return Vector3.Lerp(pl[i - 1], pl[i], seg > 0f ? Mathf.Clamp01(d / seg) : 0f);
                d -= seg;
            }
            return pl[pl.Length - 1];
        }

        private static float PolyLength(Vector3[] pl)
        {
            float total = 0f;
            for (int i = 1; i < pl.Length; i++) total += Vector3.Distance(pl[i - 1], pl[i]);
            return total;
        }

        private static void MoveDots(ShedDeviceTether t)
        {
            if (t.Dots == null) return;
            float total = t.DrapedPoints != null && t.DrapedPoints.Length > 1
                ? PolyLength(t.DrapedPoints)
                : Vector3.Distance(t.CablePathStart, t.CablePathBend) + Vector3.Distance(t.CablePathBend, t.CablePathEnd);
            float spacing = total / Mathf.Max(1, t.Dots.Length);
            for (int i = 0; i < t.Dots.Length; i++)
                if (t.Dots[i] != null) t.Dots[i].position = PointAlongCable(t, t.DotTravel * CableDotSpeed + spacing * i);
        }

        /// <summary>Shed died: the shield is gone at once (with a short green shard burst), the cable fades over
        /// <see cref="LineFadeSeconds"/>; the tower stays as an inert stub. <paramref name="withFx"/> false (a checkpoint restore
        /// replaying history) skips the burst and drops the cable immediately.</summary>
        public static void ReleaseVisuals(ShedDeviceTether t, bool withFx)
        {
            // MV-1573: the shield is zone-tagged (MapRuntime tags it into the renderer-zone table, whose visibility pass sets
            // r.enabled every time the area is shown), so disabling the renderer is undone on the next refresh. Take the
            // shield group itself out of the scene and out of the zone table.
            if (t.Dome != null)
            {
                GameObject group = t.Dome.transform.parent != null ? t.Dome.transform.parent.gameObject : t.Dome.gameObject;
                t.Dome = null;
                MaxWorlds.Arena.MapStaticBatchRoot.Active?.Unregister(group.GetComponentsInChildren<Renderer>(true));
                group.SetActive(false);
                if (Application.isPlaying) UnityEngine.Object.Destroy(group); else UnityEngine.Object.DestroyImmediate(group);
            }
            if (!withFx || !Application.isPlaying)
            {
                SetCableVisible(t, false);
                t.LineFadeLeft = -1f;
                return;
            }
            t.LineFadeLeft = LineFadeSeconds;
            if (s_shards == null || s_shards.GameObject == null)
                s_shards = new VfxBurst("ShedShieldShards", VfxMaterials.Additive(VfxMaterials.Glow()), 80, 0f, perFrameCap: 4, stretched: true);
            Vector3 at = t.Device != null ? t.Device.transform.position : (t.Root != null ? t.Root.transform.position : t.DevicePos);
            s_shards.Emit(at, 14, Vector3.up, 180f, 3f, 6f, 0.22f, 0.22f, 0.4f, 0.4f, Green, Color.white);
        }

        private static void SetCableVisible(ShedDeviceTether t, bool on)
        {
            if (t.CableRoot != null) t.CableRoot.gameObject.SetActive(on);
        }

        /// <summary>Advances the travelling dots, the cable's fade-out after release, and keeps a live cable glued to a
        /// (possibly mobile) shed.</summary>
        public static void Tick(ShedDeviceTether t, float dt)
        {
            if (t.Line == null || t.CableRoot == null || !t.CableRoot.gameObject.activeSelf) return;
            if (!t.Released)
            {
                if (!t.SurfaceProbe) EnableSurfaceDrape(t);
                else UpdateLine(t);
                t.DotTravel += dt;
                MoveDots(t);
                return;
            }
            if (t.LineFadeLeft < 0f) return;
            t.LineFadeLeft -= dt;
            if (t.LineFadeLeft <= 0f) { SetCableVisible(t, false); t.LineFadeLeft = -1f; return; }
            float a = t.LineFadeLeft / LineFadeSeconds;
            if (t.CableMaterial != null)
            {
                Color c = Green * a; c.a = a;
                t.CableMaterial.SetColor("_BaseColor", c);
                t.CableMaterial.SetColor("_Color", c);
            }
            if (t.CableUnderMaterial != null)
            {
                Color u = new Color(0f, 0.08f, 0.03f, 0.55f * a);
                t.CableUnderMaterial.SetColor("_BaseColor", u);
                t.CableUnderMaterial.SetColor("_Color", u);
            }
        }
    }

    /// <summary>MV-1631: tags a shed tether's cable (neon line, under-stroke, dots) so <c>FactoryDoorway.SuppressConflictingDressing</c>
    /// does not switch it off as "dressing" when it crosses a replicator's entry-ramp footprint (same idiom as PylonCableMarker).</summary>
    public sealed class ShedTetherCableMarker : MonoBehaviour { }
}
