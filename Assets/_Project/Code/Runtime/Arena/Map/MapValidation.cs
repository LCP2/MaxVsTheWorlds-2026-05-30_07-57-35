using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using MaxWorlds.Bosses;
using MaxWorlds.Enemies;

namespace MaxWorlds.Arena
{
    /// <summary>
    /// Refuses a map that would not play. Every rule here is one a playtest would otherwise have to
    /// find: a boss you cannot walk to, a gate with no key, a prop sitting on the spawn ring, a room
    /// so pinched there is nowhere to run. Authoring gets faster only if the feedback is instant, and
    /// this is where "instant" comes from — a bad number fails a test, not a build-and-deploy.
    ///
    /// <paramref name="reason"/> names EVERY breach found in one run, joined "; " (MV-879) — not just
    /// the first. A round trip that fixes one rule only to discover the next was already sitting there
    /// is a round trip the sweep should have collected up front; every rule below appends to a shared
    /// violations list and the sweep moves on to the next candidate rather than stopping.
    /// </summary>
    public static class MapValidation
    {
        /// <summary>How many violations <see cref="Validate"/>/<see cref="ValidateWorldConfig"/> will
        /// name before truncating with an "and N more" tail — a badly broken config can otherwise
        /// produce a wall of text nobody reads.</summary>
        private const int MaxReportedViolations = 50;

        /// <summary>Joins a phase's collected violations into the single <c>reason</c> string every
        /// caller already expects, capped at <see cref="MaxReportedViolations"/>. Null (not empty)
        /// when there is nothing to report, matching the old single-reason convention.</summary>
        private static string Join(List<string> violations)
        {
            if (violations.Count == 0) return null;
            if (violations.Count <= MaxReportedViolations) return string.Join("; ", violations);

            return string.Join("; ", violations.GetRange(0, MaxReportedViolations)) +
                   $"; and {violations.Count - MaxReportedViolations} more";
        }
        /// <summary>Narrowest doorway Max and a chasing swarm both fit through.</summary>
        public const float MinDoorway = 3f;

        /// <summary>Shortest a wall/fence may be and still read as a wall from the fixed 72°
        /// top-down camera. Not tied to Max's own 1.83 m height (<c>MaxRig.cs</c>) — a wall only needs
        /// enough vertical face to throw a clear silhouette against the floor, not to loom over him.
        /// Lowered from 2 m for the 0.6.1 lower-wall pass (MV-277); still comfortably above cover's own
        /// 1 m minimum (below), which only has to break a chase, not read as a boundary.</summary>
        public const float MinWallHeight = 1.5f;

        /// <summary>A room narrower than this is a corridor, not a room. Only enforced on rooms the
        /// author called a fight room (Open/Dense) — an entry patio is allowed to be tight, that is
        /// what makes the lawn beyond it read as a release.</summary>
        public const float MinFightRoomWidth = 18f;

        /// <summary>Clearance cover must leave outside a factory's spawn ring. Merely not touching the
        /// ring is not enough — a robot has a body, so a prop tangent to the ring still spawns robots
        /// halfway inside it.</summary>
        public const float SpawnClearance = 0.8f;

        /// <summary>How wide a factory's spawn ring is. Matches the EnemySpawner's radius.</summary>
        public const float SpawnRadius = 3.5f;

        /// <summary>Closest two sheds authored in the SAME area may sit, centre to centre (MV-475) —
        /// two <see cref="SpawnRadius"/> 3.5 m rings plus <see cref="SpawnClearance"/> 0.8 m each, plus
        /// a lane between them.</summary>
        public const float MinShedSeparation = 11f;

        /// <summary>Closest a shed may sit to its own area's walls (MV-475) — room for its spawn ring
        /// plus clearance without crowding the boundary.</summary>
        public const float MinShedWallMargin = 6f;

        /// <summary>Closest two bosses authored in the SAME area may sit, centre to centre (MV-561) —
        /// room enough for a fight with two Big Bermudas to not have them standing on top of each
        /// other.</summary>
        public const float MinBossSeparation = 10f;

        /// <summary>Closest a boss may sit to its own area's walls (MV-561).</summary>
        public const float MinBossWallMargin = 6f;

        /// <summary>Closest cover may sit to a boss inside a boss arena (MV-565), measured
        /// footprint-to-footprint between the cover's box and the boss's own authored size — not from
        /// the boss's centre point (MV-649). The old centre-point rule was written when a boss was
        /// 3x3 m; MV-621 doubled bosses to 6x6 m, which turned "12 m from centre" into a ~24 m ban that
        /// ate a boss arena's own body along with it. 2 m of clear ground round the boss's edge is
        /// enough that the boss and its telegraphs still read from any approach, while letting a
        /// designer wall the rest of the arena.</summary>
        public const float MinBossCoverClearance = 2f;

        /// <summary>Narrowest gap the player must always have to run through, at any depth of a
        /// room. A readability minimum — twice Max's 1.0 m body width — not a physical-fit check.</summary>
        public const float MinFreeChannel = 2f;

        /// <summary>Narrowest gap the under-route beneath a bridge must keep, at floor level, once its
        /// piers are placed (MV-711) — wider than the ordinary <see cref="MinFreeChannel"/> because the
        /// first pass under a bridge is deliberately a fuller room, not a corridor squeezed by columns.</summary>
        public const float MinBridgeUnderChannel = 6f;

        /// <summary>A bridge pier's own footprint for the under-route channel check (MV-711) — a single
        /// support column, not a wide obstacle.</summary>
        public const float BridgePierSize = 1f;

        /// <summary>Shortest ordinary cover may stand and still break a chase (MV-1181 — named here for
        /// the first time; it used to be a bare inline <c>1f</c> literal, unlike every other threshold
        /// in this file). Written with tactical cover (hedges, crates, barriers) in mind — a player
        /// is meant to be able to crouch-break line of sight behind it.</summary>
        public const float MinCoverHeight = 1f;

        /// <summary>Shortest the decorative street-furniture dressings in <see cref="LowProfileCoverDressings"/>
        /// may stand (MV-1181). A real café table (~0.8 m), planter box (~0.6 m) or bollard (~0.95 m)
        /// is genuinely under <see cref="MinCoverHeight"/> — that is what makes Market Street read as a
        /// believable street rather than a corridor of waist-high blocks. This floor still catches an
        /// authoring mistake (a dressing placed at near-zero height), it just doesn't hold decorative
        /// props to a bar meant for cover nobody is expected to hide behind.</summary>
        public const float MinLowProfileCoverHeight = 0.3f;

        /// <summary>Smallest footprint overlap between two cover pieces that counts as a real clash
        /// (MV-1202). <see cref="Geo.Epsilon"/>'s own 1 cm, matching every other tolerant comparison in
        /// this file — <c>Rect.Overlaps</c> itself is a bare strict comparison with no tolerance, so an
        /// end-to-end barrier wall or an L-corner authored with faces exactly coincident can round either
        /// side of zero in float32 depending on where in the world it sits (worst case measured ~31 µm;
        /// this is ~500x that). Both axes must clear this before the pair is reported.</summary>
        public const float MinCoverOverlap = Geo.Epsilon;

        /// <summary>Cover dressings exempt from <see cref="MinCoverHeight"/> in favour of the lower
        /// <see cref="MinLowProfileCoverHeight"/> (MV-1181, extended MV-1192) — additive alongside the
        /// existing <see cref="CoverKind.SeeThrough"/>/Hedge/Pipe move-only exemption in
        /// <see cref="MapRuntime.BuildCover"/>, same "narrows one check for named dressings, replaces
        /// nothing" pattern, just for the height floor instead of sight/shot blocking.</summary>
        public static readonly HashSet<CoverDressing> LowProfileCoverDressings = new HashSet<CoverDressing>
        {
            CoverDressing.CafeTable, CoverDressing.PlanterBox, CoverDressing.Bollard,
            CoverDressing.BikeRack, CoverDressing.Bench, CoverDressing.Bin,
            // MV-1215: the Reef's own low pieces — a planter row (~0.9 m) and a floor pipe run
            // (~0.5 m), same exemption World 2's pipes and the City's low furniture already get.
            CoverDressing.ReefPlanter, CoverDressing.ReefFloorPipe,
            // MV-1230: the Mothership's conveyor (0.6 m) — same reasoning, it's a floor-level belt,
            // not cover meant to break a chase.
            CoverDressing.ShipConveyor,
        };

        public static bool Validate(MapData map, out string reason)
        {
            if (map == null) { reason = "the map is null"; return false; }

            var violations = new List<string>();
            Structure(map, violations);
            Links(map, violations);
            Actors(map, violations);
            Reachable(map, violations);
            Cover(map, violations);

            reason = Join(violations);
            return violations.Count == 0;
        }

        private static void Structure(MapData map, List<string> violations)
        {
            if (map.zones == null || map.zones.Length == 0)
            {
                violations.Add("the map has no zones — there is nothing to stand in");
                return; // nothing further to sweep without zones
            }

            if (map.wallHeight < MinWallHeight)
                violations.Add($"wallHeight {map.wallHeight} is too short to read as a wall (min {MinWallHeight})");

            if (map.wallThickness <= 0f)
                violations.Add("wallThickness must be positive");

            var seen = new HashSet<string>();
            foreach (MapZone z in map.zones)
            {
                if (z == null) { violations.Add("a zone is null"); continue; }

                if (string.IsNullOrWhiteSpace(z.id))
                { violations.Add("a zone has no id — links refer to zones by id"); continue; }

                if (!seen.Add(z.id))
                    violations.Add($"two zones share the id '{z.id}'");

                if (z.width <= 0f || z.depth <= 0f)
                { violations.Add($"zone '{z.id}' has no area ({z.width}×{z.depth})"); continue; }

                // A room you are meant to fight in has to be one you can circle in (the lesson of the
                // 9 m corridor that read as a path and played as a treadmill).
                bool isFightRoom = z.Kind == ZoneKind.Open || z.Kind == ZoneKind.Dense || z.Kind == ZoneKind.Boss;
                if (isFightRoom && Mathf.Min(z.width, z.depth) < MinFightRoomWidth)
                {
                    violations.Add($"zone '{z.id}' is a {z.type} room but only {Mathf.Min(z.width, z.depth):0.#} m " +
                             $"across — under {MinFightRoomWidth} m there is no room to circle-strafe");
                }
            }
        }

        private static void Links(MapData map, List<string> violations)
        {
            if (map.links != null)
            {
                foreach (MapLink link in map.links)
                {
                    if (link == null) { violations.Add("a link is null"); continue; }

                    bool fromMissing = map.Zone(link.from) == null;
                    bool toMissing = map.Zone(link.to) == null;
                    if (fromMissing)
                        violations.Add($"link references zone '{link.from}', which does not exist");
                    if (toMissing)
                        violations.Add($"link references zone '{link.to}', which does not exist");
                    if (fromMissing || toMissing) continue;

                    if (!MapGeometry.Doorway(map, link, out _, out _, out Span hole))
                    {
                        violations.Add($"zones '{link.from}' and '{link.to}' are linked but do not share an edge — " +
                                 "move one so they touch, or the doorway cuts nothing");
                        continue;
                    }

                    if (hole.Length < MinDoorway - Geo.Epsilon)
                    {
                        violations.Add($"the doorway between '{link.from}' and '{link.to}' is {hole.Length:0.#} m — " +
                                 $"under {MinDoorway} m Max and the swarm cannot both get through");
                    }

                    if (!string.IsNullOrEmpty(link.gate) && map.Entity(link.gate) == null)
                        violations.Add($"link '{link.from}'→'{link.to}' names gate '{link.gate}', which does not exist");
                }
            }

            // A gate that fills no doorway is a slab standing in a field. An area gate (WV-222) is the
            // same claim about a different entity kind — it seals a doorway exactly like the
            // scene-adopted Gate does, it just opens on its own HP instead of a factory's death.
            foreach (MapEntity e in Kind(map, EntityKind.Gate))
                if (!FillsADoorway(map, e.id))
                    violations.Add($"gate '{e.id}' does not fill any doorway — no link names it");

            foreach (MapEntity e in Kind(map, EntityKind.AreaGate))
                if (!FillsADoorway(map, e.id))
                    violations.Add($"area gate '{e.id}' does not fill any doorway — no link names it");
        }

        private static bool FillsADoorway(MapData map, string entityId)
        {
            if (map.links != null)
                foreach (MapLink link in map.links)
                    if (link != null && link.gate == entityId) return true;
            return false;
        }

        private static void Actors(MapData map, List<string> violations)
        {
            if (map.entities != null)
            {
                foreach (MapEntity e in map.entities)
                {
                    if (e == null) { violations.Add("an entity is null"); continue; }

                    if (string.IsNullOrWhiteSpace(e.id))
                    { violations.Add($"a {e.kind} entity has no id"); continue; }

                    if (e.Kind == EntityKind.Unknown)
                    { violations.Add($"entity '{e.id}' has unknown kind '{e.kind}'"); continue; }

                    // A gate stands ON a wall line, so it is legitimately outside every room — true of
                    // an area gate (WV-222) exactly as it is the scene-adopted one. Anything else
                    // authored outside a room is standing in the void.
                    if (e.Kind != EntityKind.Gate && e.Kind != EntityKind.AreaGate && map.ZoneAt(e.x, e.z) == null)
                        violations.Add($"'{e.id}' is at ({e.x}, {e.z}), which is not inside any zone");
                }
            }

            var spawns = Kind(map, EntityKind.PlayerSpawn);
            if (spawns.Count != 1)
                violations.Add($"the map has {spawns.Count} player spawns — it needs exactly one");

            foreach (MapEntity gate in Kind(map, EntityKind.Gate))
            {
                string[] keys = gate.Keys;
                if (keys.Length == 0)
                {
                    violations.Add($"gate '{gate.id}' has no opensOn — a locked door with no key is a dead end");
                    continue;
                }

                // Every key, not just the first: a gate that names two factories and gets one of the
                // names wrong is a gate that can never open, and it would play as a finished level
                // that simply refuses to end.
                var named = new HashSet<string>();
                foreach (string id in keys)
                {
                    MapEntity key = map.Entity(id);
                    if (key == null || key.Kind != EntityKind.Factory)
                    {
                        violations.Add($"gate '{gate.id}' opens on '{id}', which is not a factory in this map");
                        continue;
                    }

                    if (!named.Add(id))
                        violations.Add($"gate '{gate.id}' names factory '{id}' twice");
                }
            }

            foreach (MapEntity boss in Kind(map, EntityKind.Boss))
            {
                MapZone zone = map.ZoneAt(boss.x, boss.z);
                if (zone != null && zone.Kind != ZoneKind.Boss)
                    violations.Add($"boss '{boss.id}' stands in '{zone.id}', which is not a boss zone");
            }
        }

        /// <summary>Can Max actually walk from where he spawns to the boss? Gates do not block this —
        /// they open. A map that fails here is one where the run cannot be finished, which is the one
        /// bug a layout must never ship with.</summary>
        private static void Reachable(MapData map, List<string> violations)
        {
            MapEntity spawn = map.First(EntityKind.PlayerSpawn);
            MapZone from = spawn == null ? null : map.ZoneAt(spawn.x, spawn.z);
            if (from == null) { violations.Add("the player spawn is not inside a zone"); return; }

            var reached = new HashSet<string> { from.id };
            var queue = new Queue<string>();
            queue.Enqueue(from.id);

            while (queue.Count > 0)
            {
                string here = queue.Dequeue();
                if (map.links == null) break;

                foreach (MapLink link in map.links)
                {
                    if (link == null) continue;
                    string next = link.from == here ? link.to
                                : link.to == here ? link.from
                                : null;

                    if (next != null && reached.Add(next)) queue.Enqueue(next);
                }
            }

            foreach (MapZone z in map.zones)
            {
                if (z != null && z.Kind == ZoneKind.Boss && !reached.Contains(z.id))
                {
                    violations.Add($"the boss zone '{z.id}' cannot be walked to from the player spawn — " +
                             "no chain of links reaches it");
                }
            }
        }

        private static void Cover(MapData map, List<string> violations)
        {
            List<MapEntity> cover = Kind(map, EntityKind.Cover);
            List<MapEntity> factories = Kind(map, EntityKind.Factory);
            // MV-860: a Replicator no longer shares the shed's blanket all-round spawn ring — Lee's
            // World 2 v3 lanes pack pipe barriers close enough on the sides that the old 4.3 m circle
            // could never hold. It keeps its own directional IN-lane/OUT-pad check instead, below.
            List<MapEntity> replicators = Kind(map, EntityKind.Replicator);
            List<MapEntity> bosses = Kind(map, EntityKind.Boss);

            for (int i = 0; i < cover.Count; i++)
            {
                MapEntity c = cover[i];
                ArenaCover body = c.ToCover();

                bool lowProfile = LowProfileCoverDressings.Contains(c.Dressing);
                float minHeight = lowProfile ? MinLowProfileCoverHeight : MinCoverHeight;
                if (c.height < minHeight)
                {
                    violations.Add(lowProfile
                        ? $"'{c.id}' is {c.height} m tall — under the {minHeight:0.#} m floor for low-profile street furniture"
                        : $"'{c.id}' is {c.height} m tall — too short to break a chase (min {minHeight:0.#} m)");
                }

                MapZone zone = map.ZoneAt(c.x, c.z);
                if (zone != null && zone.Kind == ZoneKind.Boss)
                {
                    List<MapEntity> zoneBosses = bosses.FindAll(b => map.ZoneAt(b.x, b.z) == zone);
                    if (zoneBosses.Count == 0)
                    {
                        violations.Add($"'{c.id}' is cover in the boss arena '{zone.id}' — the boss fight is " +
                                 "readability-first and stays open");
                    }
                    else
                    {
                        foreach (MapEntity boss in zoneBosses)
                        {
                            float dist = body.DistanceTo(boss.ToCover());
                            if (dist < MinBossCoverClearance)
                            {
                                violations.Add($"'{c.id}' is {dist:0.#} m from boss '{boss.id}' — a boss arena needs " +
                                         $"{MinBossCoverClearance:0.#} m of clear ground round every boss");
                            }
                        }
                    }
                }

                foreach (MapEntity f in factories)
                {
                    if (body.DistanceTo(f.CenterXz) < SpawnRadius + SpawnClearance)
                        violations.Add($"'{c.id}' crowds '{f.id}'s spawn ring — robots would spawn inside it");
                }

                // MV-860: a Replicator's own two rects — the IN-face lane a lured robot actually walks,
                // and the OUT-face pad its twins emit onto — replace the blanket ring above for this
                // kind. Solid cover or a move-blocking pipe barrier (built as an ordinary Cover entity,
                // see WorldReplicator.facing's own doc comment) is not allowed in either.
                foreach (MapEntity r in replicators)
                {
                    if (body.Footprint.Overlaps(ReplicatorInLane(r)))
                    {
                        violations.Add($"'{c.id}' blocks '{r.id}'s IN lane — the queue that walks to its hatch " +
                                 $"needs a clear {ReplicatorLaneWidth:0.#} x {ReplicatorLaneDepth:0.#} m lane in front of it");
                    }
                    if (body.Footprint.Overlaps(ReplicatorOutPad(r)))
                    {
                        violations.Add($"'{c.id}' blocks '{r.id}'s OUT pad — its twins emit there and need a " +
                                 $"clear {ReplicatorPadWidth:0.#} x {ReplicatorPadDepth:0.#} m pad in front of it");
                    }
                }

                for (int j = i + 1; j < cover.Count; j++)
                {
                    Rect other = cover[j].ToCover().Footprint;
                    float ovX = Mathf.Min(body.Footprint.xMax, other.xMax) - Mathf.Max(body.Footprint.xMin, other.xMin);
                    float ovZ = Mathf.Min(body.Footprint.yMax, other.yMax) - Mathf.Max(body.Footprint.yMin, other.yMin);
                    if (ovX > MinCoverOverlap && ovZ > MinCoverOverlap)
                        violations.Add($"'{c.id}' overlaps '{cover[j].id}' by {ovX:0.###} x {ovZ:0.###} m");
                }
            }

            // Sweep every room: at no depth may cover pinch it shut. The player must always have
            // somewhere to run. One reported violation per zone (not one per 0.5 m step) — the same
            // pinch would otherwise repeat dozens of times and flood the report.
            foreach (MapZone z in map.zones)
            {
                if (z == null || z.width < MinFreeChannel) continue;

                for (float depth = z.ZMin; depth <= z.ZMax; depth += 0.5f)
                {
                    float widest = FreeChannelAt(z, cover, depth);
                    if (widest < MinFreeChannel - 1e-3f)
                    {
                        violations.Add($"cover pinches '{z.id}' shut at z={depth:0.#} " +
                                 $"(widest crossing {widest:0.#} m, floor {MinFreeChannel:0.#} m)");
                        break;
                    }
                }
            }
        }

        /// <summary>Widest continuous gap a player can run through at depth <paramref name="z"/>,
        /// across a room. Note it is the WIDEST gap, not the sum of the gaps — three 2 m slots are not
        /// a 6 m channel.</summary>
        public static float FreeChannelAt(MapZone zone, IReadOnlyList<MapEntity> cover, float z)
        {
            float min = zone.XMin, max = zone.XMax;

            var blocked = new List<Span>();
            foreach (MapEntity c in cover)
            {
                Rect r = c.ToCover().Footprint;
                if (z < r.yMin || z > r.yMax) continue;
                if (r.xMax < min || r.xMin > max) continue;
                blocked.Add(new Span(Mathf.Max(r.xMin, min), Mathf.Min(r.xMax, max)));
            }
            blocked.Sort((a, b) => a.Min.CompareTo(b.Min));

            float widest = 0f, cursor = min;
            foreach (Span b in blocked)
            {
                if (b.Min > cursor) widest = Mathf.Max(widest, b.Min - cursor);
                cursor = Mathf.Max(cursor, b.Max);
            }
            return Mathf.Max(widest, max - cursor);
        }

        /// <summary>MV-860: how deep (away from the box) and wide a Replicator's IN-face lane must stay
        /// clear — the queue a lured robot actually walks in on. Replaces the old blanket
        /// <see cref="SpawnRadius"/>+<see cref="SpawnClearance"/> ring for this one entity kind, since
        /// its lure/twin geometry is direction-specific (see <see cref="MaxWorlds.Factories.Replicator"/>).</summary>
        public const float ReplicatorLaneDepth = 3f;
        public const float ReplicatorLaneWidth = 2f;

        /// <summary>MV-860: same idea as the lane above, but for the OUT face — twins emit right there,
        /// not down a walked queue, so it only needs a short pad, not a lane.</summary>
        public const float ReplicatorPadDepth = 2f;
        public const float ReplicatorPadWidth = 2f;

        /// <summary>The world-XZ unit vector a Replicator's <see cref="MapEntity.facing"/> names — the
        /// same N=+Z/E=+X/S=-Z/W=-X compass <see cref="MapRuntime"/>'s own deck-wall code already uses.
        /// Unrecognised/empty falls back to "S", same default <see cref="WorldReplicator.facing"/> and
        /// <see cref="MaxWorlds.Factories.Replicator.SetFacing"/> use.</summary>
        private static Vector2 FacingDirection(string facing) => facing switch
        {
            "N" => new Vector2(0f, 1f),
            "E" => new Vector2(1f, 0f),
            "W" => new Vector2(-1f, 0f),
            _ => new Vector2(0f, -1f),
        };

        /// <summary>A rect starting at the box face <paramref name="boxHalfExtent"/> out from
        /// <paramref name="boxCenter"/> along <paramref name="dir"/>, running <paramref name="depth"/>
        /// further out, <paramref name="width"/> wide across the face — <paramref name="dir"/> is always
        /// axis-aligned (N/E/S/W only, no diagonal facings), so this is always an axis-aligned rect.</summary>
        private static Rect DirectionalRect(Vector2 boxCenter, float boxHalfExtent, Vector2 dir, float depth, float width)
        {
            Vector2 faceCenter = boxCenter + dir * boxHalfExtent;
            Vector2 farCenter = faceCenter + dir * depth;
            bool alongZ = Mathf.Abs(dir.y) > 0.5f; // N/S face: depth runs along Z, width across X
            return alongZ
                ? new Rect(boxCenter.x - width * 0.5f, Mathf.Min(faceCenter.y, farCenter.y), width, depth)
                : new Rect(Mathf.Min(faceCenter.x, farCenter.x), boxCenter.y - width * 0.5f, depth, width);
        }

        /// <summary>MV-860: the lane in front of Replicator <paramref name="r"/>'s own IN face.</summary>
        private static Rect ReplicatorInLane(MapEntity r) =>
            DirectionalRect(r.CenterXz, r.width * 0.5f, FacingDirection(r.facing), ReplicatorLaneDepth, ReplicatorLaneWidth);

        /// <summary>MV-860: the pad in front of Replicator <paramref name="r"/>'s own OUT face — the
        /// opposite side to the IN face.</summary>
        private static Rect ReplicatorOutPad(MapEntity r) =>
            DirectionalRect(r.CenterXz, r.width * 0.5f, -FacingDirection(r.facing), ReplicatorPadDepth, ReplicatorPadWidth);

        public static List<MapEntity> Kind(MapData map, EntityKind kind)
        {
            var found = new List<MapEntity>();
            if (map?.entities == null) return found;

            foreach (MapEntity e in map.entities)
                if (e != null && e.Kind == kind) found.Add(e);

            return found;
        }

        // ---------------------------------------------------------------------------------------
        // World-config validation (MV-267) — the 2D-area-placement + gates-on-any-wall-at-a-fraction
        // schema (Confluence MVW 34439170 §7). This runs BEFORE a WorldConfig is converted to a
        // MapData (WorldMapLoader): it is the only place that still knows which WALL and FRACTION a
        // gate was authored against, which is lost the moment it becomes an absolute doorway. Once
        // converted, the resulting MapData still passes through the ordinary Validate() above —
        // belt and suspenders, and it is what actually proves "renders with correctly aligned
        // openings" rather than merely "the numbers were self-consistent".
        // ---------------------------------------------------------------------------------------

        /// <summary>Closest an authored garrison entry (MV-559) may sit to a piece of cover — the
        /// entry's own collider radius plus a 0.1 m margin (MV-655): enough to refuse a robot authored
        /// inside a hedge, while letting one stand in a gap it physically fits through. A flat 1 m
        /// (pre-MV-655) was roughly double the widest body (the Brute's 0.6 m radius) and rejected ANY
        /// robot the designer drew against cover, because a cell centre on the 1 m design grid sits
        /// exactly 0.5 m from an adjacent hedge face.</summary>
        public static float MinGarrisonCoverGap(EnemyKind kind) =>
            EnemyArchetype.Of(kind).ColliderRadius + 0.1f;

        /// <summary>Clearance a non-robot placement (<see cref="WorldMapLoader.IsClearForCache"/>'s
        /// parts-cache pickup) must keep from cover — unrelated to any specific robot's collider, so
        /// unlike <see cref="MinGarrisonCoverGap"/> it keeps the original flat 1 m rather than following
        /// MV-655's per-robot gap.</summary>
        public const float MinPickupCoverGap = 1f;

        /// <summary>MV-1315: clearance a City pylon's footprint must keep from cover and gates, matching
        /// <see cref="MinBossCoverClearance"/> — chosen over MV-1308's original 3.0 m ask, which no
        /// existing cover-clearance rule in this project reaches and which 11 of the City's 98 required
        /// pylon instances could not clear anywhere in their authored 6-10 m ring (Lee's full 360° x
        /// 6-10 m sweep, MV-1315). One named exemption below; every other relay's pylon(s) resolve to
        /// this value via <see cref="RequiredPylonCoverClearance"/>.</summary>
        public const float MinPylonCoverClearance = 2f;

        /// <summary>MV-1315: the one relay <see cref="MinPylonCoverClearance"/> still cannot reach — a5
        /// (Back Alleys)'s a5_rep1, whose full ring sweep measures 1.85 m best-case against authored
        /// cover that is not to be thinned or moved (docs/DECISIONS.md section 4, Authority). Named by
        /// its <see cref="MaxWorlds.Factories.Pylon.Feeds"/> target id, not by pylon id — the exemption
        /// is the relay being fed, not any particular pylon instance.</summary>
        public const string PylonClearanceExemptFeeds = "a5_rep1";

        /// <summary>MV-1315: the exempted clearance for the pylon feeding <see cref="PylonClearanceExemptFeeds"/>
        /// — its measured best case, not a round number.</summary>
        public const float PylonClearanceExemptValue = 1.85f;

        /// <summary>MV-1315: the cover/gate clearance a City pylon feeding <paramref name="feedsId"/> must
        /// clear — <see cref="MinPylonCoverClearance"/> for every relay except the one named exemption
        /// above.</summary>
        public static float RequiredPylonCoverClearance(string feedsId) =>
            feedsId == PylonClearanceExemptFeeds ? PylonClearanceExemptValue : MinPylonCoverClearance;

        public static bool ValidateWorldConfig(WorldConfig cfg, out string reason)
        {
            if (cfg == null) { reason = "the world config is null"; return false; }

            var violations = new List<string>();
            WorldAreas(cfg, violations);
            WorldSheds(cfg, violations);
            WorldBosses(cfg, violations);
            WorldBossKinds(cfg, violations);
            WorldGarrison(cfg, violations);
            WorldLurkerGrates(cfg, violations);
            WorldGates(cfg, violations);
            WorldReachability(cfg, violations);
            WorldPylonReachability(cfg, violations);
            WorldPylonGuns(cfg, violations);
            WorldPylonPlacement(cfg, violations);
            WorldPylonChains(cfg, violations);
            WorldPacing(cfg, violations);
            WorldVerticality(cfg, violations);
            WorldBridges(cfg, violations);
            WorldChallengePads(cfg, violations);

            reason = Join(violations);
            return violations.Count == 0;
        }

        /// <summary>MV-1649: a challenge pad's w and d must each be at least <see cref="WorldChallenge.MinSide"/>.</summary>
        private static void WorldChallengePads(WorldConfig cfg, List<string> violations)
        {
            foreach (WorldArea a in cfg.areas ?? Array.Empty<WorldArea>())
                foreach (WorldChallenge c in a?.challenges ?? Array.Empty<WorldChallenge>())
                    if (c != null && (c.w < WorldChallenge.MinSide || c.d < WorldChallenge.MinSide))
                        violations.Add($"challenge pad '{c.id}' is {c.w} x {c.d} m - each side must be at least {WorldChallenge.MinSide} m");
        }

        /// <summary>World-level bridges (MV-711): every violation across every bridge is collected and
        /// reported together — the same collector shape every other rule in this file now uses
        /// (MV-879).</summary>
        private static void WorldBridges(WorldConfig cfg, List<string> violations)
        {
            var deckRects = new List<Rect>();
            foreach (WorldArea a in cfg.areas)
                foreach (WorldDeck d in a.decks ?? Array.Empty<WorldDeck>())
                    if (d != null) deckRects.Add(a.WorldRectOf(d.x, d.z, d.w, d.d));

            var bridgeRects = new List<(string id, Rect rect)>();
            var seenIds = new HashSet<string>();

            foreach (WorldBridge b in cfg.bridges ?? Array.Empty<WorldBridge>())
            {
                if (b == null) { violations.Add("a bridge is null"); continue; }
                if (string.IsNullOrWhiteSpace(b.id)) { violations.Add("a bridge has no id"); continue; }
                if (!seenIds.Add(b.id)) { violations.Add($"two bridges share the id '{b.id}'"); continue; }

                if (b.width < MinDoorway)
                    violations.Add($"bridge '{b.id}' is {b.width} m wide — under {MinDoorway} m Max and a swarm cannot both fit across");

                if (!b.TryResolveFootprint(cfg, out Rect rect, out string endReason))
                {
                    violations.Add(endReason);
                    continue; // no resolved footprint to check overlap/piers against
                }

                bridgeRects.Add((b.id, rect));

                foreach (Rect deckRect in deckRects)
                    if (rect.Overlaps(deckRect))
                        violations.Add($"bridge '{b.id}' overlaps a deck");

                foreach (WorldBridgePier pier in b.piers ?? Array.Empty<WorldBridgePier>())
                {
                    if (pier == null) { violations.Add($"bridge '{b.id}' has a null pier"); continue; }

                    WorldArea under = AreaAt(cfg, pier.x, pier.z);
                    if (under == null) continue; // nothing under this pier to pinch

                    var blockers = new List<(float x, float z, float size)> { (pier.x, pier.z, BridgePierSize) };
                    foreach (WorldCover c in under.cover ?? Array.Empty<WorldCover>())
                        if (c != null) blockers.Add((c.x, c.z, Mathf.Max(c.width, c.depth)));
                    foreach (WorldBridge other in cfg.bridges)
                    {
                        if (other == null || other == b) continue;
                        foreach (WorldBridgePier op in other.piers ?? Array.Empty<WorldBridgePier>())
                            if (op != null && AreaAt(cfg, op.x, op.z) == under)
                                blockers.Add((op.x, op.z, BridgePierSize));
                    }

                    float channel = UnderChannelAt(under, blockers, pier.z);
                    if (channel < MinBridgeUnderChannel)
                    {
                        violations.Add($"bridge '{b.id}' pier at ({pier.x:0.#}, {pier.z:0.#}) leaves only " +
                                       $"{channel:0.#} m clear under '{under.id}' — under {MinBridgeUnderChannel} m " +
                                       "the under-route pinches shut");
                    }
                }
            }

            for (int i = 0; i < bridgeRects.Count; i++)
            for (int j = i + 1; j < bridgeRects.Count; j++)
                if (bridgeRects[i].rect.Overlaps(bridgeRects[j].rect))
                    violations.Add($"bridge '{bridgeRects[i].id}' overlaps bridge '{bridgeRects[j].id}'");
        }

        private static WorldArea AreaAt(WorldConfig cfg, float x, float z)
        {
            foreach (WorldArea a in cfg.areas)
                if (a != null && a.Footprint.Contains(new Vector2(x, z))) return a;
            return null;
        }

        /// <summary>Widest continuous gap along X at depth <paramref name="z"/> inside <paramref name="area"/>,
        /// once <paramref name="blockers"/> (a bridge's own piers plus the area's authored cover) are
        /// placed — the pre-conversion, World-config-space counterpart of <see cref="FreeChannelAt"/>,
        /// needed here because bridge validation runs before a <see cref="MapData"/> exists to sweep.</summary>
        private static float UnderChannelAt(WorldArea area, List<(float x, float z, float size)> blockers, float z)
        {
            float min = area.XMin, max = area.XMax;

            var blocked = new List<Span>();
            foreach (var (bx, bz, size) in blockers)
            {
                float half = size * 0.5f;
                if (z < bz - half || z > bz + half) continue;
                blocked.Add(new Span(Mathf.Max(bx - half, min), Mathf.Min(bx + half, max)));
            }
            blocked.Sort((a, b) => a.Min.CompareTo(b.Min));

            float widest = 0f, cursor = min;
            foreach (Span b in blocked)
            {
                if (b.Min > cursor) widest = Mathf.Max(widest, b.Min - cursor);
                cursor = Mathf.Max(cursor, b.Max);
            }
            return Mathf.Max(widest, max - cursor);
        }

        /// <summary>Sludge/deck/ramp rects (MV-692): (a) every rect must lie inside its own area's
        /// floor; (b) a deck may not overlap floor-level cover/a shed/a boss that stands as tall as or
        /// taller than the deck itself — an overlap with something SHORTER than the deck is exactly the
        /// "deck OVER cover" case the design wants, so it is not an error; and a ramp must touch exactly
        /// one deck rect edge, since that adjacency is how <see cref="WorldMapLoader"/> orients it.
        /// A deck with no ramp reaching it is deliberately NOT checked here — until deck gates ship
        /// (MV-697) that is a validation WARNING (logged by <see cref="WorldMapLoader"/> at load time),
        /// not a reason to refuse the whole config.</summary>
        private static void WorldVerticality(WorldConfig cfg, List<string> violations)
        {
            foreach (WorldArea a in cfg.areas)
            {
                var deckRects = new List<Rect>();

                foreach (WorldDeck deck in a.decks ?? Array.Empty<WorldDeck>())
                {
                    if (deck == null) { violations.Add($"area '{a.id}' has a null deck"); continue; }

                    Rect rect = a.WorldRectOf(deck.x, deck.z, deck.w, deck.d);
                    if (!RectInsideArea(rect, a))
                    { violations.Add($"area '{a.id}': deck '{deck.id}' rect falls outside the area floor"); continue; }

                    deckRects.Add(rect);
                    float deckHeight = deck.height > 0f ? deck.height : (cfg.dials?.deckHeight ?? 2.5f);

                    foreach (WorldCover c in a.cover)
                    {
                        if (c == null) continue;
                        var coverRect = new Rect(c.x - c.width * 0.5f, c.z - c.depth * 0.5f, c.width, c.depth);
                        if (rect.Overlaps(coverRect) && c.height >= deckHeight)
                        {
                            violations.Add($"area '{a.id}': deck '{deck.id}' (height {deckHeight:0.#} m) overlaps " +
                                     $"cover '{c.id}', which stands {c.height:0.#} m tall — too tall to sit under it");
                        }
                    }

                    foreach (WorldShed s in a.Sheds())
                    {
                        var shedRect = new Rect(s.x - WorldMapLoader.ShedFootprint * 0.5f,
                            s.z - WorldMapLoader.ShedFootprint * 0.5f, WorldMapLoader.ShedFootprint, WorldMapLoader.ShedFootprint);
                        if (rect.Overlaps(shedRect) && WorldMapLoader.ShedHeight >= deckHeight)
                        {
                            violations.Add($"area '{a.id}': deck '{deck.id}' (height {deckHeight:0.#} m) overlaps a shed " +
                                     $"— too tall to sit under it");
                        }
                    }

                    foreach (WorldBoss b in a.Bosses())
                    {
                        float bw = b.size?.w ?? 3.5f, bd = b.size?.d ?? 3.5f;
                        var bossRect = new Rect(b.x - bw * 0.5f, b.z - bd * 0.5f, bw, bd);
                        if (rect.Overlaps(bossRect) && WorldMapLoader.BossHeight >= deckHeight)
                        {
                            violations.Add($"area '{a.id}': deck '{deck.id}' (height {deckHeight:0.#} m) overlaps boss " +
                                     $"'{b.id}' — too tall to sit under it");
                        }
                    }
                }

                foreach (WorldSludge s in a.sludge ?? Array.Empty<WorldSludge>())
                {
                    if (s == null) { violations.Add($"area '{a.id}' has a null sludge rect"); continue; }
                    Rect rect = a.WorldRectOf(s.x, s.z, s.w, s.d);
                    if (!RectInsideArea(rect, a))
                        violations.Add($"area '{a.id}': sludge '{s.id}' rect falls outside the area floor");
                }

                var rampRects = new List<(string id, Rect rect)>();
                foreach (WorldRamp r in a.ramps ?? Array.Empty<WorldRamp>())
                {
                    if (r == null) { violations.Add($"area '{a.id}' has a null ramp"); continue; }
                    Rect rect = a.WorldRectOf(r.x, r.z, r.w, r.d);
                    if (!RectInsideArea(rect, a))
                    { violations.Add($"area '{a.id}': ramp '{r.id}' rect falls outside the area floor"); continue; }

                    int touches = 0;
                    foreach (Rect deckRect in deckRects)
                        if (TouchesEdge(rect, deckRect)) touches++;

                    if (touches != 1)
                    {
                        violations.Add($"area '{a.id}': ramp '{r.id}' must touch exactly one deck — touches {touches}");
                        continue;
                    }

                    rampRects.Add((r.id, rect));
                }

                // MV-697: a hatch is a locked opening ON a deck cell, not free-floating geometry — it
                // must sit inside its own area's floor AND actually overlap one of that area's decks,
                // or there is no deck for WorldMapLoader to resolve its built height from.
                foreach (WorldHatch h in a.hatches ?? Array.Empty<WorldHatch>())
                {
                    if (h == null) { violations.Add($"area '{a.id}' has a null hatch"); continue; }

                    Rect rect = a.WorldRectOf(h.x, h.z, h.w, h.d);
                    if (!RectInsideArea(rect, a))
                    { violations.Add($"area '{a.id}': hatch '{h.id}' rect falls outside the area floor"); continue; }

                    bool onDeck = false;
                    foreach (Rect deckRect in deckRects)
                        if (deckRect.Overlaps(rect)) { onDeck = true; break; }

                    if (!onDeck)
                    { violations.Add($"area '{a.id}': hatch '{h.id}' does not sit on any of the area's deck cells"); continue; }

                    // MV-829: overlapping SOME deck cell is not enough — a3_hatch2 shipped on its
                    // deck's west edge while a3_ramp2 climbed to the east edge, so the flat panel sat
                    // over the wrong side and never blocked the actual approach. A hatch guards a given
                    // ramp only if it (a) actually reaches the same deck-boundary line the ramp touches
                    // — not merely overlapping the deck somewhere else on it, which is all a3_hatch2's
                    // bug ever did — and (b) its span along that boundary overlaps the ramp's own span,
                    // so it blocks the ramp's actual mouth rather than some unrelated stretch of the
                    // same edge. Deliberately NOT "hatch touches exactly one edge": a6/a11's hatches
                    // span their deck's full (3 m) width, so they legitimately touch BOTH side edges at
                    // once — only the edge-reach + span-overlap pair distinguishes a real guard from a
                    // hatch parked on the wrong side.
                    bool sitsAtRampEdge = false;
                    var nearbyRamps = new List<string>();
                    foreach (Rect deckRect in deckRects)
                    {
                        if (!deckRect.Overlaps(rect)) continue;

                        foreach (var (rampId, rampRect) in rampRects)
                        {
                            if (!TryOuterEdge(rampRect, deckRect, out EdgeSide rampSide)) continue;
                            nearbyRamps.Add(rampId);

                            bool guardsThisRamp = rampSide switch
                            {
                                EdgeSide.West => Geo.Same(rect.xMin, deckRect.xMin) &&
                                                  RangesOverlap(rect.yMin, rect.yMax, rampRect.yMin, rampRect.yMax),
                                EdgeSide.East => Geo.Same(rect.xMax, deckRect.xMax) &&
                                                  RangesOverlap(rect.yMin, rect.yMax, rampRect.yMin, rampRect.yMax),
                                EdgeSide.South => Geo.Same(rect.yMin, deckRect.yMin) &&
                                                   RangesOverlap(rect.xMin, rect.xMax, rampRect.xMin, rampRect.xMax),
                                EdgeSide.North => Geo.Same(rect.yMax, deckRect.yMax) &&
                                                   RangesOverlap(rect.xMin, rect.xMax, rampRect.xMin, rampRect.xMax),
                                _ => false,
                            };
                            if (guardsThisRamp) sitsAtRampEdge = true;
                        }
                    }

                    if (!sitsAtRampEdge)
                    {
                        string ramps = nearbyRamps.Count > 0 ? string.Join(", ", nearbyRamps) : "no ramp reaching its deck";
                        violations.Add($"area '{a.id}': hatch '{h.id}' sits on the wrong edge of its deck — " +
                                 $"it must sit where ramp {ramps} arrives, not the opposite side");
                        continue;
                    }

                    if (!ValidateOpensWith(cfg, "hatch", h.id, h.opensWith, out string opensReason))
                        violations.Add(opensReason);
                }
            }
        }

        private enum EdgeSide { North, South, East, West }

        /// <summary>Which edge of <paramref name="deck"/> does <paramref name="rect"/> touch from
        /// OUTSIDE it (a ramp arriving at a deck) — mirrors <see cref="TouchesEdge"/>'s own adjacency
        /// test but names WHICH of the four edges matched, since <see cref="WorldVerticality"/>'s new
        /// hatch rule (MV-829) needs to check a hatch reaches that SAME boundary line.</summary>
        private static bool TryOuterEdge(Rect rect, Rect deck, out EdgeSide side)
        {
            if (Geo.Same(rect.xMax, deck.xMin) && RangesOverlap(rect.yMin, rect.yMax, deck.yMin, deck.yMax))
            { side = EdgeSide.West; return true; }
            if (Geo.Same(rect.xMin, deck.xMax) && RangesOverlap(rect.yMin, rect.yMax, deck.yMin, deck.yMax))
            { side = EdgeSide.East; return true; }
            if (Geo.Same(rect.yMax, deck.yMin) && RangesOverlap(rect.xMin, rect.xMax, deck.xMin, deck.xMax))
            { side = EdgeSide.South; return true; }
            if (Geo.Same(rect.yMin, deck.yMax) && RangesOverlap(rect.xMin, rect.xMax, deck.xMin, deck.xMax))
            { side = EdgeSide.North; return true; }
            side = default;
            return false;
        }

        private static bool RectInsideArea(Rect rect, WorldArea a) =>
            rect.xMin >= a.XMin - Geo.Epsilon && rect.xMax <= a.XMax + Geo.Epsilon &&
            rect.yMin >= a.ZMin - Geo.Epsilon && rect.yMax <= a.ZMax + Geo.Epsilon;

        /// <summary>True if the two rects share a full run along exactly one edge — the adjacency
        /// <see cref="WorldMapLoader"/> needs to orient a ramp onto its deck. Mirrors
        /// <see cref="MapGeometry.Doorway"/>'s own "same coordinate, overlapping span" test.</summary>
        private static bool TouchesEdge(Rect a, Rect b)
        {
            bool northSouth = (Geo.Same(a.yMax, b.yMin) || Geo.Same(a.yMin, b.yMax)) &&
                               RangesOverlap(a.xMin, a.xMax, b.xMin, b.xMax);
            bool eastWest = (Geo.Same(a.xMax, b.xMin) || Geo.Same(a.xMin, b.xMax)) &&
                             RangesOverlap(a.yMin, a.yMax, b.yMin, b.yMax);
            return northSouth || eastWest;
        }

        private static bool RangesOverlap(float minA, float maxA, float minB, float maxB) =>
            minA < maxB - Geo.Epsilon && maxA > minB + Geo.Epsilon;

        /// <summary>Every boss an area carries (MV-561, <see cref="WorldArea.Bosses"/>) must sit clear of
        /// its own area's walls, and two bosses in the same area must sit clear of each other — same
        /// reasoning as <see cref="WorldSheds"/>, one area over.
        ///
        /// Only applies once an area actually carries MORE THAN ONE boss. A legacy single-boss area
        /// "behaves exactly as it does today" (AC3) — world1's compost clearing predates this rule and
        /// was never authored against it, so gating on count is what keeps it valid rather than
        /// retroactively breaking already-shipped content.</summary>
        private static void WorldBosses(WorldConfig cfg, List<string> violations)
        {
            foreach (WorldArea a in cfg.areas)
            {
                WorldBoss[] bosses = a.Bosses();
                if (bosses.Length <= 1) continue;

                foreach (WorldBoss b in bosses)
                {
                    if (b.x - a.XMin < MinBossWallMargin || a.XMax - b.x < MinBossWallMargin ||
                        b.z - a.ZMin < MinBossWallMargin || a.ZMax - b.z < MinBossWallMargin)
                    {
                        violations.Add($"a boss in area '{a.id}' at ({b.x:0.#}, {b.z:0.#}) is within " +
                                 $"{MinBossWallMargin} m of its area's walls");
                    }
                }

                for (int i = 0; i < bosses.Length; i++)
                for (int j = i + 1; j < bosses.Length; j++)
                {
                    float dist = Vector2.Distance(new Vector2(bosses[i].x, bosses[i].z), new Vector2(bosses[j].x, bosses[j].z));
                    if (dist < MinBossSeparation)
                    {
                        violations.Add($"area '{a.id}' has two bosses {dist:0.#} m apart — under the " +
                                 $"{MinBossSeparation} m minimum boss separation");
                    }
                }
            }
        }

        /// <summary>An authored <see cref="WorldBoss.kind"/> (MV-1145) must name a real row of
        /// <see cref="BossKinds"/> — a typo here must fail the load, not silently fall back to Big
        /// Bermuda the way an unrecognised <see cref="EntityKind"/> string elsewhere in this engine is
        /// allowed to. Unauthored (empty) is fine: <see cref="BossKinds.Resolve"/> has its own fallback
        /// for that.</summary>
        private static void WorldBossKinds(WorldConfig cfg, List<string> violations)
        {
            foreach (WorldArea a in cfg.areas)
            {
                WorldBoss[] bosses = a.Bosses();
                for (int i = 0; i < bosses.Length; i++)
                {
                    WorldBoss b = bosses[i];
                    if (string.IsNullOrEmpty(b.kind)) continue;
                    if (BossKinds.TryGet(b.kind, out _)) continue;

                    string bossId = a.BossId(b, i, bosses.Length);
                    string known = string.Join(", ", BossKinds.KnownKinds);
                    violations.Add($"area '{a.id}': boss '{bossId}' authors unknown kind '{b.kind}' — " +
                             $"known kinds: {known}");
                }
            }
        }

        /// <summary>Every authored garrison entry (MV-559, <see cref="WorldArea.garrison"/>) must sit
        /// inside its own area, clear of cover and clear of every shed — the same "nowhere for a robot
        /// to spawn on top of something" guarantee <see cref="WorldSheds"/> gives a shed's own
        /// neighbours, extended to a designer's own placed robots — and an area must not author more of
        /// a kind than its solved composition actually has, or a garrison slot would have nothing to
        /// draw from.</summary>
        private static void WorldGarrison(WorldConfig cfg, List<string> violations)
        {
            // MV-1347: compare against the composition AFTER the cumulative Rusher cap (what the
            // director really queues), not the raw solve — the uncapped check hid a trim that dropped
            // every newer authored kind. Areas are walked in index order so the running total matches.
            int rushersUsed = 0;
            foreach (WorldArea a in cfg.areas.OrderBy(x => x.index))
            {
                DifficultyEngine.Composition rawSolved = cfg.SolveComposition(a.index);
                bool authoredExclusive = a.composition != null && a.composition.IsAuthoredExclusive;
                DifficultyEngine.Composition solved = authoredExclusive ? rawSolved : RusherCap.Apply(rawSolved, rushersUsed);
                rushersUsed += solved.Rusher;

                WorldGarrisonEntry[] garrison = a.garrison;
                if (garrison == null || garrison.Length == 0) continue;

                var countByKind = new Dictionary<EnemyKind, int>();

                foreach (WorldGarrisonEntry entry in garrison)
                {
                    if (entry == null) { violations.Add($"area '{a.id}' has a null garrison entry"); continue; }

                    var point = new Vector2(entry.x, entry.z);

                    if (!a.Footprint.Contains(point))
                    {
                        violations.Add($"area '{a.id}': garrison entry ({entry.x:0.#}, {entry.z:0.#}) is outside the area");
                        continue;
                    }

                    if (!EnemyKindNames.TryParse(entry.kind, out EnemyKind kind))
                    {
                        violations.Add($"area '{a.id}': garrison entry has an unrecognised kind '{entry.kind}'");
                        continue;
                    }

                    float requiredGap = MinGarrisonCoverGap(kind);

                    // MV-927: a level-1 entry stands on a deck, not the floor — its own resolved
                    // elevation (same lookup a seeded robot's spawn Y uses) is the height to clear
                    // cover from, not 0. A deck-standing robot cannot physically overlap a cover box
                    // that tops out below the deck surface, so XZ-only distance can't tell "same
                    // footprint, different height" from "actually touching"; skip the clearance check
                    // per-cover once the cover's own top height is below the entry's resolved elevation.
                    float entryElevation = entry.level > 0 ? Garrison.ResolveLevelHeight(a, cfg, point) : 0f;

                    foreach (WorldCover c in a.cover)
                    {
                        if (c == null) continue;
                        if (entryElevation > 0f && c.height < entryElevation) continue;

                        ArenaCover body = new MapEntity
                        {
                            x = c.x, z = c.z, width = c.width, height = c.height, depth = c.depth, shape = c.shape,
                        }.ToCover();

                        float gap = body.DistanceTo(point);
                        if (gap < requiredGap - 1e-3f)
                        {
                            violations.Add($"area '{a.id}': garrison entry ({entry.x:0.#}, {entry.z:0.#}) is {gap:0.#} m " +
                                     $"from cover '{c.id}' — a {kind} needs {requiredGap:0.#} m clearance");
                        }
                    }

                    foreach (WorldShed s in a.Sheds())
                    {
                        float toShed = Vector2.Distance(point, new Vector2(s.x, s.z));
                        if (toShed < SpawnRadius + SpawnClearance)
                        {
                            violations.Add($"area '{a.id}': garrison entry ({entry.x:0.#}, {entry.z:0.#}) is within " +
                                     $"{SpawnRadius + SpawnClearance:0.#} m of a shed");
                        }
                    }

                    countByKind[kind] = countByKind.TryGetValue(kind, out int existing) ? existing + 1 : 1;
                }

                foreach (KeyValuePair<EnemyKind, int> kv in countByKind)
                {
                    int authoredCount = CompositionCount(solved, kv.Key);
                    if (kv.Value > authoredCount)
                        violations.Add($"area '{a.id}': garrison authors {kv.Value} {kv.Key}(s) but composition only has {authoredCount}");
                }
            }
        }

        /// <summary>Every garrisoned Grate Lurker (MV-688, AC2; containment rule MV-724) must sit
        /// somewhere on one of its own area's authored <see cref="WorldArea.grates"/> 1x1 tiles — the
        /// grate IS the Lurker's visible body while submerged, so a Lurker authored off one has no body
        /// to stand in for it at all. A grate is authored at its integer corner, but a robot standing on
        /// that tile actually occupies the whole 1x1 square, so anywhere within it (inclusive of the
        /// edges) counts, not just the corner itself. Names the area and the entry's index in the
        /// failure reason, per the ticket's own AC2 wording.</summary>
        private static void WorldLurkerGrates(WorldConfig cfg, List<string> violations)
        {
            foreach (WorldArea a in cfg.areas)
            {
                WorldGarrisonEntry[] garrison = a.garrison;
                if (garrison == null || garrison.Length == 0) continue;

                for (int i = 0; i < garrison.Length; i++)
                {
                    WorldGarrisonEntry entry = garrison[i];
                    if (entry == null) continue;
                    if (!EnemyKindNames.TryParse(entry.kind, out EnemyKind kind) || kind != EnemyKind.Lurker) continue;

                    bool onGrate = false;
                    foreach (WorldGrate grate in a.grates ?? Array.Empty<WorldGrate>())
                    {
                        if (grate == null) continue;
                        bool inX = entry.x >= grate.x - Geo.Epsilon && entry.x <= grate.x + 1f + Geo.Epsilon;
                        bool inZ = entry.z >= grate.z - Geo.Epsilon && entry.z <= grate.z + 1f + Geo.Epsilon;
                        if (inX && inZ) { onGrate = true; break; }
                    }

                    if (!onGrate)
                    {
                        violations.Add($"area '{a.id}': garrison entry {i} is a lurker at ({entry.x:0.#}, {entry.z:0.#}) " +
                                 "but no grate sits there — a Lurker must be authored exactly on a grate");
                    }
                }
            }
        }

        private static int CompositionCount(DifficultyEngine.Composition c, EnemyKind kind) => kind switch
        {
            EnemyKind.Rusher => c.Rusher,
            EnemyKind.Bruiser => c.Bruiser,
            EnemyKind.Heavy => c.Heavy,
            EnemyKind.Brute => c.Brute,
            EnemyKind.Gunner => c.Gunner,
            EnemyKind.Launcher => c.Launcher,
            EnemyKind.Blinker => c.Blinker,
            EnemyKind.Bolter => c.Bolter,
            EnemyKind.Lurker => c.Lurker,
            EnemyKind.Turret => c.Turret,
            EnemyKind.Sludger => c.Sludger,
            EnemyKind.Charger => c.Charger,
            EnemyKind.Dreadnought => c.Dreadnought,
            EnemyKind.Skitter => c.Skitter,
            EnemyKind.Breaker => c.Breaker,
            EnemyKind.Tractor => c.Tractor,
            EnemyKind.Welder => c.Welder,
            EnemyKind.Projector => c.Projector,
            EnemyKind.Jammer => c.Jammer,
            EnemyKind.Orbital => c.Orbital,
            EnemyKind.ArcStriker => c.ArcStriker,
            _ => 0,
        };

        private static void WorldAreas(WorldConfig cfg, List<string> violations)
        {
            if (cfg.areas == null || cfg.areas.Length == 0)
            {
                violations.Add("the world config has no areas");
                return; // nothing further to sweep without areas
            }

            var seen = new HashSet<string>();
            foreach (WorldArea a in cfg.areas)
            {
                if (a == null) { violations.Add("an area is null"); continue; }

                if (string.IsNullOrWhiteSpace(a.id))
                { violations.Add("an area has no id — gates refer to areas by id"); continue; }

                if (!seen.Add(a.id))
                    violations.Add($"two areas share the id '{a.id}'");

                if (a.origin == null)
                { violations.Add($"area '{a.id}' has no origin"); continue; }

                if (a.size == null || a.size.w <= 0f || a.size.d <= 0f)
                { violations.Add($"area '{a.id}' has no area ({a.size?.w ?? 0f}×{a.size?.d ?? 0f})"); continue; }

                // MV-828: WorldRunner stamps every Replicator's AreaIndex from its own area's
                // area.index (the same number zones/robots key off) — an area authoring a replicator
                // outside 1..areaCount would resolve to a Replicator no robot could ever match.
                if (a.replicators != null && a.replicators.Length > 0)
                {
                    int areaCount = cfg.dials?.areaCount ?? 0;
                    if (a.index < 1 || a.index > areaCount)
                    {
                        violations.Add($"area '{a.id}' authors a replicator but its index {a.index} is not a " +
                                 $"combat area (1..{areaCount})");
                    }
                }
            }

            // MV-697: an overlays area must name a real target, and if it authors its own origin/size
            // they must agree with the target's — WorldMapLoader.TryLoad copies the target's onto it
            // right after validation passes, so a silent mismatch here would otherwise just vanish
            // instead of being caught.
            foreach (WorldArea a in cfg.areas)
            {
                if (a == null || string.IsNullOrEmpty(a.overlays)) continue;

                WorldArea target = cfg.Area(a.overlays);
                if (target == null)
                { violations.Add($"area '{a.id}' overlays unknown area '{a.overlays}'"); continue; }

                if (!Geo.Same(a.XMin, target.XMin) || !Geo.Same(a.XMax, target.XMax) ||
                    !Geo.Same(a.ZMin, target.ZMin) || !Geo.Same(a.ZMax, target.ZMax))
                {
                    violations.Add($"area '{a.id}' overlays '{target.id}' but its origin/size disagree");
                }
            }

            for (int i = 0; i < cfg.areas.Length; i++)
            for (int j = i + 1; j < cfg.areas.Length; j++)
            {
                if (cfg.areas[i] == null || cfg.areas[j] == null) continue;

                // MV-697: an overlay area shares its target's exact footprint on purpose — the same
                // gantry-over-a-floor-room revisit AreasOverlap otherwise exists to refuse.
                if (IsOverlayPair(cfg.areas[i], cfg.areas[j])) continue;

                if (AreasOverlap(cfg.areas[i], cfg.areas[j]))
                    violations.Add($"area '{cfg.areas[i].id}' overlaps area '{cfg.areas[j].id}'");
            }

            int entryCount = 0;
            foreach (WorldArea a in cfg.areas) if (a != null && a.IsEntryRole) entryCount++;
            if (entryCount != 1)
            {
                violations.Add($"the world config has {entryCount} entry areas — it needs exactly one " +
                         "('An entry stub precedes Area 1', spec §7)");
            }
        }

        /// <summary>True only for a genuine overlap — areas that merely touch along a shared wall
        /// (the normal case for two gated neighbours) are not overlapping.</summary>
        private static bool AreasOverlap(WorldArea a, WorldArea b) =>
            a.XMin < b.XMax - Geo.Epsilon && a.XMax > b.XMin + Geo.Epsilon &&
            a.ZMin < b.ZMax - Geo.Epsilon && a.ZMax > b.ZMin + Geo.Epsilon;

        /// <summary>True if either area overlays the other (MV-697) — a deliberate, same-footprint pair
        /// (a floor room and the gantry deck revisiting it), not the two-rooms-claiming-the-same-ground
        /// mistake <see cref="AreasOverlap"/> exists to catch.</summary>
        private static bool IsOverlayPair(WorldArea a, WorldArea b) =>
            (a.overlays != null && a.overlays == b.id) || (b.overlays != null && b.overlays == a.id);

        /// <summary>Every shed an area carries (MV-475, <see cref="WorldArea.Sheds"/>) must sit clear of
        /// its own area's walls, and two sheds in the same area must sit clear of each other — the same
        /// "nowhere for a robot to spawn on top of something" guarantee the ordinary Cover rules give a
        /// single shed, extended to a shed's own neighbours now that there can be more than one.
        ///
        /// Only applies once an area actually carries MORE THAN ONE shed. A legacy single-shed area
        /// "behaves exactly as it does today" (AC2) — several shipped areas (e.g. world1's a11, 4.8-5.4 m
        /// from its walls) predate this rule and were never authored against it, so gating on count is
        /// what keeps them valid rather than retroactively breaking already-shipped content.</summary>
        private static void WorldSheds(WorldConfig cfg, List<string> violations)
        {
            foreach (WorldArea a in cfg.areas)
            {
                WorldShed[] sheds = a.Sheds();
                if (sheds.Length <= 1) continue;

                foreach (WorldShed s in sheds)
                {
                    if (s.x - a.XMin < MinShedWallMargin || a.XMax - s.x < MinShedWallMargin ||
                        s.z - a.ZMin < MinShedWallMargin || a.ZMax - s.z < MinShedWallMargin)
                    {
                        violations.Add($"a shed in area '{a.id}' at ({s.x:0.#}, {s.z:0.#}) is within " +
                                 $"{MinShedWallMargin} m of its area's walls");
                    }
                }

                for (int i = 0; i < sheds.Length; i++)
                for (int j = i + 1; j < sheds.Length; j++)
                {
                    float dist = Vector2.Distance(new Vector2(sheds[i].x, sheds[i].z), new Vector2(sheds[j].x, sheds[j].z));
                    if (dist < MinShedSeparation)
                    {
                        violations.Add($"area '{a.id}' has two sheds {dist:0.#} m apart — under the " +
                                 $"{MinShedSeparation} m minimum shed separation");
                    }
                }
            }
        }

        private static void WorldGates(WorldConfig cfg, List<string> violations)
        {
            var seenIds = new HashSet<string>();
            foreach (WorldGate g in cfg.gates)
            {
                if (g == null) { violations.Add("a gate is null"); continue; }

                if (string.IsNullOrWhiteSpace(g.id))
                { violations.Add("a gate has no id"); continue; }

                if (!seenIds.Add(g.id))
                    violations.Add($"two gates share the id '{g.id}'");

                if (!ResolveEndpoint(cfg, g.from, out WorldArea fromArea, out Wall fromWall, out string fromReason))
                { violations.Add(fromReason); continue; }
                if (!ResolveEndpoint(cfg, g.to, out WorldArea toArea, out Wall toWall, out string toReason))
                { violations.Add(toReason); continue; }

                if (!ValidateOpensWith(cfg, "gate", g.id, g.opensWith, out string opensReason))
                    violations.Add(opensReason);

                if (toWall != WallEnums.Opposite(fromWall))
                {
                    violations.Add($"gate '{g.id}' joins '{fromArea.id}'s {fromWall} wall to '{toArea.id}'s {toWall} wall — " +
                             $"they must be opposite walls ({fromWall}↔{WallEnums.Opposite(fromWall)})");
                    continue;
                }

                if (!Geo.Same(fromArea.WallCoord(fromWall), toArea.WallCoord(toWall)))
                {
                    violations.Add($"gate '{g.id}': '{fromArea.id}'s {fromWall} wall and '{toArea.id}'s {toWall} wall " +
                             "do not sit on the same line — move one area so the walls coincide");
                    continue;
                }

                if (g.width < MinDoorway)
                    violations.Add($"gate '{g.id}' is {g.width} m wide — under {MinDoorway} m Max and a swarm cannot both fit through");

                Span fromSpan = fromArea.WallSpan(fromWall);
                Span toSpan = toArea.WallSpan(toWall);
                var overlap = new Span(Mathf.Max(fromSpan.Min, toSpan.Min), Mathf.Min(fromSpan.Max, toSpan.Max));

                if (overlap.IsEmpty)
                {
                    violations.Add($"gate '{g.id}': '{fromArea.id}' and '{toArea.id}' walls do not overlap at all — " +
                             "the opening has nowhere to sit");
                    continue;
                }

                if (overlap.Length < g.width - Geo.Epsilon)
                {
                    violations.Add($"gate '{g.id}' is {g.width} m wide but its two walls only share {overlap.Length:0.#} m " +
                             "— the opening does not fit");
                    continue;
                }

                float posFrom = fromSpan.Min + Mathf.Clamp01(g.from.pos) * fromSpan.Length;
                float posTo = toSpan.Min + Mathf.Clamp01(g.to.pos) * toSpan.Length;
                float along = (posFrom + posTo) * 0.5f;
                float half = g.width * 0.5f;

                if (along - half < overlap.Min - Geo.Epsilon || along + half > overlap.Max + Geo.Epsilon)
                {
                    violations.Add($"gate '{g.id}' at {along:0.#} spills past the shared wall [{overlap.Min:0.#}, {overlap.Max:0.#}] " +
                             $"— move its pos closer to the middle or narrow it below {overlap.Length:0.#} m");
                }
            }
        }

        /// <summary>Validates an authored <c>opensWith</c> string against the <see cref="GateCondition"/>
        /// grammar (MV-703), naming <paramref name="entityId"/> (prefixed with <paramref name="entityKind"/>
        /// — <c>"gate"</c> or <c>"hatch"</c>) in any failure reason. For a
        /// <c>replicators-destroyed:&lt;list&gt;</c> form, also checks every named area exists and
        /// actually authors at least one replicator — an empty list is fine
        /// (see <see cref="FactoryCensus.ReplicatorsDestroyedInAreas"/>'s own "nothing to wait on" rule),
        /// a typo'd or replicator-free area is not, since that can only be a content bug.</summary>
        private static bool ValidateOpensWith(WorldConfig cfg, string entityKind, string entityId, string opensWith, out string reason)
        {
            if (!GateCondition.TryParse(opensWith, out GateCondition condition, out string parseReason))
            {
                reason = $"{entityKind} '{entityId}': {parseReason}";
                return false;
            }

            if (condition.Kind == GateConditionKind.ReplicatorsDestroyed && !condition.ReplicatorsAll)
            {
                foreach (string areaId in condition.ReplicatorAreaIds)
                {
                    WorldArea area = cfg.Area(areaId);
                    if (area == null)
                    {
                        reason = $"{entityKind} '{entityId}' opens on replicators-destroyed:{areaId}, but area '{areaId}' does not exist";
                        return false;
                    }

                    if (area.replicators == null || area.replicators.Length == 0)
                    {
                        reason = $"{entityKind} '{entityId}' opens on replicators-destroyed:{areaId}, but area '{areaId}' authors no replicator";
                        return false;
                    }
                }
            }

            // MV-829: an area-entered:<id> hatch condition must name a real area, the same "typo'd
            // area is a content bug, not a runtime maybe" guard the replicators-destroyed list gets
            // above.
            if (condition.Kind == GateConditionKind.AreaEntered && cfg.Area(condition.AreaEnteredId) == null)
            {
                reason = $"{entityKind} '{entityId}' opens on area-entered:{condition.AreaEnteredId}, " +
                         $"but area '{condition.AreaEnteredId}' does not exist";
                return false;
            }

            // MV-833: "never" is a hatch-only condition — a wall gate authored "never" could never be
            // walked through at all, which is always a content bug (a level's own critical path running
            // through a door that can never open), whereas a hatch is a REVISIT-only shortcut back into
            // an already-cleared floor, where "never" is exactly the intended, permanent lock.
            if (condition.Kind == GateConditionKind.Never && entityKind != "hatch")
            {
                reason = $"{entityKind} '{entityId}' opens on 'never', which only a hatch may do";
                return false;
            }

            reason = null;
            return true;
        }

        private static bool ResolveEndpoint(WorldConfig cfg, WorldGateEndpoint ep, out WorldArea area, out Wall wall, out string reason)
        {
            area = null; wall = default;

            if (ep == null) { reason = "a gate endpoint is missing"; return false; }

            area = cfg.Area(ep.area);
            if (area == null)
            { reason = $"a gate references area '{ep.area}', which does not exist"; return false; }

            if (!WallEnums.TryParse(ep.wall, out wall))
            { reason = $"gate endpoint on '{ep.area}' has an unknown wall '{ep.wall}' — expected N, E, S or W"; return false; }

            if (ep.pos < 0f || ep.pos > 1f)
            { reason = $"gate endpoint on '{ep.area}' has pos {ep.pos} — must be between 0 and 1"; return false; }

            reason = null;
            return true;
        }

        /// <summary>Every area reachable from the entry stub via the gate graph (spec rule (b)) —
        /// unlike <see cref="Reachable"/> above, which only checks the boss, this checks ALL of them,
        /// because a free-2D layout can strand a side area a straight corridor never could.</summary>
        private static void WorldReachability(WorldConfig cfg, List<string> violations)
        {
            WorldArea entry = FindEntry(cfg);
            if (entry == null) return; // WorldAreas already reports the missing/duplicate entry stub

            var reached = new HashSet<string> { entry.id };
            var queue = new Queue<string>();
            queue.Enqueue(entry.id);

            while (queue.Count > 0)
            {
                string here = queue.Dequeue();
                foreach (WorldGate g in cfg.gates)
                {
                    if (g?.from == null || g.to == null) continue;

                    string next = g.from.area == here ? g.to.area
                                : g.to.area == here ? g.from.area
                                : null;

                    if (next != null && reached.Add(next)) queue.Enqueue(next);
                }
            }

            foreach (WorldArea a in cfg.areas)
            {
                if (a != null && !reached.Contains(a.id))
                    violations.Add($"area '{a.id}' is not reachable from the entry stub '{entry.id}' — no chain of gates reaches it");
            }
        }

        /// <summary>MV-1680: a pylon-fed device (shed, replicator, cradle, boss) dies only when its pylons
        /// do, so every pylon must be reachable WITHOUT that device (or one that depends on it) dying
        /// first. Fixed-point walk from the entry: D = devices whose pylons are all reachable (a device with
        /// no pylons joins D once its own area is reached); gates/hatches open on start/primary/sluice, on a
        /// condition already satisfied by D, or on area-entered:X once X is reached; never never opens.
        /// Any device with pylons left outside D is a violation, as is a <c>feeds</c> naming no device.</summary>
        /// <summary>MV-1684: every pylon that feeds a device meets <see cref="PylonPlacementRules"/> (shipped configs only: <see cref="WorldConfig.pylonRules"/>).</summary>
        private static void WorldPylonPlacement(WorldConfig cfg, List<string> violations)
        {
            if (!cfg.pylonRules) return;
            PylonPlacementRules.Context ctx = PylonPlacementRules.Begin(cfg);
            foreach (WorldArea a in cfg.areas)
            {
                if (a?.pylons == null) continue;
                foreach (WorldPylon p in a.pylons)
                {
                    if (p == null) continue;
                    foreach (string reason in ctx.Check(a, p))
                        violations.Add($"world {cfg.world} area {a.id} pylon {p.id} feeds {p.feeds}: {reason}");
                }
            }
            WorldPylonDriftSpans(cfg, ctx, violations);
        }

        /// <summary>MV-1685: every <c>after</c> names a pylon in this world, and no chain loops.</summary>
        private static void WorldPylonChains(WorldConfig cfg, List<string> violations)
        {
            var after = new Dictionary<string, string>();
            foreach (WorldArea a in cfg.areas)
                if (a?.pylons != null)
                    foreach (WorldPylon p in a.pylons)
                        if (p != null && !string.IsNullOrEmpty(p.id)) after[p.id] = p.after ?? "";
            foreach (var kv in after)
            {
                if (string.IsNullOrEmpty(kv.Value)) continue;
                if (!after.ContainsKey(kv.Value))
                {
                    violations.Add($"world {cfg.world}: pylon {kv.Key} is chained after '{kv.Value}', which names no pylon in this world");
                    continue;
                }
                string cur = kv.Value;
                for (int hops = 0; hops <= after.Count; hops++)
                {
                    if (cur == kv.Key) { violations.Add($"world {cfg.world}: pylon {kv.Key} is in a chain cycle"); break; }
                    if (!after.TryGetValue(cur, out string next) || string.IsNullOrEmpty(next)) break;
                    cur = next;
                }
            }
        }

        /// <summary>MV-1685: both ends of a drifting Reef pylon's span meet the placement rules.</summary>
        private static void WorldPylonDriftSpans(WorldConfig cfg, PylonPlacementRules.Context ctx, List<string> violations)
        {
            if (!(cfg.dials != null && cfg.dials.pylonDriftSpeed > 0f)) return;
            foreach (WorldArea a in cfg.areas)
            {
                if (a?.pylons == null) continue;
                foreach (WorldPylon p in a.pylons)
                {
                    if (p == null || !PylonDrift.TryLane(a, p.x, p.z, out bool alongX, out float lo, out float hi, out _)) continue;
                    float ox = p.x, oz = p.z;
                    try
                    {
                        foreach (float end in new[] { lo, hi })
                        {
                            if (alongX) p.x = end; else p.z = end;
                            foreach (string reason in ctx.Check(a, p))
                                violations.Add($"world {cfg.world} area {a.id} pylon {p.id} drift end ({p.x:0.##}, {p.z:0.##}): {reason}");
                        }
                    }
                    finally { p.x = ox; p.z = oz; }
                }
            }
        }

        /// <summary>MV-1686: World 1 pacing gates (all off when the dials are 0).</summary>
        private static void WorldPacing(WorldConfig cfg, List<string> violations)
        {
            WorldDials d = cfg.dials;
            if (d == null || cfg.areas == null) return;
            foreach (WorldArea a in cfg.areas)
            {
                if (a == null) continue;
                int n = WorldPacingRules.AreaNumber(a.id);
                if (d.mobileShedsFromArea > 0 && !WorldPacingRules.ShedMayBeMobile(d, n))
                    foreach (WorldShed s in a.Sheds())
                        if (s.mobile)
                            violations.Add($"world {cfg.world} area {a.id}: shed {s.id} is mobile, but sheds before area {d.mobileShedsFromArea} must be static");
                string[] want = WorldPacingRules.PylonGunsFor(d, n);
                if (want == null || a.pylons == null) continue;
                foreach (WorldPylon p in a.pylons)
                {
                    if (p == null) continue;
                    string[] have = p.guns ?? Array.Empty<string>();
                    if (!have.SequenceEqual(want))
                        violations.Add($"world {cfg.world} area {a.id}: pylon {p.id} guns expected [{string.Join(",", want)}], found [{string.Join(",", have)}]");
                }
            }
            if (d.pylonsPerShed <= 0) return;
            foreach (WorldArea a in cfg.areas)
            {
                if (a == null) continue;
                WorldShed[] sheds = a.Sheds();
                for (int i = 0; i < sheds.Length; i++)
                {
                    string deviceId = a.ShedId(i, sheds.Length);
                    int found = 0;
                    foreach (WorldArea pa in cfg.areas)
                        if (pa?.pylons != null)
                            foreach (WorldPylon p in pa.pylons)
                            {
                                if (p == null || p.feeds != deviceId) continue;
                                found++;
                                // MV-1684's own-area-else-adjacent fallback (Lee, 27 Dec) is the only way a pylon stands elsewhere
                                if (pa.id != a.id && Math.Abs(WorldPacingRules.AreaNumber(pa.id) - WorldPacingRules.AreaNumber(a.id)) != 1)
                                    violations.Add($"world {cfg.world}: pylon {p.id} feeds shed {deviceId} (area {a.id}) but stands in non-adjacent area {pa.id}");
                            }
                    if (found != d.pylonsPerShed)
                        violations.Add($"world {cfg.world} area {a.id}: shed {deviceId} is fed by {found} pylon(s), expected exactly {d.pylonsPerShed}");
                }
            }
        }

        /// <summary>MV-1682: a pylon carries at most 3 guns, each spiker / laser / missile.</summary>
        private static void WorldPylonGuns(WorldConfig cfg, List<string> violations)
        {
            if (cfg?.areas == null) return;
            foreach (WorldArea a in cfg.areas)
            {
                if (a?.pylons == null) continue;
                foreach (WorldPylon p in a.pylons)
                {
                    if (p?.guns == null) continue;
                    if (p.guns.Length > 3)
                        violations.Add($"world {cfg.world} area {a.id}: pylon {p.id} lists {p.guns.Length} guns; at most 3 (slots A, B, C)");
                    var kindsSeen = new HashSet<ShedFittingKind>();
                    foreach (string g in p.guns)
                    {
                        ShedFittingKind k = ShedFittingKindEnums.Parse(g);
                        if (k == ShedFittingKind.None)
                            violations.Add($"world {cfg.world} area {a.id}: pylon {p.id} has unrecognised gun '{g}' (spiker, laser or missile)");
                        else if (!kindsSeen.Add(k))
                            violations.Add($"world {cfg.world} area {a.id}: pylon {p.id} lists gun '{g}' twice; the prefab has one mount per kind (MV-1687)");
                    }
                }
            }
        }

        /// <summary>MV-1684: the MV-1680 reachability walk on its own, for the Editor-only PylonPlacer (empty = every pylon reachable).</summary>
        public static List<string> PylonReachabilityViolations(WorldConfig cfg)
        {
            var v = new List<string>();
            WorldPylonReachability(cfg, v);
            return v;
        }

        private static void WorldPylonReachability(WorldConfig cfg, List<string> violations)
        {
            // device id -> (area id, area index, kind)
            var devices = new Dictionary<string, (string area, string kind)>();
            foreach (WorldArea a in cfg.areas)
            {
                if (a == null) continue;
                WorldShed[] sheds = a.Sheds();
                for (int i = 0; i < sheds.Length; i++) devices[a.ShedId(i, sheds.Length)] = (a.id, "shed");
                if (a.replicators != null) foreach (WorldReplicator r in a.replicators) if (r != null && r.id != null) devices[r.id] = (a.id, "replicator");
                if (a.cradles != null) foreach (WorldCradle c in a.cradles) if (c != null && c.id != null) devices[c.id] = (a.id, "cradle");
                WorldBoss[] bosses = a.Bosses();
                for (int i = 0; bosses != null && i < bosses.Length; i++) { string bid = a.BossId(bosses[i], i, bosses.Length); if (bosses[i] != null && !string.IsNullOrEmpty(bid)) devices[bid] = (a.id, "boss"); }
            }

            var pylonsByDevice = new Dictionary<string, List<(WorldPylon p, WorldArea area)>>();
            var pylonById = new Dictionary<string, (WorldPylon p, WorldArea area)>();
            foreach (WorldArea a in cfg.areas)
                if (a?.pylons != null)
                    foreach (WorldPylon p in a.pylons)
                        if (p != null && !string.IsNullOrEmpty(p.id)) pylonById[p.id] = (p, a);
            foreach (WorldArea a in cfg.areas)
            {
                if (a?.pylons == null) continue;
                foreach (WorldPylon p in a.pylons)
                {
                    if (p == null) continue;
                    if (string.IsNullOrEmpty(p.feeds)) continue; // feeds nothing: no device to deadlock
                    if (!devices.ContainsKey(p.feeds))
                    {
                        violations.Add($"world {cfg.world} area {a.id}: pylon {p.id} feeds '{p.feeds}', which names no device or boss in this world");
                        continue;
                    }
                    if (!pylonsByDevice.TryGetValue(p.feeds, out var list)) pylonsByDevice[p.feeds] = list = new List<(WorldPylon, WorldArea)>();
                    list.Add((p, a));
                }
            }
            if (pylonsByDevice.Count == 0) return;

            WorldArea entry = FindEntry(cfg);
            if (entry == null) return;

            var destroyable = new HashSet<string>();
            HashSet<string> reached;
            // Why each pylon was blocked, from the last pass: pylon id -> description.
            var blockedBy = new Dictionary<string, string>();

            while (true)
            {
                blockedBy.Clear();
                reached = new HashSet<string> { entry.id };
                bool grew = true;
                while (grew)
                {
                    grew = false;
                    foreach (WorldGate g in cfg.gates)
                    {
                        if (g?.from == null || g.to == null) continue;
                        bool fromIn = reached.Contains(g.from.area), toIn = reached.Contains(g.to.area);
                        if (fromIn == toIn) continue;
                        if (!ConditionPassable(cfg, g.opensWith, g, destroyable, reached, devices)) continue;
                        reached.Add(fromIn ? g.to.area : g.from.area);
                        grew = true;
                    }
                }

                bool changed = false;
                foreach (var kv in devices)
                {
                    if (destroyable.Contains(kv.Key)) continue;
                    bool ok;
                    if (!pylonsByDevice.TryGetValue(kv.Key, out var pylons)) ok = reached.Contains(kv.Value.area);
                    else
                    {
                        ok = true;
                        foreach (var (p, area) in pylons)
                        {
                            string block = PylonBlock(cfg, p, area, destroyable, reached, devices, pylonById, 0);
                            if (block != null) { ok = false; blockedBy[p.id] = block; }
                        }
                    }
                    if (ok) { destroyable.Add(kv.Key); changed = true; }
                }
                if (!changed) break;
            }

            foreach (var kv in pylonsByDevice)
            {
                if (destroyable.Contains(kv.Key)) continue;
                foreach (var (p, area) in kv.Value)
                {
                    if (!blockedBy.TryGetValue(p.id, out string why)) continue;
                    violations.Add($"world {cfg.world} area {devices[kv.Key].area} device {kv.Key}: pylon {p.id} unreachable ({why})");
                }
            }
        }

        /// <summary>null when the pylon can be walked to; otherwise "behind &lt;id&gt; &lt;opensWith&gt;".</summary>
        private static string PylonBlock(WorldConfig cfg, WorldPylon p, WorldArea area, HashSet<string> destroyable,
            HashSet<string> reached, Dictionary<string, (string area, string kind)> devices,
            Dictionary<string, (WorldPylon p, WorldArea area)> pylonById, int depth)
        {
            // MV-1685: a chained pylon is destroyable only once the pylon it waits on is.
            if (!string.IsNullOrEmpty(p.after) && depth < 32 && pylonById.TryGetValue(p.after, out var prev))
            {
                string chained = PylonBlock(cfg, prev.p, prev.area, destroyable, reached, devices, pylonById, depth + 1);
                if (chained != null) return $"chained after {p.after}, which is {chained}";
            }
            if (!reached.Contains(area.id))
            {
                foreach (WorldGate g in cfg.gates)
                {
                    if (g?.from == null || g.to == null) continue;
                    if (g.from.area == area.id || g.to.area == area.id) return $"behind {g.id} {g.opensWith}";
                }
                return $"behind area {area.id}";
            }
            if (area.hatches != null)
            {
                foreach (WorldHatch h in area.hatches)
                {
                    if (h == null) continue;
                    if (Mathf.Abs(p.x - h.x) <= h.w * 0.5f && Mathf.Abs(p.z - h.z) <= h.d * 0.5f &&
                        !ConditionPassable(cfg, h.opensWith, null, destroyable, reached, devices, area))
                        return $"behind {h.id} {h.opensWith}";
                }
            }
            return null;
        }

        private static bool ConditionPassable(WorldConfig cfg, string opensWith, WorldGate gate, HashSet<string> destroyable,
            HashSet<string> reached, Dictionary<string, (string area, string kind)> devices, WorldArea hatchArea = null)
        {
            if (!GateCondition.TryParse(opensWith, out GateCondition c, out _)) return false;
            switch (c.Kind)
            {
                case GateConditionKind.Start:
                case GateConditionKind.Primary:
                case GateConditionKind.Sluice:
                    return true;
                case GateConditionKind.Never:
                    return false;
                case GateConditionKind.AreaEntered:
                    return reached.Contains(c.AreaEnteredId);
                case GateConditionKind.CradlesDestroyed:
                    foreach (var kv in devices) if (kv.Value.kind == "cradle" && !destroyable.Contains(kv.Key)) return false;
                    return true;
                case GateConditionKind.ReplicatorsDestroyed:
                    foreach (var kv in devices)
                    {
                        if (kv.Value.kind != "replicator" || destroyable.Contains(kv.Key)) continue;
                        if (c.ReplicatorsAll) return false;
                        foreach (string a in c.ReplicatorAreaIds) if (a == kv.Value.area) return false;
                    }
                    return true;
                case GateConditionKind.AllShedsDestroyed:
                    foreach (var kv in devices) if (kv.Value.kind == "shed" && !destroyable.Contains(kv.Key)) return false;
                    return true;
                case GateConditionKind.ShedsDestroyedBefore:
                {
                    int idx = hatchArea != null ? hatchArea.index : 0;
                    if (gate != null)
                    {
                        WorldArea fa = cfg.Area(gate.from.area), ta = cfg.Area(gate.to.area);
                        idx = Mathf.Max(fa != null ? fa.index : 0, ta != null ? ta.index : 0);
                    }
                    foreach (var kv in devices)
                    {
                        if (kv.Value.kind != "shed" || destroyable.Contains(kv.Key)) continue;
                        WorldArea sa = cfg.Area(kv.Value.area);
                        if (sa != null && sa.index < idx) return false;
                    }
                    return true;
                }
                default:
                    return false;
            }
        }

        private static WorldArea FindEntry(WorldConfig cfg)
        {
            foreach (WorldArea a in cfg.areas) if (a.IsEntryRole) return a;
            return null;
        }

        // --- MV-1314: destructible-cover eligibility rule. MV-1302 AC1 ("every world has destructible
        // cover in >= 20 areas") found the Mothership's hull/footprint rules left it at 10/30 areas —
        // structural, not a tuning problem. Lee's decision (2026-10-29): raise the footprint cap to
        // 10 m² AND carve small hull-named pieces (<= 6 m²) out of the hull exclusion. MV-1302 itself is
        // still unbuilt (blocked by this ticket) and will mark cover hp>0 against exactly this rule once
        // it lands; this is the one rule both it and this ticket's own test read. ---

        /// <summary>Largest footprint a solid cover piece may have and still be eligible for
        /// destructible marking (MV-1314) — raised from the original 6 m² so a 3x3 m <c>ship_crate</c>
        /// (9 m²) qualifies.</summary>
        public const float DestructibleCoverFootprintCapSqm = 10f;

        /// <summary>A hull-named piece (<see cref="IsHullDressing"/>) at or under this footprint is a
        /// small prop reusing that dressing, not wall-forming structure, and is eligible despite its
        /// name (MV-1314) — the Mothership's own 2.56-4.0 m² <c>ship_bulkhead_stub</c> instances, never
        /// its 30-59 m² wall sections.</summary>
        public const float DestructibleCoverHullCarveOutSqm = 6f;

        /// <summary>Closest a solid cover piece's centre may sit to a resolved gate mouth and still be
        /// eligible for destructible marking (MV-1314, unchanged from MV-1302's original rule) —
        /// breaking it must never open a second doorway next to the real one.</summary>
        public const float DestructibleCoverGateClearance = 2f;

        /// <summary>True for a dressing that forms hull/outline structure ("Mothership bulkheads...
        /// anything forming the area outline") — every world's wall-forming cover dressing carries
        /// "bulkhead" in its name (<c>ship_bulkhead_stub</c>, <c>reef_bulkhead</c>) and nothing else
        /// does, so a substring match is exact today and stays forward-compatible with a future world's
        /// own hull dressing.</summary>
        public static bool IsHullDressing(string dressing) =>
            !string.IsNullOrEmpty(dressing) &&
            dressing.IndexOf("bulkhead", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>True if <paramref name="cover"/> itself clears MV-1314's rule: solid, within the
        /// footprint cap, and either not hull-named or small enough to not be wall-forming. Gate
        /// clearance needs the resolved <see cref="MapData"/> and is checked separately by
        /// <see cref="CountAreasWithEligibleDestructibleCover"/>.</summary>
        public static bool IsEligibleForDestructibleCover(WorldCover cover)
        {
            if (cover == null) return false;
            if (MapEnums.CoverBehaviour(cover.coverKind) != CoverKind.Solid) return false;

            float footprint = cover.width * cover.depth;
            if (footprint > DestructibleCoverFootprintCapSqm) return false;
            if (IsHullDressing(cover.dressing) && footprint > DestructibleCoverHullCarveOutSqm) return false;

            return true;
        }

        /// <summary>How many of <paramref name="cfg"/>'s areas carry at least one cover piece eligible
        /// under MV-1314's rule — the number this ticket's own test asserts against, and what MV-1302
        /// will call to mark cover destructible once it lands. <paramref name="map"/> supplies resolved
        /// gate-mouth positions for the clearance check, same <see cref="WorldMapLoader.TryLoad"/> build
        /// every other caller already holds.</summary>
        public static int CountAreasWithEligibleDestructibleCover(WorldConfig cfg, MapData map)
        {
            if (cfg?.areas == null) return 0;

            var gates = new List<Vector2>();
            if (map?.entities != null)
                foreach (MapEntity e in map.entities)
                    if (e != null && e.Kind == EntityKind.AreaGate) gates.Add(new Vector2(e.x, e.z));

            int count = 0;
            foreach (WorldArea area in cfg.areas)
            {
                if (area?.cover == null) continue;

                foreach (WorldCover cover in area.cover)
                {
                    if (!IsEligibleForDestructibleCover(cover)) continue;

                    var p = new Vector2(cover.x, cover.z);
                    bool nearGate = false;
                    foreach (Vector2 g in gates)
                        if (Vector2.Distance(p, g) < DestructibleCoverGateClearance) { nearGate = true; break; }

                    if (nearGate) continue;

                    count++;
                    break; // one eligible piece is enough to count this area
                }
            }

            return count;
        }
    }
}
