using System;
using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Arena;

namespace MaxWorlds.Enemies
{
    /// <summary>
    /// Origination — garrison seeding (World &amp; Difficulty Framework, Confluence MVW 34439170 §6,
    /// MV-269): each area is seeded with a pre-placed group on first entry, at authored positions,
    /// robots already there rather than popping in. Pure and unit-testable, same idiom as
    /// <see cref="DifficultyEngine"/> — takes a <see cref="WorldConfig"/> explicitly, reads no live
    /// run state, and owns no timing (a caller decides WHEN "first entry" spawns these).
    /// </summary>
    public static class Garrison
    {
        // The area's garrisonDensity dial (spec §7/§8.8) as the SHARE of its solved threat-budget
        // composition that's pre-placed on first entry — the rest streams in later via reinforcements
        // (SupplyLineNetwork) or the area's own spawner. An explicit, tunable interpretation (the spec
        // names the dial but not a formula), the same footing as ThreatValues' own placeholder numbers
        // until a playtest recalibrates it (ticket 4/MV-270).
        public const float NoneShare = 0f;
        public const float LightShare = 0.35f;
        public const float NormalShare = 0.6f;
        public const float HeavyShare = 0.85f;

        public static float DensityShare(string garrisonDensity) => garrisonDensity?.Trim().ToLowerInvariant() switch
        {
            "light" => LightShare,
            "normal" => NormalShare,
            "heavy" => HeavyShare,
            _ => NoneShare,
        };

        /// <summary>How many robots area <paramref name="areaIndex"/> is seeded with on first entry:
        /// its solved composition's total count (<see cref="WorldConfig.SolveComposition"/>) scaled by
        /// its own <c>garrisonDensity</c> share.</summary>
        public static int SeedCount(int areaIndex, WorldConfig cfg)
        {
            WorldArea area = cfg?.AreaByIndex(areaIndex);
            if (area == null) return 0;

            int total = cfg.SolveComposition(areaIndex).TotalCount;
            return Mathf.RoundToInt(total * DensityShare(area.garrisonDensity));
        }

        /// <summary>One garrison seed slot: where to stand, and which kind to stand there —
        /// <see langword="null"/> <see cref="Kind"/> means "any", the ring's original behaviour, where
        /// the caller takes whatever the spawn queue hands back next (MV-559).</summary>
        public readonly struct Seed
        {
            public readonly Vector3 Position;
            public readonly EnemyKind? Kind;

            /// <summary>Elevation tier (MV-697) — an authored entry's own <see cref="WorldGarrisonEntry.level"/>,
            /// or the seeding area's <see cref="WorldArea.level"/> for a ring-filled slot with no
            /// authored entry of its own. 0 (floor) for every world that has never authored a deck.</summary>
            public readonly int Level;

            /// <summary>MV-1321: this slot's own authored <see cref="WorldGarrisonEntry.carriesKey"/> —
            /// always false for a ring-filled slot (there is no authored entry to carry it). See
            /// <see cref="EnemyArchetype.CarriesKey"/>.</summary>
            public readonly bool CarriesKey;

            /// <summary>MV-1427: authored squad id (null/empty = none) and post flag.</summary>
            public readonly string Squad;
            public readonly bool Post;

            /// <summary>MV-1586: authored <see cref="WorldGarrisonEntry.elite"/> - forces the elite roll.</summary>
            public readonly bool ForceElite;

            public Seed(Vector3 position, EnemyKind? kind, int level = 0, bool carriesKey = false,
                        string squad = null, bool post = false, bool forceElite = false)
            {
                Position = position; Kind = kind; Level = level; CarriesKey = carriesKey;
                Squad = squad; Post = post; ForceElite = forceElite;
            }
        }

        /// <summary>Deterministic, authored-not-random placement for garrison slots in
        /// <paramref name="area"/> (MV-559, MV-601): every <see cref="WorldArea.garrison"/> authored
        /// entry is placed, in authored order, each carrying its own authored kind, even past
        /// <paramref name="count"/> — an authored entry is the designer saying "this robot stands
        /// HERE", not subject to the density dial. Any slots beyond the authored ones — all of them,
        /// when nothing is authored — fill from the same evenly-spaced ring <see cref="SeedPositions"/>
        /// always used, each with no kind preference.</summary>
        public static Seed[] SeedSlots(WorldArea area, int count) =>
            SeedSlotsFor(area, area?.garrison, count);

        /// <summary>Same as <see cref="SeedSlots(WorldArea, int)"/>, but only the garrison entries
        /// authored for VISIT <paramref name="visitLevel"/> are placed (MV-711) — see
        /// <see cref="WorldArea.GarrisonForVisit"/>. The World 3 double-pass shape: an area revisited at
        /// a second, different level seeds only that visit's own entries, so the first pass's garrison
        /// never re-seeds alongside the second's.</summary>
        public static Seed[] SeedSlots(WorldArea area, int count, int visitLevel) =>
            SeedSlotsFor(area, area?.GarrisonForVisit(visitLevel), count);

        /// <summary>Deterministic, authored-not-random placement for garrison slots in
        /// <paramref name="area"/> (MV-559, MV-601) from exactly the authored entries in
        /// <paramref name="authoredSource"/>: every one of them is placed, in authored order, each
        /// carrying its own authored kind, even past <paramref name="count"/> — an authored entry is the
        /// designer saying "this robot stands HERE", not subject to the density dial. Any slots beyond
        /// the authored ones — all of them, when nothing is authored — fill from the same evenly-spaced
        /// ring <see cref="RingPositions"/> always used, each with no kind preference.</summary>
        private static Seed[] SeedSlotsFor(WorldArea area, WorldGarrisonEntry[] authoredSource, int count)
        {
            if (area == null) return Array.Empty<Seed>();

            WorldGarrisonEntry[] authored = authoredSource ?? Array.Empty<WorldGarrisonEntry>();
            if (count <= 0 && authored.Length == 0) return Array.Empty<Seed>();

            // Every authored entry is placed, even past SeedCount. An authored garrison is a
            // designer saying "this robot stands HERE"; the density dial decides how many the RING
            // seeds, not how much of the authored design survives. DensityShare tops out at 0.85, so
            // truncating here meant an area could never have all of its authored robots pre-placed -
            // the remainder silently became arrivals at a random cell in the far-side band.
            int authoredUsed = authored.Length;
            int total = Mathf.Max(count, authoredUsed);
            int remaining = total - authoredUsed;

            var slots = new Seed[total];
            for (int i = 0; i < authoredUsed; i++)
            {
                WorldGarrisonEntry entry = authored[i];
                EnemyKind? kind = EnemyKindNames.TryParse(entry.kind, out EnemyKind k) ? k : (EnemyKind?)null;
                slots[i] = new Seed(new Vector3(entry.x, 0f, entry.z), kind, entry.level, entry.carriesKey, entry.squad, entry.post, entry.elite);
            }

            if (remaining > 0)
            {
                Vector3[] ring = RingPositions(area, remaining);
                for (int i = 0; i < remaining; i++)
                    slots[authoredUsed + i] = new Seed(ring[i], null, area.level);
            }

            return slots;
        }

        /// <summary>Same as <see cref="SeedSlots(WorldArea, int)"/>, but a level-1 (MV-697) slot's Y is
        /// resolved to the deck it actually lands on instead of the floor — <paramref name="area"/>'s
        /// own <see cref="WorldArea.decks"/> when it authors them directly, or its overlay target's when
        /// <paramref name="area"/> is itself the deck-side overlay of another area (the common World 2
        /// shape: the floor room authors the deck geometry, the gantry revisit authors the garrison that
        /// stands on it). A slot whose resolved Y misses every deck rect falls back to the world's own
        /// <see cref="WorldDials.deckHeight"/> rather than staying on the floor — a level-1 slot is never
        /// meant to be walkable at y=0.</summary>
        public static Seed[] SeedSlots(WorldArea area, int count, WorldConfig cfg) =>
            ResolveDeckHeights(SeedSlots(area, count), area, cfg);

        /// <summary>Same as <see cref="SeedSlots(WorldArea, int, WorldConfig)"/>, but filtered to one
        /// VISIT (MV-711) exactly as <see cref="SeedSlots(WorldArea, int, int)"/> does.</summary>
        public static Seed[] SeedSlots(WorldArea area, int count, WorldConfig cfg, int visitLevel) =>
            ResolveDeckHeights(SeedSlots(area, count, visitLevel), area, cfg);

        private static Seed[] ResolveDeckHeights(Seed[] slots, WorldArea area, WorldConfig cfg)
        {
            if (cfg == null || slots.Length == 0) return slots;

            List<Rect> deckRects = DeckFootprints(area, cfg, out float defaultDeckHeight, out List<float> deckHeights);

            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i].Level <= 0) continue;

                Vector3 pos = slots[i].Position;
                float y = defaultDeckHeight;
                bool matched = false;
                for (int d = 0; d < deckRects.Count; d++)
                {
                    if (!deckRects[d].Contains(new Vector2(pos.x, pos.z))) continue;
                    y = deckHeights[d];
                    matched = true;
                    break;
                }

                // MV-1098: a level-1 entry that misses every deck rect is a config error (the authored
                // x,z doesn't sit over a deck this area/overlay actually declares) — logged by area and
                // entry so it can be tracked down, never silently dropped to floor height. It still gets
                // the world's own default deck height rather than y=0; a level-1 slot is never meant to
                // be walkable at floor level.
                if (!matched)
                    Debug.LogError($"[Garrison] level-1 entry in area '{area?.id}' at ({pos.x:F1}, {pos.z:F1}) " +
                        $"is not over any deck rect - config error, placing at default deck height {defaultDeckHeight:F1}m.");

                slots[i] = new Seed(new Vector3(pos.x, y, pos.z), slots[i].Kind, slots[i].Level, slots[i].CarriesKey, slots[i].Squad, slots[i].Post, slots[i].ForceElite);
            }

            return slots;
        }

        /// <summary>The deck rects a level-1 robot garrisoned into <paramref name="area"/> may stand on
        /// (MV-697) — <paramref name="area"/>'s own <see cref="WorldArea.decks"/>, or its overlay
        /// target's when <paramref name="area"/> is itself the overlay. Empty for an area with no deck
        /// geometry to leash to at all. Public so <see cref="MaxWorlds.Enemies.RobotEnemy.SetDeckFootprint"/>
        /// can be handed the exact same union <see cref="SeedSlots(WorldArea, int, WorldConfig)"/>
        /// resolved a garrisoned robot's spawn height against.</summary>
        public static List<Rect> DeckFootprints(WorldArea area, WorldConfig cfg) =>
            DeckFootprints(area, cfg, out _, out _);

        /// <summary>The elevation a level-1 (MV-697) garrison entry at <paramref name="worldPoint"/>
        /// actually resolves to — same lookup <see cref="ResolveDeckHeights"/> gives a seeded robot's
        /// spawn Y, exposed here so <see cref="MaxWorlds.Arena.MapValidation"/>'s garrison-vs-cover
        /// clearance rule (MV-927) can tell "this robot stands on a deck above this floor-level cover"
        /// from "these two are actually at the same height", instead of comparing XZ distance alone.</summary>
        public static float ResolveLevelHeight(WorldArea area, WorldConfig cfg, Vector2 worldPoint)
        {
            List<Rect> rects = DeckFootprints(area, cfg, out float defaultDeckHeight, out List<float> heights);
            for (int i = 0; i < rects.Count; i++)
                if (rects[i].Contains(worldPoint)) return heights[i];

            return defaultDeckHeight;
        }

        private static List<Rect> DeckFootprints(WorldArea area, WorldConfig cfg, out float defaultDeckHeight, out List<float> heights)
        {
            var rects = new List<Rect>();
            heights = new List<float>();
            defaultDeckHeight = cfg?.dials?.deckHeight ?? 2.5f;

            // MV-1098: area's own decks win whenever it authors any directly (the a17/a3 shape - the
            // overlay, not the floor it overlays, carries the deck geometry its own garrison stands on).
            // Only fall back to the overlay target's decks when area itself has none to offer, which is
            // what keeps the a13/a15 shape (decks duplicated on both sides) working exactly as before.
            WorldArea deckSource = (area?.decks != null && area.decks.Length > 0) ? area : null;
            if (deckSource == null && area != null && !string.IsNullOrEmpty(area.overlays))
                deckSource = cfg?.Area(area.overlays);
            if (deckSource?.decks == null) return rects;

            foreach (WorldDeck d in deckSource.decks)
            {
                if (d == null) continue;
                rects.Add(deckSource.WorldRectOf(d.x, d.z, d.w, d.d));
                heights.Add(d.height > 0f ? d.height : defaultDeckHeight);
            }

            return rects;
        }

        /// <summary>MV-1658: a garrison robot's wave. <see cref="Fixed"/> robots (Turret/Tractor speed 0, a
        /// Lurker bound to its grate) never move and never join a wave.</summary>
        public enum Tier { Fixed = 0, Fast = 1, Medium = 2, Slow = 3 }

        /// <summary>MV-1658: Rusher (COURIER in the City), Gunner and Bruiser are the fast tier; a kind whose
        /// BASE speed is below <see cref="EnemyArchetype.MediumSpeed"/> (Heavy, Brute, Dreadnought...) is slow;
        /// a kind that cannot move (speed 0) or lives on a grate is fixed; everything else is medium.</summary>
        public static Tier TierOf(EnemyKind kind)
        {
            if (kind == EnemyKind.Rusher || kind == EnemyKind.Gunner || kind == EnemyKind.Bruiser) return Tier.Fast;
            if (kind == EnemyKind.Lurker) return Tier.Fixed;
            float speed = EnemyArchetype.For(kind, null).MoveSpeed;
            if (speed <= 0f) return Tier.Fixed;
            return speed < EnemyArchetype.MediumSpeed * 0.99f ? Tier.Slow : Tier.Medium;
        }

        /// <summary>MV-1658 gate-side placement. Returns, for each robot i (its own kind <paramref name="kinds"/>[i],
        /// its own authored slot i), the index of the slot whose POSITION it stands on. Every authored position and
        /// count is preserved - only which robot stands where changes. Movable robots (non-post, non-Fixed tier) are
        /// dealt the movable positions nearest <paramref name="entry"/> in tier order: fast nearest, slow farthest.
        /// Post and Fixed robots keep their own slot.</summary>
        public static int[] GateSideAssignment(Seed[] slots, EnemyKind[] kinds, int count, Vector3 entry)
        {
            var result = new int[count];
            var levels = new SortedSet<int>();
            for (int i = 0; i < count; i++)
            {
                result[i] = i;
                if (!slots[i].Post && TierOf(kinds[i]) != Tier.Fixed) levels.Add(slots[i].Level);
            }

            // Floor and deck positions are dealt separately: a robot never swaps onto the other combat level.
            foreach (int level in levels)
            {
                var movable = new List<int>(count);
                for (int i = 0; i < count; i++)
                    if (!slots[i].Post && TierOf(kinds[i]) != Tier.Fixed && slots[i].Level == level) movable.Add(i);

                var positionsNearestFirst = new List<int>(movable);
                positionsNearestFirst.Sort((a, b) =>
                {
                    int c = XzSqrDistance(slots[a].Position, entry).CompareTo(XzSqrDistance(slots[b].Position, entry));
                    return c != 0 ? c : a.CompareTo(b);
                });

                var robotsFastestFirst = new List<int>(movable);
                robotsFastestFirst.Sort((a, b) =>
                {
                    int c = ((int)TierOf(kinds[a])).CompareTo((int)TierOf(kinds[b]));
                    return c != 0 ? c : a.CompareTo(b);
                });

                for (int j = 0; j < robotsFastestFirst.Count; j++)
                    result[robotsFastestFirst[j]] = positionsNearestFirst[j];
            }
            return result;
        }

        private static float XzSqrDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return dx * dx + dz * dz;
        }

        /// <summary>Just the positions from <see cref="SeedSlots"/> — every existing caller that only
        /// cares where a garrison stands, not what kind, keeps working unchanged.</summary>
        public static Vector3[] SeedPositions(WorldArea area, int count)
        {
            Seed[] slots = SeedSlots(area, count);
            var positions = new Vector3[slots.Length];
            for (int i = 0; i < slots.Length; i++) positions[i] = slots[i].Position;
            return positions;
        }

        /// <summary>Just the positions from <see cref="SeedSlots(WorldArea, int, WorldConfig)"/> — same
        /// relationship to it as <see cref="SeedPositions(WorldArea, int)"/> has to the 2-arg
        /// <see cref="SeedSlots(WorldArea, int)"/>.</summary>
        public static Vector3[] SeedPositions(WorldArea area, int count, WorldConfig cfg)
        {
            Seed[] slots = SeedSlots(area, count, cfg);
            var positions = new Vector3[slots.Length];
            for (int i = 0; i < slots.Length; i++) positions[i] = slots[i].Position;
            return positions;
        }

        /// <summary>The evenly-spaced ring inset from the walls, so the same area and count always
        /// produce the same positions (robots already there, not popping in at random each run) —
        /// dodged along that same ring, never off it, around any authored cover a slot's own angle
        /// would otherwise land it inside (MV-459), and around EVERY shed in the area's own spawn ring,
        /// not just the first (MV-496, extended to N sheds by MV-541).</summary>
        private static Vector3[] RingPositions(WorldArea area, int count)
        {
            Vector2 center = area.CenterXz;
            float radius = Mathf.Min(area.size.w, area.size.d) * 0.3f;
            WorldShed[] sheds = area.Sheds();

            var positions = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                float angle = ClearOfCover(center, radius, i * (Mathf.PI * 2f / count), area.cover, sheds);
                positions[i] = new Vector3(
                    center.x + Mathf.Cos(angle) * radius,
                    0f,
                    center.y + Mathf.Sin(angle) * radius);
            }
            return positions;
        }

        /// <summary>How far apart, in radians, each cover-dodge attempt tries next, alternating either
        /// side of a slot's own authored angle — small enough that a hedge row costs a few degrees, not
        /// a lap of the room.</summary>
        private const float CoverDodgeStep = 2f * Mathf.Deg2Rad;

        /// <summary>How far <see cref="ClearOfCover"/> will search either side of a slot's own angle
        /// before giving up and standing at the authored spot anyway — half the ring, so a dodge can
        /// never cross over and land on the ring's own opposite slot.</summary>
        private const float MaxCoverDodgeOffset = Mathf.PI;

        /// <summary>The ring angle to actually stand at: <paramref name="baseAngle"/> itself, unless
        /// that seeds a robot on top of authored cover (MV-459 — nothing before this checked the
        /// garrison's deterministic ring against the area's own hedge rows, so a Bruiser could be, and
        /// on the shipped world1_config.json WAS, seeded dead inside a shrub across ten of eighteen
        /// areas — stuck on geometry, unreachable, silently starving that area's
        /// <see cref="MaxWorlds.Arena.DeathRunState.TryGrantAreaPart"/>) or inside one of the area's own
        /// shed spawn rings (MV-496 — the same "stuck on geometry"/starved-part failure mode, just
        /// against a different obstacle: on the shipped config a8's seed#8 landed 1.53 m into its
        /// shed's 4.3 m spawn clearance). Walks outward from the authored angle at the SAME radius,
        /// alternating sides, until clear of both — the radius never changes, so a dodged slot stays
        /// exactly as inset from the walls as the ring formula always promised (and so it never leaves
        /// <see cref="WorldArea.Footprint"/>, which the ring's own 0.3x-of-the-shorter-side inset
        /// already guarantees with room to spare).</summary>
        private static float ClearOfCover(Vector2 center, float radius, float baseAngle, WorldCover[] cover, WorldShed[] sheds)
        {
            if (IsClearOfCover(center, radius, baseAngle, cover, sheds)) return baseAngle;

            for (float offset = CoverDodgeStep; offset <= MaxCoverDodgeOffset; offset += CoverDodgeStep)
            {
                if (IsClearOfCover(center, radius, baseAngle + offset, cover, sheds)) return baseAngle + offset;
                if (IsClearOfCover(center, radius, baseAngle - offset, cover, sheds)) return baseAngle - offset;
            }

            return baseAngle; // every angle on the ring is fouled - stand at the authored spot anyway
        }

        private static bool IsClearOfCover(Vector2 center, float radius, float angle, WorldCover[] cover, WorldShed[] sheds)
        {
            var point = new Vector2(center.x + Mathf.Cos(angle) * radius, center.y + Mathf.Sin(angle) * radius);

            if (cover != null)
            {
                foreach (WorldCover c in cover)
                {
                    if (c == null) continue;

                    ArenaCover body = new MapEntity
                    {
                        x = c.x, z = c.z, width = c.width, height = c.height, depth = c.depth, shape = c.shape,
                    }.ToCover();

                    if (body.DistanceTo(point) < MapValidation.SpawnClearance) return false;
                }
            }

            if (sheds != null)
            {
                foreach (WorldShed shed in sheds)
                {
                    if (shed == null) continue;
                    if (Vector2.Distance(point, new Vector2(shed.x, shed.z)) < MapValidation.SpawnRadius + MapValidation.SpawnClearance)
                        return false;
                }
            }

            return true;
        }
    }
}
