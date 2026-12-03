using System.Collections.Generic;
using UnityEngine;

namespace MaxWorlds.Arena
{
    public enum CoverShape { Box, Cylinder, Wedge }

    /// <summary>MV-1412: which corner of a wedge's square is SOLID (E = +X, N = +Z). The slanted
    /// bank face looks toward the opposite corner. Meaningless for any other shape.</summary>
    public enum CoverCorner { SE, SW, NW, NE }

    /// <summary>What a cover piece looks like once the art pass has been through (YT-75). The BOX is
    /// what the game reasons about — it is the collider, and none of these change it. This only says
    /// which kit models get built inside it.
    ///
    /// <see cref="Machinery"/> is World 3's own category (MV-744) — the Reef equivalent of
    /// <see cref="Tree"/>, dressed by <see cref="ReefDressing.DressCover"/> into a coolant turret
    /// (<see cref="MaxWorlds.Rendering.ReefKit.BuildCoolantTurret"/>) instead of a Backyard kit model.
    /// A cover piece authored "crate" stays <see cref="None"/> on purpose — a bare box already reads
    /// as cargo once <see cref="ReefDressing.DressCover"/> re-skins it with its own crate material
    /// (<see cref="MaxWorlds.Rendering.ReefKit.ApplyCrateSkin"/>, MV-1019), so it needs no separate
    /// model built on top of it.
    ///
    /// <see cref="Pipe"/> (MV-802, "Pipes as structure") is World 2's own sixth class — a floor-level
    /// main lying along the cover's longer axis, built by
    /// <see cref="MaxWorlds.Rendering.StormdrainKit.BuildPipeMain"/> — the ticket's answer to "floor
    /// mains as a cover dressing, not a freestanding placement": it uses the cover piece's own
    /// collider and footprint, adding none.
    ///
    /// <see cref="CafeTable"/>/<see cref="PlanterBox"/>/<see cref="Bollard"/> (MV-1181) and
    /// <see cref="BikeRack"/>/<see cref="Bench"/>/<see cref="Bin"/> (MV-1192) are Market Street's
    /// low-profile street furniture, genuinely under the engine's ordinary
    /// <see cref="Map.MapValidation.MinCoverHeight"/> chase-cover floor — see
    /// <see cref="Map.MapValidation.LowProfileCoverDressings"/> for the exemption this adds.
    ///
    /// The remaining Market Street dressings (MV-1176) — <see cref="Truck"/> through
    /// <see cref="Tub"/> — are ordinary, full-height cover and need no such exemption.
    ///
    /// <see cref="ReefPillar"/> through <see cref="ReefCrate"/> (MV-1215) are the Reef's own structure
    /// kit — Lee's 17 Oct 2026 concept-frame approval — built by <see cref="Rendering.ReefKit"/> and
    /// routed by <see cref="ReefDressing.DressCover"/>. <see cref="ReefPlanter"/>/<see cref="ReefFloorPipe"/>
    /// are see-through (table in the ticket) and low-profile, same footing as <see cref="Pipe"/> above —
    /// see <see cref="Map.MapValidation.LowProfileCoverDressings"/>. <see cref="ReefCrate"/> is an
    /// explicit alternative to leaving a crate dressed <see cref="None"/> (MV-1019's own original
    /// shortcut) now that the V8 layout ticket can author it by name.
    ///
    /// <see cref="ReefBulkhead"/> (MV-1254) is the V9 layout's word for the 281 <c>aN_hM</c> hull-fill
    /// pieces that shape every Reef room — raised from a plain 1.8 m "none" slab to a 3 m wall-height
    /// ribbed machinery wall, built by <see cref="Rendering.ReefKit.BuildBulkhead"/>. Full height, solid,
    /// same "collider stays, art swaps" contract as every other structure-kit piece.
    ///
    /// <see cref="ShipDropship"/> through <see cref="ShipBulkheadStub"/> (MV-1230) are the Mothership's
    /// own ship kit — built by <see cref="Rendering.ShipKit"/> and routed by
    /// <see cref="ShipDressing.DressCover"/>. <see cref="ShipGlassCase"/>/<see cref="ShipConveyor"/> are
    /// see-through (ticket: "shots pass"), the same table-driven exemption <see cref="Pipe"/> above
    /// already uses; <see cref="ShipConveyor"/> is also low-profile (0.6 m, under
    /// <see cref="Map.MapValidation.MinCoverHeight"/>) — see
    /// <see cref="Map.MapValidation.LowProfileCoverDressings"/>.</summary>
    public enum CoverDressing
    {
        None, Tree, Hedge, Planter, Shed, Machinery, Pipe, CafeTable, PlanterBox, Bollard,
        BikeRack, Bench, Bin,
        Truck, Bus, Car, Barrier, Fence, LampPost, RoadSign, Pallet, FlowerStall, FruitStall,
        ClockPost, BookCart, Lockers, ABoard, PostBox, Tub,
        ReefPillar, ReefManifold, ReefDrum, ReefConsole, ReefPlanter, ReefFloorPipe, ReefCrate,
        ReefBulkhead,
        ShipDropship, ShipDropPod, ShipCrate, ShipCrateLow, ShipGlassCase, ShipConveyor,
        ShipConsoleBank, ShipBulkheadStub,
        Railing, // MV-1502: always see-through (blocks bodies, not sight/shots), never destructible
    }

    /// <summary>MV-917: a cover piece's behaviour, as an explicit, data-driven property rather than an
    /// inference from <see cref="CoverDressing"/> — dressing is how a piece LOOKS, not how it behaves,
    /// and World 2's pipe barriers (<c>|</c>) and collapsed gratings (<c>X</c>) need to say "blocks
    /// movement only" without that being bolted onto their art choice. <see cref="Solid"/> is the
    /// default so an unauthored piece never changes behaviour by accident.
    ///
    /// This is layered ADDITIVELY alongside the existing <see cref="CoverDressing.Hedge"/>/
    /// <see cref="CoverDressing.Pipe"/> exemption in <see cref="MaxWorlds.Arena.Map.MapRuntime.BuildCover"/>
    /// (MV-400, MV-863), not a replacement for it: World 2's already-shipped pipe cover carries no
    /// <c>coverKind</c> yet (MV-917's own AC forbids touching that data — the design workbook's
    /// re-authored config lands it later) and defaulting <see cref="Solid"/> would silently revert
    /// those 29 pieces to blocking sight and shots, undoing Lee's own MV-863 decision. Keeping both
    /// checks means today's data is untouched and new data authored with <c>coverKind: "see_through"</c>
    /// works immediately, on any dressing.</summary>
    public enum CoverKind { Solid, SeeThrough }

    /// <summary>One free-standing cover prop in the lawn (YT-68). Sits on the floor by construction:
    /// only its XZ centre is authored, the height follows from the size, so a prop can never be
    /// authored half-buried or floating.</summary>
    [System.Serializable]
    public struct ArenaCover
    {
        public string Name;
        public Vector2 CenterXz;
        public Vector3 Size;      // full world size (a cylinder's X/Z are its diameter)
        public CoverShape Shape;
        public CoverDressing Dressing;
        public CoverKind Kind;
        public CoverCorner Corner; // MV-1412: Wedge only; footprint stays the full square

        public ArenaCover(string name, Vector2 centerXz, Vector3 size, CoverShape shape,
                          CoverDressing dressing = CoverDressing.None, CoverKind kind = CoverKind.Solid,
                          CoverCorner corner = CoverCorner.SE)
        {
            Name = name; CenterXz = centerXz; Size = size; Shape = shape; Dressing = dressing; Kind = kind;
            Corner = corner;
        }

        /// <summary>World centre — Y derived so the prop rests on the ground plane (y=0).</summary>
        public Vector3 Center => new Vector3(CenterXz.x, Size.y * 0.5f, CenterXz.y);

        /// <summary>Footprint in XZ. A cylinder uses its bounding square — conservative, which is
        /// what we want when asking "does this block a spawn / a lane".</summary>
        public Rect Footprint => new Rect(
            CenterXz.x - Size.x * 0.5f, CenterXz.y - Size.z * 0.5f, Size.x, Size.z);

        /// <summary>Shortest distance from the footprint to an XZ point (0 if inside).</summary>
        public float DistanceTo(Vector2 p)
        {
            Rect r = Footprint;
            float dx = Mathf.Max(r.xMin - p.x, 0f, p.x - r.xMax);
            float dy = Mathf.Max(r.yMin - p.y, 0f, p.y - r.yMax);
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>Shortest distance between this footprint and <paramref name="other"/>'s footprint
        /// (0 if they touch or overlap) — rectangle to rectangle, not rectangle to a single point
        /// (MV-649: measuring a boss's clearance from its centre punished a boss with a large body).</summary>
        public float DistanceTo(ArenaCover other)
        {
            Rect a = Footprint, b = other.Footprint;
            float dx = Mathf.Max(0f, Mathf.Max(a.xMin - b.xMax, b.xMin - a.xMax));
            float dy = Mathf.Max(0f, Mathf.Max(a.yMin - b.yMax, b.yMin - a.yMax));
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        public bool Overlaps(ArenaCover other) => Footprint.Overlaps(other.Footprint);
    }

    /// <summary>
    /// The cover set that turns the lawn from an empty box into a fight (YT-68): three props that
    /// break the straight line between Max and the swarm, so there are safe angles to swing through
    /// and loops to kite around instead of one open beeline.
    ///
    /// All three sit OFF the centre line and clear of the shed's spawn ring, so the critical path
    /// (patio → shed → gate) still reads at the fixed ~72° camera and robots never spawn inside a
    /// prop. Those aren't conventions to remember — they're invariants checked by
    /// <see cref="Validate"/> and by the EditMode tests, so a bad number fails the build, not a
    /// playtest.
    /// </summary>
    public static class BackyardCover
    {
        /// <summary>The centre strip kept clear of props, either side of x=0: the mission path.</summary>
        public const float CentreLaneHalfWidth = 3f;

        /// <summary>Cover must keep this clear of the side walls, so nothing forms a concave pocket
        /// a chasing robot can wedge itself into.</summary>
        public const float WallMargin = 2f;

        /// <summary>Narrowest gap the player must always have to run through, at any depth.</summary>
        public const float MinFreeChannel = 6f;

        /// <summary>Clearance a prop must leave OUTSIDE the shed's spawn ring. Merely not touching
        /// the ring isn't enough — a robot has a body (~0.5 m), so a prop tangent to the ring still
        /// spawns robots halfway inside it.</summary>
        public const float SpawnClearance = 0.8f;

        /// <summary>The Backyard's cover, read from the map (YT-89). It used to be written out here as
        /// three literals, but the map is where cover is authored now — and a second copy of the set
        /// living in code would be a copy nobody edits and everybody trusts. Restating it here would
        /// be exactly the trap this stopped being: a definition that looks authoritative and changes
        /// nothing.</summary>
        public static ArenaCover[] Default => _default ??= FromTheMap();

        private static ArenaCover[] _default;

        private static ArenaCover[] FromTheMap()
        {
            MapData map = MapLibrary.Load(MapLibrary.BackyardSlice);
            if (map == null) return new ArenaCover[0];

            List<MapEntity> cover = MapValidation.Kind(map, EntityKind.Cover);
            var set = new ArenaCover[cover.Count];
            for (int i = 0; i < cover.Count; i++) set[i] = cover[i].ToCover();
            return set;
        }

        /// <summary>Widest continuous gap a player can run through at depth <paramref name="z"/>,
        /// across the lawn. Guards against a prop set that walls the room off.</summary>
        public static float FreeChannelAt(BackyardPathLayout layout, IReadOnlyList<ArenaCover> cover, float z)
        {
            float min = -layout.LawnHalfWidth, max = layout.LawnHalfWidth;

            // Blocked x-intervals at this depth, in order.
            var blocked = new List<Vector2>();
            foreach (var c in cover)
            {
                Rect r = c.Footprint;
                if (z < r.yMin || z > r.yMax) continue;
                blocked.Add(new Vector2(Mathf.Max(r.xMin, min), Mathf.Min(r.xMax, max)));
            }
            blocked.Sort((a, b) => a.x.CompareTo(b.x));

            float widest = 0f, cursor = min;
            foreach (var b in blocked)
            {
                if (b.x > cursor) widest = Mathf.Max(widest, b.x - cursor);
                cursor = Mathf.Max(cursor, b.y);
            }
            return Mathf.Max(widest, max - cursor);
        }

        /// <summary>True when every prop is inside the lawn, off the mission line, clear of the
        /// walls, clear of the shed's spawn ring, not intersecting another prop, and leaves a
        /// runnable channel at every depth. <paramref name="reason"/> names the first breach.</summary>
        public static bool Validate(BackyardPathLayout layout, IReadOnlyList<ArenaCover> cover,
                                    float shedZ, float spawnRadius, out string reason)
        {
            var ring = new Vector2(0f, shedZ);

            for (int i = 0; i < cover.Count; i++)
            {
                ArenaCover c = cover[i];
                Rect r = c.Footprint;

                if (r.yMin < layout.LawnStartZ || r.yMax > layout.GateZ)
                { reason = $"{c.Name} is outside the lawn along Z"; return false; }

                if (Mathf.Max(Mathf.Abs(r.xMin), Mathf.Abs(r.xMax)) > layout.LawnHalfWidth - WallMargin)
                { reason = $"{c.Name} is too close to a side wall (pocket a robot could wedge in)"; return false; }

                if (r.xMin < CentreLaneHalfWidth && r.xMax > -CentreLaneHalfWidth)
                { reason = $"{c.Name} blocks the centre line of the mission path"; return false; }

                if (c.DistanceTo(ring) < spawnRadius + SpawnClearance)
                { reason = $"{c.Name} crowds the shed's spawn ring — robots would spawn inside it"; return false; }

                if (c.Size.y < 1f)
                { reason = $"{c.Name} is too short to break a chase"; return false; }

                for (int j = i + 1; j < cover.Count; j++)
                {
                    if (c.Overlaps(cover[j]))
                    { reason = $"{c.Name} overlaps {cover[j].Name}"; return false; }
                }
            }

            // Sweep the room in 0.5 m steps: the player must always have somewhere to run.
            for (float z = layout.LawnStartZ; z <= layout.GateZ; z += 0.5f)
            {
                if (FreeChannelAt(layout, cover, z) < MinFreeChannel)
                { reason = $"cover pinches the lawn shut at z={z}"; return false; }
            }

            reason = null;
            return true;
        }
    }
}
