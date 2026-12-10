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
        }

        public static void Register(ShedDeviceTether t) => _all.Add(t);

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

            // MV-1585: machine play order within each AREA (a27's 4 machines under "1 of every 2" = 2 boosters).
            var seenInArea = new Dictionary<int, int>();
            var perArea = new Dictionary<int, int>();
            foreach (int i in picks)
            {
                MapEntity shed = sheds[i].e;
                int area = sheds[i].area;
                bool hasBooster = true;
                if (thinning != null && allSheds)
                {
                    seenInArea.TryGetValue(area, out int ord);
                    seenInArea[area] = ord + 1;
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
                    spot = FindSpot(map, shed, zone, taken, out fallback);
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

        private static Vector3 FindSpot(MapData map, MapEntity shed, MapZone zone, List<Vector2> taken, out bool fallback)
        {
            fallback = false;
            Vector3 shedPos = new Vector3(shed.x, 0f, shed.z);
            if (zone == null) { fallback = true; return shedPos + new Vector3(MinRing, 0f, 0f); }

            float minX = zone.x - zone.width * 0.5f + Clearance, maxX = zone.x + zone.width * 0.5f - Clearance;
            float minZ = zone.z - zone.depth * 0.5f + Clearance, maxZ = zone.z + zone.depth * 0.5f - Clearance;
            int nx = Mathf.Max(1, Mathf.FloorToInt((maxX - minX) / GridCell) + 1);
            int nz = Mathf.Max(1, Mathf.FloorToInt((maxZ - minZ) / GridCell) + 1);

            var blockers = new List<Vector4>();   // cx, cz, halfW, halfD
            foreach (MapEntity e in map.entities)
            {
                if (e == null || !Blocks(e.Kind) || e.width <= 0f || e.depth <= 0f) continue;
                blockers.Add(new Vector4(e.x, e.z, e.width * 0.5f, e.depth * 0.5f));
            }
            foreach (Vector2 t in taken) blockers.Add(new Vector4(t.x, t.y, 0.5f, 0.5f));

            var free = new bool[nx, nz];
            for (int ix = 0; ix < nx; ix++)
                for (int iz = 0; iz < nz; iz++)
                {
                    float px = minX + ix * GridCell, pz = minZ + iz * GridCell;
                    // Overlapping zones: only a cell the map itself resolves to the shed's own zone is "inside its area"
                    // (the area gate hides everything tagged to any other zone).
                    MapZone at = map.ZoneAt(px, pz);
                    bool ok = at != null && at.id == zone.id;
                    for (int b = 0; b < blockers.Count && ok; b++)
                    {
                        Vector4 r = blockers[b];
                        if (Mathf.Abs(px - r.x) <= r.z + Clearance && Mathf.Abs(pz - r.y) <= r.w + Clearance) ok = false;
                    }
                    free[ix, iz] = ok;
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

        public const float DomeDiameter = 2.4f;

        private static VfxBurst s_shards;

        /// <summary>Builds the dome and the glowing line for <paramref name="t"/>. No colliders, no components robots could read.</summary>
        public static void BuildVisuals(ShedDeviceTether t)
        {
            var root = new GameObject("ShedDeviceTether (" + t.ShedId + ")");
            Vector3 domeCentre = t.Device != null ? t.Device.transform.position : t.DevicePos + Vector3.up * 0.6f;
            root.transform.position = domeCentre;

            var dome = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dome.name = "ShieldDome";
            dome.AddComponent<KeepsOwnMaterial>();   // the scenery surface sweep must leave the translucent shield alone
            Collider c = dome.GetComponent<Collider>();
            if (Application.isPlaying) UnityEngine.Object.Destroy(c); else UnityEngine.Object.DestroyImmediate(c);
            dome.transform.SetParent(root.transform, worldPositionStays: false);
            dome.transform.localScale = Vector3.one * DomeDiameter;
            var mr = dome.GetComponent<MeshRenderer>();
            Color shield = Green; shield.a = 0.30f;
            mr.sharedMaterial = VfxMaterials.AlphaBlendTinted(VfxMaterials.Solid(), shield);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            t.Dome = mr;

            var lineGo = new GameObject("TetherLine");
            lineGo.transform.SetParent(root.transform, worldPositionStays: false);
            lineGo.AddComponent<KeepsOwnMaterial>();
            var lr = lineGo.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = 2;
            lr.numCapVertices = 4;
            lr.widthMultiplier = 0.22f;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.textureMode = LineTextureMode.Stretch;
            lr.sharedMaterial = VfxMaterials.Additive(VfxMaterials.LineGlow());
            lr.startColor = Green;
            lr.endColor = Green;
            t.Line = lr;
            t.Root = root;
            UpdateLine(t);
        }

        public static void UpdateLine(ShedDeviceTether t)
        {
            if (t.Line == null || t.Shed == null) return;
            Vector3 from = t.Root != null ? t.Root.transform.position : t.DevicePos;
            Vector3 to = t.Shed.position + Vector3.up * Mathf.Max(0.6f, from.y);
            t.Line.SetPosition(0, from);
            t.Line.SetPosition(1, to);
        }

        /// <summary>Shed died: the dome is gone at once (with a short green shard burst), the line fades over
        /// <see cref="LineFadeSeconds"/>. <paramref name="withFx"/> false (a checkpoint restore replaying history) skips the burst
        /// and drops the line immediately.</summary>
        public static void ReleaseVisuals(ShedDeviceTether t, bool withFx)
        {
            // MV-1573: the dome is zone-tagged (MapRuntime tags it into the renderer-zone table, whose visibility pass sets
            // r.enabled every time the area is shown), so disabling the renderer is undone on the next refresh. Take the
            // shield object itself out of the scene and out of the zone table.
            if (t.Dome != null)
            {
                MaxWorlds.Arena.MapStaticBatchRoot.Active?.Unregister(new[] { t.Dome });
                GameObject domeGo = t.Dome.gameObject;
                t.Dome = null;
                if (domeGo != null)
                {
                    domeGo.SetActive(false);
                    if (Application.isPlaying) UnityEngine.Object.Destroy(domeGo); else UnityEngine.Object.DestroyImmediate(domeGo);
                }
            }
            if (!withFx || !Application.isPlaying)
            {
                if (t.Line != null) t.Line.enabled = false;
                t.LineFadeLeft = -1f;
                return;
            }
            t.LineFadeLeft = LineFadeSeconds;
            if (s_shards == null || s_shards.GameObject == null)
                s_shards = new VfxBurst("ShedShieldShards", VfxMaterials.Additive(VfxMaterials.Glow()), 80, 0f, perFrameCap: 4, stretched: true);
            Vector3 at = t.Root != null ? t.Root.transform.position : t.DevicePos;
            s_shards.Emit(at, 14, Vector3.up, 180f, 3f, 6f, 0.22f, 0.22f, 0.4f, 0.4f, Green, Color.white);
        }

        /// <summary>Advances the line's fade-out and keeps a live line glued to a (possibly mobile) shed.</summary>
        public static void Tick(ShedDeviceTether t, float dt)
        {
            if (t.Line == null || !t.Line.enabled) return;
            if (!t.Released) { UpdateLine(t); return; }
            if (t.LineFadeLeft < 0f) return;
            t.LineFadeLeft -= dt;
            if (t.LineFadeLeft <= 0f) { t.Line.enabled = false; t.LineFadeLeft = -1f; return; }
            Color c = Green; c.a = t.LineFadeLeft / LineFadeSeconds;
            t.Line.startColor = c;
            t.Line.endColor = c;
        }
    }
}
