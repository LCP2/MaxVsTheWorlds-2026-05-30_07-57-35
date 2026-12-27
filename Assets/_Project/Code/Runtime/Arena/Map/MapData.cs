using System;
using System.Collections.Generic;
using UnityEngine;

namespace MaxWorlds.Arena
{
    /// <summary>What a zone is FOR. Drives nothing structural — a room is a room — but it is how the
    /// author says "this is the fight room" vs "this is the boss arena", and it is what the dressing
    /// and validation layers key off (a boss arena must stay clear of cover; an entry must not hold a
    /// factory).</summary>
    public enum ZoneKind { Entry, Open, Cover, Interior, Hazard, Dense, Boss, Bridge }

    /// <summary>Everything that can stand in a map. <see cref="EntityKind.Unknown"/> is what an
    /// unrecognised string parses to — the loader skips those rather than throwing, so a map authored
    /// against a newer build still loads the parts this build understands.</summary>
    public enum EntityKind
    {
        Unknown, PlayerSpawn, Factory, Gate, Boss, Cover, Prop, Pickup, AreaGate,
        Sludge, Deck, Ramp,   // MV-692
        Hatch,                // MV-697
        Replicator,           // MV-706
        Grate,                // MV-781
        Cradle,               // MV-1232
        Vent,                 // MV-1240
        Pylon,                // MV-1294
        Canister,             // MV-1296
        Current,              // MV-1300
        Airlock,              // MV-1305
        Challenge,            // MV-1318
        RepairBay,            // MV-1319
        Vault,                // MV-1321
        RocketCrate,          // MV-1448
        PartsCache,           // MV-1478
        ZeroPointPlinth,      // MV-1606
    }

    /// <summary>One room. An axis-aligned rectangle on the XZ plane, authored by its centre and size
    /// in metres — the same way the design board draws it. Walls are NOT authored: they are derived
    /// from the zone's edges (<see cref="MapGeometry"/>), so moving or resizing a room re-walls it
    /// automatically. That is the whole point of the engine.</summary>
    [Serializable]
    public sealed class MapZone
    {
        public string id;
        public string name;
        public string type = "open";
        public float x;       // centre X
        public float z;       // centre Z
        public float width;   // size along X
        public float depth;   // size along Z

        /// <summary>Elevation tier (MV-697): 0 is the floor, 1 is a deck built as a same-footprint
        /// overlay of another zone (<see cref="WorldArea.overlays"/>). <see cref="MapGeometry.Walls"/>
        /// skips a zone with <c>level &gt; 0</c> — its floor/fence were already built by the level-0 zone
        /// it overlays — and <see cref="MapData.ZoneAt(float, float, float)"/> is what a caller uses to
        /// resolve which of two same-footprint zones a 3D position is actually standing in.</summary>
        public int level;

        /// <summary>MV-902: the 1-based area index of the zone THIS one is a vertical overlay of
        /// (<see cref="WorldArea.overlays"/>, resolved by <see cref="WorldMapLoader.TryLoad"/> off that
        /// target's own <see cref="WorldArea.index"/>), or 0 for an ordinary, non-overlay zone. Lee's
        /// workbook names an overlay deck by the floor it roofs (e.g. World 2's a15 is "13 Up", not "15")
        /// while keeping the config's own index/play order untouched — this is what
        /// <see cref="MaxWorlds.UI.MinimapModel.AreaDisplayLabel"/> reads to show that player-facing name
        /// instead of the raw internal index.</summary>
        public int overlayOfIndex;

        /// <summary>Parsed once on first read and cached (MV-963) — <c>type</c> is authored once,
        /// at load, and never mutated afterward, so re-parsing it on every read (3x <c>string.Replace</c>
        /// + <c>Enum.TryParse</c>, previously done every single access from every hot-path caller) was
        /// pure waste. -1 means "not yet parsed".</summary>
        private int _kindCache = -1;

        public ZoneKind Kind
        {
            get
            {
                if (_kindCache < 0) _kindCache = (int)MapEnums.Zone(type);
                return (ZoneKind)_kindCache;
            }
        }

        /// <summary>The 1-based area number embedded in this zone's own id ("area7" -&gt; 7), or 0 if
        /// the id doesn't follow that convention (the compost clearing, an unrecognised zone). Parsed
        /// once and cached (MV-963) — same reasoning as <see cref="Kind"/>: <c>id</c> never changes
        /// after load, so callers that used to re-derive this from the raw string on every access
        /// (<see cref="MaxWorlds.Enemies.RobotEnemy.IsWellBehindPlayer"/> alone did it twice per call)
        /// now read a field.</summary>
        private int _areaIndexCache = int.MinValue;

        public int AreaIndex
        {
            get
            {
                if (_areaIndexCache == int.MinValue) _areaIndexCache = MapEnums.AreaIndexOf(id);
                return _areaIndexCache;
            }
        }

        public float XMin => x - width * 0.5f;
        public float XMax => x + width * 0.5f;
        public float ZMin => z - depth * 0.5f;
        public float ZMax => z + depth * 0.5f;

        public Vector3 Center => new Vector3(x, 0f, z);

        /// <summary>The room's middle on the floor plan. Same convention as everything else on the XZ
        /// plane: <c>x</c> is world X, <c>y</c> is world Z.</summary>
        public Vector2 CenterXz => new Vector2(x, z);

        public Rect Footprint => new Rect(XMin, ZMin, width, depth);

        public bool Contains(float px, float pz) =>
            px >= XMin && px <= XMax && pz >= ZMin && pz <= ZMax;

        /// <summary>True if <paramref name="a"/> and <paramref name="b"/> occupy the same physical
        /// footprint (MV-832) — the same room, or a level-0 floor and its level&gt;0 deck overlay
        /// (MV-697, e.g. World 2's a3/a19, a6/a15, a11/a13). An overlay's origin/size is copied
        /// verbatim from the zone it overlays at load time (<see cref="WorldMapLoader.TryLoad"/>), so
        /// rect equality is exactly this fact — no separate id-based lookup table to keep in sync with
        /// the JSON's own <see cref="WorldArea.overlays"/> links.</summary>
        public static bool ShareFootprint(MapZone a, MapZone b)
        {
            if (a == null || b == null) return false;
            if (ReferenceEquals(a, b)) return true;
            const float epsilon = 0.01f;
            return Mathf.Abs(a.x - b.x) < epsilon && Mathf.Abs(a.z - b.z) < epsilon &&
                   Mathf.Abs(a.width - b.width) < epsilon && Mathf.Abs(a.depth - b.depth) < epsilon;
        }

        /// <summary>Largest circle that fits in the room — the circle-strafe loop the player gets to
        /// use. A fight room with a small number here is a corridor wearing a room's name.</summary>
        public float InscribedRadius => Mathf.Min(width, depth) * 0.5f;

        /// <summary>Pulls a point back inside this room by <paramref name="edgeMargin"/> from every
        /// wall (MV-399: an aimed sentinel placement reticle must stay "constrained to the current
        /// arena's walkable space" rather than showing a target beyond a wall that then silently fails
        /// — the exact bug MV-393 flagged in Teleport). Degrades to the room's own centre if the margin
        /// alone exceeds the room's width/depth, rather than producing an inverted (min &gt; max) range.</summary>
        public Vector3 Clamp(Vector3 point, float edgeMargin)
        {
            float minX = XMin + edgeMargin, maxX = XMax - edgeMargin;
            float minZ = ZMin + edgeMargin, maxZ = ZMax - edgeMargin;
            if (minX > maxX) minX = maxX = x;
            if (minZ > maxZ) minZ = maxZ = z;
            return new Vector3(Mathf.Clamp(point.x, minX, maxX), point.y, Mathf.Clamp(point.z, minZ, maxZ));
        }
    }

    /// <summary>A way through between two rooms. The engine cuts the doorway out of the shared wall:
    /// <c>doorway = 0</c> opens the whole shared edge (how a patio opens out into a lawn),
    /// a positive <c>doorway</c> leaves a hole that wide (how a lawn necks down to a gate).
    /// <c>gate</c> names the gate entity that fills the hole — and the doorway is centred on THAT
    /// entity, so dragging the gate in the editor slides the doorway with it.</summary>
    [Serializable]
    public sealed class MapLink
    {
        public string from;
        public string to;
        public float doorway;   // metres; 0 = the whole shared edge is open
        public string gate;     // id of the gate entity filling this doorway (optional)
    }

    /// <summary>Anything that stands in a room: where Max starts, the factory, the gate it opens, the
    /// boss, cover to fight around, props, pickups. One flat record for every kind — a map file you
    /// can read top-to-bottom and a format that does not need a class per noun.</summary>
    [Serializable]
    public sealed class MapEntity
    {
        public string id;
        public string kind = "prop";
        public float x;
        public float z;

        /// <summary>Shed only (MV-1626) - an authored tether-tower spot; <see cref="hasTower"/> false = planner searches.</summary>
        public bool hasTower;
        public float towerX, towerZ;

        /// <summary>Replicator only (MV-1635) - an authored booster spot; see WorldReplicator.boosterSpot.</summary>
        public bool hasBoosterSpot;
        public float boosterX, boosterZ;

        /// <summary>Boss only (MV-1145) — the authored <see cref="WorldBoss.kind"/>, resolved by
        /// <see cref="WorldMapLoader"/>. Named separately from <see cref="kind"/> above, which already
        /// means the ENTITY kind ("boss", "cover", ...), not which row of
        /// <see cref="MaxWorlds.Bosses.BossKinds"/> builds this particular boss. Empty for every other
        /// entity, and empty here too unless a boss actually authors one — see
        /// <see cref="MaxWorlds.Bosses.BossKinds.Resolve"/> for what an empty value falls back to.</summary>
        public string bossKind = "";

        // Size. Used by cover/prop (the body) and by gate (its thickness/height; the WIDTH of a gate
        // is not authored here — it is the doorway of the link it fills, so the two can never disagree).
        public float width = 1f;
        public float height = 1f;
        public float depth = 1f;

        public string shape = "box";      // box | cylinder
        public string dressing = "none";  // none | tree | hedge | planter | shed | machinery | pipe
                                           // (art pass, YT-75; shed added YT-172; machinery added MV-744;
                                           // pipe added MV-802)

        /// <summary>Cover only (MV-917) — explicit behaviour: <c>solid</c> (default) or
        /// <c>see_through</c> (blocks movement only, never sight or shots). See
        /// <see cref="CoverKind"/>'s own doc comment for why this is additive alongside the existing
        /// dressing-keyed Hedge/Pipe exemption, not a replacement for it.</summary>
        public string coverKind = "solid";

        /// <summary>Cover only (MV-1412) — a wedge's solid corner: SE | SW | NW | NE. Unknown falls
        /// back to SE with the usual MapEnums warning.</summary>
        public string corner = "SE";

        /// <summary>Cover only (MV-1298) — resolved from <see cref="WorldCover.hp"/>. 0 (default, every
        /// other kind) means indestructible. 0 for every other kind.</summary>
        public float hp;

        /// <summary>Cover only (MV-1298) — set true at RUNTIME, directly on this instance, the moment a
        /// <see cref="MaxWorlds.Factories.DestructibleCover"/> breaks. Unlike every other field on this
        /// record, this one is mutated after load rather than authored — <see cref="ZoneRouteGrid"/>
        /// rasterises straight off <see cref="MapData.entities"/>, so flipping this here (rather than
        /// keeping a parallel "destroyed ids" set the grid would have to cross-reference) is what makes a
        /// broken piece stop blocking the very next <see cref="ZoneRouteGrid.Forget"/>-triggered re-solve.
        /// False for every other kind, and for every intact cover piece.</summary>
        public bool broken;

        /// <summary>Cover only (MV-1320) — resolved from <see cref="WorldCover.secret"/>. True means
        /// this destructible piece hides a cache behind a single hairline crack instead of the ordinary
        /// cracked-stages look. False (default) for every other kind, and for an ordinary destructible
        /// or indestructible piece.</summary>
        public bool secret;

        /// <summary>Factory only — resolved from <see cref="WorldShed.mobile"/> (MV-548, shed roadmap
        /// stage 3). <see cref="MapRuntime"/> gives a mobile factory a <c>CharacterController</c> and
        /// wires it into <see cref="MaxWorlds.Factories.MowerHutch.ConfigureMobility"/> instead of
        /// leaving it a static body.</summary>
        public bool mobile;

        /// <summary>Factory only (MV-547, shed roadmap stage 2) — the corner weapon-fitting tier
        /// authored for this shed's area, resolved from <see cref="WorldArea.shedFittings"/>. "none"
        /// (the default) for every other kind, and for any shed whose area authors none.</summary>
        public string fittingKind = "none";

        /// <summary>Factory only (MV-547) — how many of the shed's (up to 4) roof corners actually
        /// carry a fitting, resolved from <see cref="WorldArea.shedFittingCount"/> and clamped 0-4 by
        /// <see cref="WorldMapLoader"/>. 0 for every other kind.</summary>
        public int fittingCount;

        /// <summary>Ramp only (MV-692) — which wall of THIS rect abuts the deck it climbs to (N/E/S/W,
        /// <see cref="Wall"/>), resolved by <see cref="WorldMapLoader"/> from rect adjacency at load
        /// time. Replicator only (MV-860) — which side is its IN face, resolved from
        /// <see cref="WorldReplicator.facing"/> ("S" when unauthored). Current only (MV-1300) — the
        /// lane's own flow direction, resolved from <see cref="WorldCurrent.dir"/>. Airlock only
        /// (MV-1305) — cosmetic door-facing, resolved from <see cref="WorldAirlock.facing"/>. Vault only
        /// (MV-1321) — which side its door sits on, resolved from <see cref="WorldVault.door"/> ("S" when
        /// unauthored). Empty for every other kind.</summary>
        public string facing = "";

        /// <summary>Sludge only (MV-692) — the speed multiplier a mover standing inside this rect is
        /// scaled to, resolved from <see cref="WorldDials.sludgeSpeedMultiplier"/> at load time and
        /// carried on the otherwise-unused <see cref="height"/> field — same "reuse the shape, not the
        /// meaning" idiom as <see cref="mobile"/>/<see cref="opensOn"/> above.</summary>
        public float SludgeSpeedMultiplier => height;

        /// <summary>Current only (MV-1300) — the lane's drift speed in m/s, resolved from
        /// <see cref="WorldCurrent.speed"/> and carried on the otherwise-unused <see cref="height"/>
        /// field, same "reuse the shape, not the meaning" idiom as <see cref="SludgeSpeedMultiplier"/>.</summary>
        public float CurrentSpeedMps => height;

        /// <summary>Current only (MV-1307) — seconds between flips, resolved from
        /// <see cref="WorldCurrent.reverseEvery"/> and carried on the otherwise-unused (for Current)
        /// <see cref="crossingAt"/> field, same "reuse the shape, not the meaning" idiom as
        /// <see cref="CurrentSpeedMps"/>. 0 (default) means never reverses.</summary>
        public float CurrentReverseEverySec => crossingAt;

        /// <summary>Sludge only (MV-1164) — resolved from <see cref="WorldSludge.crossingAt"/>, WORLD
        /// metres along this rect's own run axis. 0 for every other kind.</summary>
        public float crossingAt;

        /// <summary>Sludge only (MV-1164) — resolved from <see cref="WorldSludge.crossingLength"/>.
        /// &lt;= 0 (default) means "no authored override, keep the normal auto-spaced crossings". 0 for
        /// every other kind.</summary>
        public float crossingLength;

        /// <summary>Hatch only (MV-697) — the deck's own resolved height it sits at, carried on the
        /// otherwise-unused <see cref="height"/> field, same "reuse the shape, not the meaning" idiom as
        /// <see cref="SludgeSpeedMultiplier"/>. Gate only (MV-697) — 1 when this <c>AreaGate</c>'s
        /// authored <c>opensWith</c> carried the <c>[DECK]</c> suffix (<see cref="WorldMapLoader"/> parses
        /// and strips it): the gate is built at deck height instead of the floor. 0 for every other
        /// kind.</summary>
        public int level;

        /// <summary>Replicator only (MV-706) — the maximum number of doublings this box can ever
        /// perform, resolved from <see cref="WorldReplicator.capacity"/>. 0 for every other kind.</summary>
        public int capacity;

        /// <summary>Pylon only (MV-1294) — the id of the relay or boss this pylon feeds, resolved from
        /// <see cref="WorldPylon.feeds"/>. Empty for every other kind.</summary>
        public string feeds = "";

        /// <summary>Pylon only (MV-1682): the guns on its roof, from <see cref="WorldPylon.guns"/>.</summary>
        public string[] pylonGuns = System.Array.Empty<string>();

        /// <summary>Pylon only (MV-1685): <see cref="WorldPylon.after"/>.</summary>
        public string after = "";

        /// <summary>Pylon only (MV-1685): drift (0 speed = none). Axis X when <see cref="driftAlongX"/>, between
        /// <see cref="driftLo"/> and <see cref="driftHi"/> (absolute metres), starting heading <see cref="driftSign"/>.</summary>
        public float driftSpeed, driftLo, driftHi, driftSign = 1f;
        public bool driftAlongX;

        /// <summary>Pylon only (MV-1685): <see cref="WorldDials.linkedPylonWindowSeconds"/>.</summary>
        public float linkedWindowSeconds;

        /// <summary>Cradle only (MV-1232) — resolved from <see cref="WorldCradle.composition"/>, handed
        /// straight to the built <see cref="MaxWorlds.Enemies.EnemySpawner.ConfigureAreaComposition"/>
        /// call. Null for every other kind.</summary>
        public WorldComposition cradleComposition;

        /// <summary>Challenge pad only (MV-1318) — this pad's own area's authored composition, or the
        /// world's dial-derived fallback if the area has none, resolved once by <see cref="WorldMapLoader"/>
        /// (it alone holds the <see cref="WorldConfig"/> a dial fallback needs) and handed straight to the
        /// built <see cref="MaxWorlds.Factories.ChallengePad.SetComposition"/> call — same "resolved at
        /// load, consumed at build" shape as <see cref="cradleComposition"/>. Null for every other kind.</summary>
        public WorldComposition challengeComposition;

        /// <summary>Challenge pad only (MV-1649) - the pad rectangle's X / Z size in metres.</summary>
        public float padW = 3f, padD = 3f;

        /// <summary>Parts Cache only (MV-1478) - the 0-based <see cref="WorldCatalog"/> index of the world this cache is in
        /// (resolved by <see cref="WorldMapLoader"/>, which alone holds the <see cref="WorldConfig"/>), or -1 if unresolved.</summary>
        public int worldIndex = -1;

        /// <summary>Deck only (MV-852) — resolved from <see cref="WorldDeck.walled"/>: every non-mouth
        /// edge gets a solid, collider-bearing parapet instead of the ordinary open MV-821 edge band.
        /// False for every other kind.</summary>
        public bool walled;

        /// <summary>Gate only — the unlock condition: the factory whose destruction opens this gate,
        /// or a comma-separated list of factories ALL of which must fall first (YT-92). Empty means
        /// the gate never opens, which validation rejects: a locked door with no key is a bug every
        /// time.
        ///
        /// A list rather than a per-gate flag because that is the sentence the level is trying to say
        /// — "this way opens when the hutch AND the greenhouse are gone" — and because it degrades to
        /// the single id the one-factory maps already carry.</summary>
        public string opensOn;

        /// <summary>The factories named in <see cref="opensOn"/>. Empty for anything that is not a
        /// keyed gate.</summary>
        public string[] Keys => MapEnums.Ids(opensOn);

        // Parsed once on first read and cached (MV-963), same reasoning as MapZone.Kind above: each of
        // these strings is authored once, at load, and never mutated afterward, so re-running
        // MapEnums' string.Replace + Enum.TryParse chain on every single access — this record's Kind
        // alone was read from every entity, every frame, by every whole-map scan below — was pure waste.
        private int _kindCache = -1;
        private int _shapeCache = -1;
        private int _dressingCache = -1;
        private int _coverKindCache = -1;

        public EntityKind Kind
        {
            get
            {
                if (_kindCache < 0) _kindCache = (int)MapEnums.Entity(kind);
                return (EntityKind)_kindCache;
            }
        }

        public CoverShape Shape
        {
            get
            {
                if (_shapeCache < 0) _shapeCache = (int)MapEnums.Shape(shape);
                return (CoverShape)_shapeCache;
            }
        }

        public CoverDressing Dressing
        {
            get
            {
                if (_dressingCache < 0) _dressingCache = (int)MapEnums.Dressing(dressing);
                return (CoverDressing)_dressingCache;
            }
        }

        public CoverKind CoverKind
        {
            get
            {
                // MV-1502: a railing is always see-through, whether or not coverKind is authored.
                if (_coverKindCache < 0)
                    _coverKindCache = Dressing == CoverDressing.Railing
                        ? (int)CoverKind.SeeThrough
                        : (int)MapEnums.CoverBehaviour(coverKind);
                return (CoverKind)_coverKindCache;
            }
        }

        public Vector3 Size => new Vector3(width, height, depth);
        public Vector2 CenterXz => new Vector2(x, z);

        /// <summary>World centre with Y derived so the body rests on the floor — a prop can never be
        /// authored half-buried or floating, because its Y is not authored at all.</summary>
        public Vector3 GroundedCenter => new Vector3(x, height * 0.5f, z);

        /// <summary>The same record expressed as the cover struct the rest of the game already
        /// speaks (<see cref="BackyardCover"/>, the dressing pass, the sight-line tests).</summary>
        public ArenaCover ToCover() =>
            new ArenaCover(string.IsNullOrEmpty(id) ? "Cover" : id, CenterXz, Size, Shape, Dressing, CoverKind,
                Shape == CoverShape.Wedge ? MapEnums.Corner(corner) : CoverCorner.SE);
    }

    /// <summary>
    /// A map: rooms, the ways between them, and the things standing in them. This — not a scene file,
    /// not a hand-placed hierarchy — is what a level IS (YT-89). <see cref="MapGeometry"/> turns it
    /// into walls and floor, <see cref="MapRuntime"/> turns it into GameObjects, and
    /// <see cref="MapValidation"/> refuses to build one that would not play.
    ///
    /// Serialized as JSON (<see cref="MapLibrary"/>) rather than a ScriptableObject asset on purpose:
    /// a text file is diffable in a PR, editable without the Unity editor open, and — critically —
    /// cannot be silently overridden by a stale copy serialized into the scene, which is exactly the
    /// trap the hand-built layout fell into.
    /// </summary>
    [Serializable]
    public sealed class MapData
    {
        public string name = "Untitled";

        /// <summary>MV-1662: the 0-based <see cref="WorldCatalog"/> index of the world this map was loaded from (resolved by
        /// <see cref="WorldMapLoader"/>), or -1 for a hand-built map - then no device takes an area-threat multiplier.</summary>
        public int worldIndex = -1;

        /// <summary>Used when a <see cref="WorldConfig"/> does not author its own wall height
        /// (<see cref="WorldConfig.wallHeight"/>) — kept as a named constant rather than a bare literal
        /// so <see cref="WorldMapLoader"/> can fall back to the exact same number.</summary>
        public const float DefaultWallHeight = 3.5f;

        public float wallHeight = DefaultWallHeight;

        /// <summary>MV-297: 40% of the previous 1 m default (was already cut once, 1.0 → 0.6, at the
        /// authored-map level by MV-246/YT-112 — this is the code-level default following suit). Named
        /// as a constant (MV-964) so code that only has a <see cref="WorldConfig"/> in hand — no built
        /// <see cref="MapData"/> — a world config never authors its own wall thickness — can fall back
        /// to the exact same number <see cref="WorldMapLoader"/> would.</summary>
        public const float DefaultWallThickness = 0.4f;

        public float wallThickness = DefaultWallThickness;

        /// <summary>The world's <see cref="WorldDials.deckHeight"/> (MV-697), carried here so
        /// <see cref="ZoneAt(float, float, float)"/> can tell "standing on the deck" from "standing on
        /// the floor beneath it" without a caller having to thread the world config through. Default
        /// matches <see cref="WorldDials.deckHeight"/>'s own default for a map built without one
        /// (a hand-built fixture, an older test).</summary>
        public float deckHeight = 2.5f;

        public MapZone[] zones = Array.Empty<MapZone>();
        public MapLink[] links = Array.Empty<MapLink>();
        public MapEntity[] entities = Array.Empty<MapEntity>();

        /// <summary>MV-997: this world's own finale exit doorway, if any — set by
        /// <see cref="WorldTransitions.ApplyExitDoorway"/> before <see cref="MapRuntime.Build"/> runs
        /// <see cref="MapGeometry.Walls"/>. Null for a map built without that call (every existing
        /// EditMode fixture that never opts in, and the last world, which has no next world to exit
        /// into) — behaviour for those is completely unchanged.</summary>
        public ExitDoorway? exitDoorway;

        /// <summary>This world's <see cref="WorldConfig.pressureNoun"/> (MV-741), carried here so
        /// <see cref="MapRuntime.Build"/> can hand it to the HUD without threading the world config
        /// through. Empty (unauthored) means the HUD falls back to World 1's default three-band wording.</summary>
        public string pressureNoun = "";

        /// <summary>This world's <see cref="WorldConfig.pressureCaption"/> (MV-741) — same "empty means
        /// not authored, fall back to the default" idiom as <see cref="pressureNoun"/>.</summary>
        public string pressureCaption = "";

        /// <summary>This world's <see cref="WorldConfig.replicatorNoun"/> (MV-1201) — the word a world
        /// whose sources are Replicators uses in place of "REPLICATORS" (the City's own "RELAYS").
        /// Empty (unauthored, every world but the City today) means "REPLICATORS", same "empty means not
        /// authored" idiom as <see cref="pressureNoun"/>.</summary>
        public string replicatorNoun = "";

        /// <summary>MV-1550: this world's <see cref="WorldConfig.deviceAreas"/> as area indices (a3 -> 3). Empty means
        /// not authored: <see cref="MaxWorlds.Pickups.ShedDeviceTethers.Plan"/> keeps its every-other-shed parity.</summary>
        public int[] deviceAreas = Array.Empty<int>();

        /// <summary>The value <see cref="dressingKit"/> carries for World 1's garden set (MV-750) —
        /// fence panels, hedges, trees, flower beds and the shed clutter <see cref="BackyardDressingSet"/>
        /// builds, plus the standalone <see cref="BackyardHomeShed"/>/<see cref="BackyardBackdrop"/>
        /// landmarks. The only value that string ever needs to compare against, named once so nobody
        /// has to spell "garden" correctly a second time.</summary>
        public const string GardenDressingKit = "garden";

        /// <summary>This world's <see cref="WorldConfig.dressingKit"/> (MV-750) — which Backyard-only
        /// scenery set (see <see cref="GardenDressingKit"/>) this world's rooms get dressed with, if
        /// any. Empty (unauthored, every world but World 1 today) means none: World 2 and World 3 keep
        /// whatever their own material palette already paints (<see cref="MaxWorlds.Rendering.BiomePalette"/>)
        /// and nothing more, rather than inheriting World 1's garden by default the way
        /// <see cref="BackyardDressing"/>/<see cref="BackyardHomeShed"/>/<see cref="BackyardBackdrop"/>
        /// used to (they keyed off "does a <see cref="BackyardPath"/> exist", true for every world
        /// since MV-687 made that component a host for all of them, not "is this actually World 1").</summary>
        public string dressingKit = "";

        /// <summary>True when this map authored the garden dressing kit — the single check every
        /// Backyard-only self-installer (<see cref="BackyardDressing"/>, <see cref="BackyardHomeShed"/>,
        /// <see cref="BackyardBackdrop"/>) gates on, so "which worlds get the garden" is answered once,
        /// here, rather than once per self-installer.</summary>
        public bool WantsGardenDressing => dressingKit == GardenDressingKit;

        public MapZone Zone(string zoneId)
        {
            if (zones == null || string.IsNullOrEmpty(zoneId)) return null;
            foreach (MapZone z in zones)
                if (z != null && z.id == zoneId) return z;
            return null;
        }

        public MapEntity Entity(string entityId)
        {
            if (entities == null || string.IsNullOrEmpty(entityId)) return null;
            foreach (MapEntity e in entities)
                if (e != null && e.id == entityId) return e;
            return null;
        }

        /// <summary>The first entity of a kind, or null. Most kinds are one-of in a slice map.</summary>
        public MapEntity First(EntityKind kind)
        {
            if (entities == null) return null;
            foreach (MapEntity e in entities)
                if (e != null && e.Kind == kind) return e;
            return null;
        }

        /// <summary>The zone a point falls in, or null if it is outside every room. Used to check that
        /// nothing is authored into the void.</summary>
        public MapZone ZoneAt(float px, float pz)
        {
            if (zones == null) return null;
            foreach (MapZone z in zones)
                if (z != null && z.Contains(px, pz)) return z;
            return null;
        }

        /// <summary>The zone a 3D position falls in, level-aware (MV-697): a footprint an overlay
        /// shares with the zone it overlays resolves to the deck zone once <paramref name="py"/> reads
        /// as "on the deck" (within <see cref="deckHeight"/> minus half a metre of it) AND the XZ point
        /// is actually standing on one of that zone's own <see cref="EntityKind.Deck"/>/
        /// <see cref="EntityKind.Hatch"/> rects (MV-833) — and to the floor zone otherwise. The rect
        /// check is what a bare height threshold on its own got wrong: a ramp climbs to full deck height
        /// well before it reaches the deck it serves, so a position partway up a ramp used to read as
        /// "on the deck" the moment it cleared the height bar, even though it was still standing over
        /// the ramp's own rect. This is the same rule <see cref="MaxWorlds.Enemies.AreaAccumulationDirector"/>
        /// and <see cref="MaxWorlds.Enemies.RobotEnemy"/> use to resolve which area a live position
        /// (Max's, a robot's) is actually standing in. Degrades to the plain floor match for any map
        /// with no overlay zones at all (every <see cref="MapZone.level"/> is 0), so this is a safe
        /// drop-in for every existing <see cref="ZoneAt(float, float)"/> call site that has a Y to give
        /// it.</summary>
        public MapZone ZoneAt(float px, float py, float pz)
        {
            if (zones == null) return null;

            bool onDeck = py >= deckHeight - 0.5f;
            MapZone floorMatch = null;

            foreach (MapZone z in zones)
            {
                if (z == null || !z.Contains(px, pz)) continue;
                if (onDeck && z.level > 0 && IsOverDeckSurface(px, pz)) return z;
                if (z.level == 0) floorMatch = z;
            }

            return floorMatch;
        }

        /// <summary>True if (<paramref name="px"/>, <paramref name="pz"/>) sits over an authored deck or
        /// hatch rect anywhere in the map (MV-833) — never a ramp rect, which is the whole point: a ramp
        /// carries a mover up to deck height without ever counting as the deck itself. A point can only
        /// ever fall inside a deck/hatch belonging to the same footprint <see cref="ZoneAt(float, float, float)"/>
        /// is already testing (no two areas' footprints overlap in XZ except a level-0/level&gt;0 overlay
        /// pair, which share theirs by definition), so this needs no separate zone-to-entity lookup.</summary>
        private bool IsOverDeckSurface(float px, float pz) => DeckEntityAt(px, pz) != null;

        /// <summary>MV-944: whether a position counts as "on the deck" for combat-level purposes — high
        /// enough to clear <see cref="deckHeight"/> AND actually standing over an authored Deck/Hatch rect
        /// (never a ramp mid-climb), the same rule <see cref="ZoneAt(float, float, float)"/> uses to pick
        /// an overlay pair's deck zone. Deliberately position-only, never <see cref="MapZone.level"/>: a
        /// true overlay pair (a15/a13, a17/a3) has a separate deck zone <c>ZoneAt</c> can hand back, but an
        /// in-place-deck area (a12, a single <see cref="WorldArea"/> whose garrison entries carry their own
        /// 0/1 <see cref="WorldGarrisonEntry.level"/>) has only ONE zone covering both — <c>ZoneAt</c>
        /// returns that same zone for a floor point and a deck point alike, so <c>zone.level</c> can never
        /// tell them apart there. This is the one test that works for both shapes, which is what MV-944's
        /// cross-level targeting filter needs.</summary>
        public bool IsOnDeck(float px, float py, float pz) => py >= deckHeight - 0.5f && IsOverDeckSurface(px, pz);

        /// <summary>Every Deck/Hatch entity in the map (MV-963), built once on first access and cached —
        /// <see cref="entities"/> never changes after load, so filtering the whole array down to the
        /// handful of Deck/Hatch rects on EVERY <see cref="DeckEntityAt"/> call (reached, per-frame, from
        /// <see cref="ZoneAt(float, float, float)"/>, <see cref="IsOnDeck"/>, <see cref="IsWalkable"/>,
        /// <see cref="MaxWorlds.Enemies.RobotEnemy.IsWellBehindPlayer"/>) was pure waste. Null-safe:
        /// <see cref="entities"/> is <see cref="Array.Empty{T}"/>'d by default, never actually null, but
        /// a hand-built test fixture can still leave it null.</summary>
        private MapEntity[] _deckEntitiesCache;

        private MapEntity[] DeckEntities()
        {
            if (_deckEntitiesCache != null) return _deckEntitiesCache;

            if (entities == null) return _deckEntitiesCache = Array.Empty<MapEntity>();

            var list = new List<MapEntity>();
            foreach (MapEntity e in entities)
            {
                if (e == null) continue;
                EntityKind kind = e.Kind;
                if (kind == EntityKind.Deck || kind == EntityKind.Hatch) list.Add(e);
            }
            return _deckEntitiesCache = list.ToArray();
        }

        /// <summary>Every Sludge entity in the map (MV-963), same cache-once idiom as
        /// <see cref="DeckEntities"/> — what <see cref="MapGeometry.SpeedMultiplierAt"/> walks instead of
        /// the whole, unfiltered <see cref="entities"/> array on every mover, every frame.</summary>
        private MapEntity[] _sludgeEntitiesCache;

        public MapEntity[] SludgeEntities()
        {
            if (_sludgeEntitiesCache != null) return _sludgeEntitiesCache;

            if (entities == null) return _sludgeEntitiesCache = Array.Empty<MapEntity>();

            var list = new List<MapEntity>();
            foreach (MapEntity e in entities)
                if (e != null && e.Kind == EntityKind.Sludge) list.Add(e);
            return _sludgeEntitiesCache = list.ToArray();
        }

        /// <summary>Every Vent entity in the map (MV-1240), same cache-once idiom as
        /// <see cref="SludgeEntities"/> — what <see cref="MaxWorlds.Arena.MapVentDamage.IsInVent"/> walks
        /// instead of the whole, unfiltered <see cref="entities"/> array every time the cycle fires.</summary>
        private MapEntity[] _ventEntitiesCache;

        public MapEntity[] VentEntities()
        {
            if (_ventEntitiesCache != null) return _ventEntitiesCache;

            if (entities == null) return _ventEntitiesCache = Array.Empty<MapEntity>();

            var list = new List<MapEntity>();
            foreach (MapEntity e in entities)
                if (e != null && e.Kind == EntityKind.Vent) list.Add(e);
            return _ventEntitiesCache = list.ToArray();
        }

        /// <summary>Every Current entity in the map (MV-1300), same cache-once idiom as
        /// <see cref="SludgeEntities"/> — what <see cref="MapGeometry.CurrentDriftAt"/> walks instead of
        /// the whole, unfiltered <see cref="entities"/> array every mover, every frame.</summary>
        private MapEntity[] _currentEntitiesCache;

        public MapEntity[] CurrentEntities()
        {
            if (_currentEntitiesCache != null) return _currentEntitiesCache;

            if (entities == null) return _currentEntitiesCache = Array.Empty<MapEntity>();

            var list = new List<MapEntity>();
            foreach (MapEntity e in entities)
                if (e != null && e.Kind == EntityKind.Current) list.Add(e);
            return _currentEntitiesCache = list.ToArray();
        }

        /// <summary>The Deck/Hatch entity (never a ramp — MV-833's own rule) whose rect contains
        /// (<paramref name="px"/>, <paramref name="pz"/>), or null if none does. Factored out of
        /// <see cref="IsOverDeckSurface"/> (MV-864) so <see cref="ResolveWalkableSurfacePoint"/> and
        /// <see cref="SnapToWalkableSurface"/> can clamp a Sentinel's deploy/follow point into the SAME
        /// rect this already answers yes/no against, rather than a separately-derived one.</summary>
        private MapEntity DeckEntityAt(float px, float pz)
        {
            MapEntity[] decks = DeckEntities();

            foreach (MapEntity e in decks)
            {
                float halfW = e.width * 0.5f, halfD = e.depth * 0.5f;
                if (px >= e.x - halfW && px <= e.x + halfW && pz >= e.z - halfD && pz <= e.z + halfD)
                    return e;
            }

            return null;
        }

        /// <summary>Clamps <paramref name="point"/>'s XZ into <paramref name="deck"/>'s own rect, pulled
        /// back <paramref name="edgeMargin"/> from its actual edge, and snaps Y to <see cref="deckHeight"/>
        /// — the one clamp-into-the-deck's-own-footprint shape both
        /// <see cref="ResolveWalkableSurfacePoint"/> (a fresh deploy) and <see cref="SnapToWalkableSurface"/>
        /// (a following Sentinel, every tick) need.</summary>
        private Vector3 ClampIntoDeckRect(MapEntity deck, Vector3 point, float edgeMargin)
        {
            float halfW = Mathf.Max(0f, deck.width * 0.5f - edgeMargin);
            float halfD = Mathf.Max(0f, deck.depth * 0.5f - edgeMargin);
            float cx = Mathf.Clamp(point.x, deck.x - halfW, deck.x + halfW);
            float cz = Mathf.Clamp(point.z, deck.z - halfD, deck.z + halfD);
            return new Vector3(cx, deckHeight, cz);
        }

        /// <summary>MV-864: resolves an aimed Sentinel deploy point onto the walkable surface at
        /// <paramref name="fromPosition"/>'s (Max's own) CURRENT level — a deck's own Deck/Hatch rect
        /// (never a ramp) when he is standing on one, his current room's floor otherwise — so a sentinel
        /// is never placed hanging in mid-air off a deck's edge or over/in a wall. Floor placement is
        /// clamped into Max's own zone by <paramref name="floorEdgeMargin"/> exactly as
        /// <see cref="MaxWorlds.UI.SentinelJoystickControl"/> already did before this ticket (MV-399) —
        /// unconditionally, never refused, since the floor case was never the bug this ticket fixes. A
        /// deck placement is refused (null) only when the nearest point on the deck's own (unmargined)
        /// rect is still further than <paramref name="maxDeckSearchDistance"/> from the raw aim (nothing
        /// walkable close enough counts as "there") or when a deck-level zone has no matching Deck/Hatch
        /// rect at all (an authoring gap). Returns <paramref name="aimedPoint"/> unchanged if
        /// <paramref name="fromPosition"/> is not standing in any authored zone — never refuses on
        /// incomplete zone data alone.</summary>
        public Vector3? ResolveWalkableSurfacePoint(
            Vector3 fromPosition, Vector3 aimedPoint, float deckEdgeMargin, float floorEdgeMargin, float maxDeckSearchDistance)
        {
            MapZone maxZone = ZoneAt(fromPosition.x, fromPosition.y, fromPosition.z);
            if (maxZone == null) return aimedPoint;

            if (maxZone.level == 0)
            {
                Vector3 clamped = maxZone.Clamp(aimedPoint, floorEdgeMargin);
                return new Vector3(clamped.x, fromPosition.y, clamped.z);
            }

            MapEntity deck = DeckEntityAt(fromPosition.x, fromPosition.z);
            if (deck == null) return null;

            float halfW = deck.width * 0.5f, halfD = deck.depth * 0.5f;
            float nearestX = Mathf.Clamp(aimedPoint.x, deck.x - halfW, deck.x + halfW);
            float nearestZ = Mathf.Clamp(aimedPoint.z, deck.z - halfD, deck.z + halfD);
            float dx = nearestX - aimedPoint.x, dz = nearestZ - aimedPoint.z;
            if (dx * dx + dz * dz > maxDeckSearchDistance * maxDeckSearchDistance) return null;

            return ClampIntoDeckRect(deck, aimedPoint, deckEdgeMargin);
        }

        /// <summary>MV-864: pins a Sentinel's per-frame movement target onto the walkable surface at
        /// <paramref name="fromPosition"/>'s (Max's own) level — Y snapped to that level's own height,
        /// XZ clamped into a deck's own rect so a following/sidestepping/separating Sentinel can never
        /// step off a deck edge, through a parapet, or over a wall. Unlike
        /// <see cref="ResolveWalkableSurfacePoint"/> this never refuses — a Sentinel already alive on the
        /// level must always have SOME point to stand at — degrading to <paramref name="point"/>
        /// unchanged if <paramref name="fromPosition"/> is not standing in any zone, or is at deck height
        /// with no matching Deck/Hatch rect underneath it (an authoring gap).
        ///
        /// MV-896: whether <paramref name="fromPosition"/> is "on a deck" is now decided the same way
        /// <see cref="ZoneAt(float, float, float)"/>'s own "onDeck" height test decides it — never by
        /// <c>zone.level</c>. World 2's a10/a11/a12 (MV-692: a deck entity authored directly inside its
        /// own level-0 area, no overlay) never set a level&gt;0 zone the way a15/a13's MV-697 overlay
        /// pair does, so the old <c>zone.level == 0</c> branch wrongly read every one of those three
        /// decks as plain floor — leaving a following Sentinel's XZ completely unclamped while Y still
        /// (coincidentally, since it reads Max's own true Y) matched the deck: exactly Lee's "hovering
        /// off the deck / standing on top of a wall" report, on the three decks that don't use the
        /// overlay pattern.</summary>
        public Vector3 SnapToWalkableSurface(Vector3 fromPosition, Vector3 point, float deckEdgeMargin)
        {
            MapZone zone = ZoneAt(fromPosition.x, fromPosition.y, fromPosition.z);
            if (zone == null) return point;

            bool onDeck = fromPosition.y >= deckHeight - 0.5f;
            // MV-953: floor level (0) directly -- never fromPosition.y. That used to read as floor level
            // only because Max's own Y coincidentally already sat there; when he fell through the world
            // (World 1 g20, a20->a21) it was -50, and every following Sentinel -- no gravity of its own --
            // got dragged straight down with him.
            if (!onDeck) return new Vector3(point.x, 0f, point.z);

            MapEntity deck = DeckEntityAt(fromPosition.x, fromPosition.z);
            return deck != null ? ClampIntoDeckRect(deck, point, deckEdgeMargin) : point;
        }

        /// <summary>MV-945: whether <paramref name="point"/> sits on the SAME walkable surface
        /// <paramref name="fromPosition"/> is already standing on — a deck's own rect (never a ramp)
        /// when <paramref name="fromPosition"/> reads as "on a deck" (the same
        /// <c>fromPosition.y &gt;= deckHeight - 0.5f</c> test <see cref="SnapToWalkableSurface"/> and
        /// <see cref="ZoneAt(float, float, float)"/> already use), that zone's own rect otherwise.
        /// <see cref="PlayerAbilities.ResolveSameRoomLanding"/> uses this to stop a same-room blink from
        /// landing past a deck's edge: <see cref="CapsuleFitsAt"/>-style overlap checks alone never
        /// catch this, since a deck's parapet colliders are deliberately kept OFF
        /// <see cref="CoverLayer"/> (they block <c>CharacterController.Move</c> directly, not a swept
        /// capsule query) — open air just past the edge has nothing on it to overlap. Degrades to true
        /// (never blocks) with no zone at <paramref name="fromPosition"/>, or with a deck reading "on
        /// deck" by height but no matching Deck/Hatch rect underneath (an authoring gap) — the same
        /// degrade <see cref="SnapToWalkableSurface"/> already uses, never a NEW refusal mode.</summary>
        public bool IsWalkable(Vector3 fromPosition, Vector3 point)
        {
            MapZone zone = ZoneAt(fromPosition.x, fromPosition.y, fromPosition.z);
            if (zone == null) return true;

            bool onDeck = fromPosition.y >= deckHeight - 0.5f;
            if (!onDeck) return zone.Contains(point.x, point.z);

            MapEntity deck = DeckEntityAt(fromPosition.x, fromPosition.z);
            if (deck == null) return true;

            float halfW = deck.width * 0.5f, halfD = deck.depth * 0.5f;
            return point.x >= deck.x - halfW && point.x <= deck.x + halfW &&
                   point.z >= deck.z - halfD && point.z <= deck.z + halfD;
        }

        /// <summary>MV-898: the walkable surface height directly beneath <paramref name="position"/> —
        /// this level's own <see cref="deckHeight"/> when <paramref name="position"/> reads as "on a
        /// deck" (the same <c>position.y &gt;= deckHeight - 0.5f</c> test <see cref="ZoneAt(float, float, float)"/>
        /// and <see cref="SnapToWalkableSurface"/> already use) AND its XZ actually sits over an
        /// authored Deck/Hatch rect (<see cref="DeckEntityAt"/>), the area floor (0) otherwise. Used by
        /// a ground-projected mark (a ring, a shadow) to place itself on the surface its owner is
        /// actually standing on, rather than on a fixed floor plane it was drawing on before this
        /// ticket.</summary>
        public float SurfaceHeightAt(Vector3 position)
        {
            MapZone zone = ZoneAt(position.x, position.y, position.z);
            if (zone == null) return 0f;

            bool onDeck = position.y >= deckHeight - 0.5f;
            if (!onDeck) return 0f;

            return DeckEntityAt(position.x, position.z) != null ? deckHeight : 0f;
        }

        /// <summary>True if two zone ids are joined by an authored <see cref="MapLink"/>, in either
        /// direction (MV-833) — a corridor works both ways even though a link's own from/to only records
        /// one gate's authoring order. <see cref="MaxWorlds.Enemies.AreaAccumulationDirector"/> uses this
        /// to refuse an area-tracker advance that isn't a step through an actual doorway (a gate, or a
        /// deck gate) into the area Max is currently in — the guard against skipping straight from a
        /// floor into a same-footprint deck the height check alone used to let through.</summary>
        public bool AreLinked(string zoneIdA, string zoneIdB)
        {
            if (links == null || string.IsNullOrEmpty(zoneIdA) || string.IsNullOrEmpty(zoneIdB)) return false;

            foreach (MapLink link in links)
            {
                if (link == null) continue;
                if ((link.from == zoneIdA && link.to == zoneIdB) || (link.from == zoneIdB && link.to == zoneIdA))
                    return true;
            }

            return false;
        }

        /// <summary>Bounding box of every room, in XZ. The floor is cut to this.</summary>
        public Rect Bounds()
        {
            if (zones == null || zones.Length == 0) return new Rect(0f, 0f, 0f, 0f);
            float xMin = float.MaxValue, xMax = float.MinValue;
            float zMin = float.MaxValue, zMax = float.MinValue;
            foreach (MapZone z in zones)
            {
                if (z == null) continue;
                xMin = Mathf.Min(xMin, z.XMin); xMax = Mathf.Max(xMax, z.XMax);
                zMin = Mathf.Min(zMin, z.ZMin); zMax = Mathf.Max(zMax, z.ZMax);
            }
            return new Rect(xMin, zMin, xMax - xMin, zMax - zMin);
        }
    }

    /// <summary>String ↔ enum for the map format. The format stores words, not numbers: JsonUtility
    /// writes enums as integers, which would make the map file unreadable to a human and would
    /// silently re-map every value the day someone inserts a case in the middle of an enum.</summary>
    public static class MapEnums
    {
        public static ZoneKind Zone(string s) =>
            Parse(s, ZoneKind.Open, nameof(Zone));

        public static EntityKind Entity(string s) =>
            Parse(s, EntityKind.Unknown, nameof(Entity));

        public static CoverShape Shape(string s) =>
            Parse(s, CoverShape.Box, nameof(Shape));

        public static CoverCorner Corner(string s) =>
            Parse(s, CoverCorner.SE, nameof(Corner));

        public static CoverDressing Dressing(string s) =>
            Parse(s, CoverDressing.None, nameof(Dressing));

        public static CoverKind CoverBehaviour(string s) =>
            Parse(s, CoverKind.Solid, nameof(CoverBehaviour));

        /// <summary>The 1-based area number of an "area&lt;N&gt;" zone id, or 0 for anything else (the
        /// compost clearing, an unrecognised id, standing in the void) — moved here from
        /// <see cref="MaxWorlds.Enemies.AreaAccumulationDirector"/> (MV-963) so <see cref="MapZone.AreaIndex"/>
        /// can share it. Ordinal <c>StartsWith</c> (a ternary/culture-aware compare on every zone id was
        /// measured cost, MV-963) and <c>AsSpan</c> instead of <c>Substring</c> so a caller that only has
        /// the raw string — the one case this can't be cached for — never allocates either.</summary>
        public static int AreaIndexOf(string zoneId)
        {
            if (string.IsNullOrEmpty(zoneId) || !zoneId.StartsWith("area", System.StringComparison.Ordinal)) return 0;
            return int.TryParse(zoneId.AsSpan(4), out int n) ? n : 0;
        }

        /// <summary>A comma-separated list of entity ids, as written by hand: <c>"a, b"</c> and
        /// <c>"a,b"</c> and <c>"a"</c> all say what they look like they say. Ids themselves are taken
        /// verbatim — they are names, not words, and nothing here may quietly rewrite one.</summary>
        public static string[] Ids(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return Array.Empty<string>();

            string[] parts = s.Split(',');
            var ids = new List<string>(parts.Length);
            foreach (string part in parts)
            {
                string id = part.Trim();
                if (id.Length > 0) ids.Add(id);
            }
            return ids.ToArray();
        }

        /// <summary>Case- and separator-insensitive: <c>playerSpawn</c>, <c>PlayerSpawn</c> and
        /// <c>player_spawn</c> all mean the same thing, because a map file is written by hand.
        /// A non-empty value that still fails to parse is a typo, not the "not authored" idiom
        /// (that's what empty/whitespace is for) — so it logs a warning naming the field, the
        /// offending string and the fallback used, instead of swallowing it silently (MV-764).</summary>
        private static T Parse<T>(string s, T fallback, string fieldName) where T : struct, Enum
        {
            if (string.IsNullOrWhiteSpace(s)) return fallback;
            string cleaned = s.Replace("_", string.Empty).Replace("-", string.Empty).Replace(" ", string.Empty);
            if (Enum.TryParse(cleaned, ignoreCase: true, out T parsed)) return parsed;
            Debug.LogWarning($"MapEnums.{fieldName}: unrecognised value \"{s}\", falling back to {fallback}.");
            return fallback;
        }
    }
}
