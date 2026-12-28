using System;
using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Enemies;

namespace MaxWorlds.Arena
{
    /// <summary>Which wall of an area, in the world-config schema (MV-267, Confluence MVW 34439170
    /// §7). A rectangle has exactly four; a gate names one on each of the two areas it joins.</summary>
    public enum Wall { N, E, S, W }

    public static class WallEnums
    {
        public static bool TryParse(string s, out Wall wall) =>
            Enum.TryParse(s, ignoreCase: true, out wall);

        /// <summary>The wall a gate on the far side of this one connects to on a rectangular area —
        /// N faces S, E faces W. A gate that does not join opposite walls is not a doorway between two
        /// neighbouring rooms, it is two rooms poking through each other's corner.</summary>
        public static Wall Opposite(Wall wall) => wall switch
        {
            Wall.N => Wall.S,
            Wall.S => Wall.N,
            Wall.E => Wall.W,
            Wall.W => Wall.E,
            _ => wall,
        };
    }

    [Serializable]
    public sealed class WorldAreaOrigin
    {
        public float x;
        public float z;
    }

    [Serializable]
    public sealed class WorldAreaSize
    {
        public float w;
        public float d;
    }

    /// <summary>A shed area's factory position (MV-270) — where <see cref="WorldMapLoader"/> builds the
    /// <c>MowerHutch</c> that makes <see cref="WorldArea.hasShed"/> real. <see cref="id"/> is optional,
    /// authoring-only reference — <see cref="WorldArea.ShedId"/> is what actually names the built
    /// entity (MV-475), not this field.</summary>
    [Serializable]
    public sealed class WorldShed
    {
        public string id;
        public float x;
        public float z;
        public string produces;

        /// <summary>True once a world authors this shed to walk (MV-562 schema; MV-548 runtime). A
        /// mobile shed is validated exactly like a static one (MV-655) — the same spawn-ring cover
        /// clearance every shed gets, and the same <see cref="MapValidation.MinShedWallMargin"/> that
        /// only applies once an area carries more than one shed. Propagated onto the built
        /// <see cref="MapEntity"/> by <see cref="WorldMapLoader"/> and read by
        /// <see cref="MapRuntime.Build"/>/<see cref="MaxWorlds.Factories.MowerHutch"/>.</summary>
        public bool mobile;

        /// <summary>MV-1626: optional authored spot for this shed's tethered ability tower. Absent (JsonUtility
        /// default-constructs it at 0,0) means the planner searches; any non-origin value is used exactly.</summary>
        public WorldShedTower tower;
    }

    /// <summary>MV-1626: an authored tower position (world x, z).</summary>
    [Serializable]
    public sealed class WorldShedTower
    {
        public float x;
        public float z;
    }

    /// <summary>Corner weapon-fitting tier a shed carries (MV-547, shed roadmap stage 2) — fixed per
    /// area, per the World &amp; Difficulty Framework's authored-curve rule (never scaled to Max).
    /// Resolved from <see cref="WorldArea.shedFittings"/> by <see cref="ShedFittingKindEnums.Parse"/>.</summary>
    public enum ShedFittingKind { None, Spiker, Laser, Missile }

    public static class ShedFittingKindEnums
    {
        /// <summary>Unrecognised or empty parses to <see cref="ShedFittingKind.None"/> — same
        /// "0/empty means not authored" idiom every other optional world-config field uses.</summary>
        public static ShedFittingKind Parse(string s) =>
            Enum.TryParse(s, ignoreCase: true, out ShedFittingKind kind) ? kind : ShedFittingKind.None;
    }

    /// <summary>One authored grate (MV-688) a Grate Lurker rises from and submerges back into — a 1 m
    /// round floor decal, flush with the ground. <see cref="x"/>/<see cref="z"/> are in the SAME
    /// coordinate space <see cref="WorldGarrisonEntry"/> already uses (absolute, not area-local like
    /// <see cref="WorldSludge"/>'s MIN-corner rects), since a Lurker's garrison entry must COINCIDE with
    /// one of these exactly — <see cref="MapValidation"/> checks the two against each other directly,
    /// with no rect math in between.</summary>
    [Serializable]
    public sealed class WorldGrate
    {
        public string id;
        public float x;
        public float z;
    }

    /// <summary>One authored, exact robot placement (MV-559) — a designer's "this Blinker stands
    /// here" override for <see cref="MaxWorlds.Enemies.Garrison.SeedPositions"/>'s otherwise-even
    /// ring. <see cref="kind"/> is the same lowercase key set <see cref="WorldComposition"/> uses.</summary>
    [Serializable]
    public sealed class WorldGarrisonEntry
    {
        public string kind;
        public float x;
        public float z;

        /// <summary>Elevation tier (MV-697), default 0 (floor). 1 means this robot stands on a deck —
        /// <see cref="MaxWorlds.Enemies.Garrison.SeedSlots(WorldArea, int, WorldConfig)"/> resolves its
        /// spawn Y to the deck it lands on instead of the floor, and it is what
        /// <see cref="MaxWorlds.Enemies.RobotEnemy.SetLevel"/> reads to leash its steering to that same
        /// deck rather than letting it climb down.</summary>
        public int level;

        /// <summary>MV-1321: this robot always spawns as the KEY elite — bypasses the ordinary elite %
        /// roll AND the per-area elite cap (<see cref="MaxWorlds.Enemies.EliteRoll.TryRoll"/> is never
        /// consulted for it), though its affix still rolls normally from the world's own list. Its
        /// nameplate reads "ELITE  KEY" and it drops a <see cref="MaxWorlds.Pickups.PickupKind.VaultKey"/>
        /// on any removal (a kill, a clean-up safety-net kill, or a Despawn) — see
        /// <see cref="MaxWorlds.Enemies.RobotEnemy.CarriesKey"/>. Default false.</summary>
        public bool carriesKey;

        /// <summary>MV-1586: this robot always rolls elite (affix from the world's list via
        /// <see cref="MaxWorlds.Enemies.EliteRoll.RollAffixForced"/>), bypassing the chance roll and the
        /// live cap, but - unlike <see cref="carriesKey"/> - carries no key. Default false.</summary>
        public bool elite;

        /// <summary>MV-1427: squad id. Robots in the same area with the same non-empty id form one squad
        /// (only read when <see cref="WorldDials.squadTactics"/> is on). Empty = a squad of one.</summary>
        public string squad;

        /// <summary>MV-1427: a post robot treats its spawn point as its post (only read when
        /// <see cref="WorldDials.squadTactics"/> is on).</summary>
        public bool post;
    }

    /// <summary>Where the boss stands in its arena (MV-270) — the compost clearing's Big Bermuda.</summary>
    [Serializable]
    public sealed class WorldBoss
    {
        public string id;
        public float x;
        public float z;
        public WorldAreaSize size;

        /// <summary>Which row of <see cref="MaxWorlds.Bosses.BossKinds"/> builds this boss (MV-1145).
        /// Empty/unauthored on every shipped config today — <see cref="MaxWorlds.Bosses.BossKinds.Resolve"/>
        /// falls back to this boss's own <see cref="id"/>, then to Big Bermuda, so "anchorhead" and
        /// "sludgequeen" keep working with no config edit.</summary>
        public string kind;
    }

    /// <summary>An area's authored, exact enemy composition (MV-365) — when present on a
    /// <see cref="WorldArea"/>, this replaces <see cref="WorldConfig.SolveComposition"/>'s
    /// dial-derived budget solve for that area entirely: the designer's own counts are the answer,
    /// not a target the solver approximates. This is what makes per-area composition "authored and
    /// tunable without a code change" (MV-365 AC5) — retuning an arena's enemy mix is a JSON edit to
    /// this block, same as retuning its cover.</summary>
    [Serializable]
    public sealed class WorldComposition
    {
        public int rusher;
        public int bruiser;
        public int heavy;
        public int brute;
        public int gunner;
        public int launcher;
        public int blinker;
        public int bolter; // MV-539: the fourth ranged/special kind, authored-composition only for now

        /// <summary>MV-688: the Grate Lurker — authored-composition only, same footing as
        /// <see cref="bolter"/>, and never drawn by <see cref="MaxWorlds.Enemies.EnemyMix.AreaCadence"/>'s
        /// ambient shed cadence (a Lurker only ever exists tied to an authored grate).</summary>
        public int lurker;

        /// <summary>MV-691/MV-700: the Pipe Turret — authored-composition only, same footing as
        /// <see cref="bolter"/>/<see cref="lurker"/>. Every garrisoned Turret must be covered by a count
        /// here (<see cref="MaxWorlds.Arena.MapValidation"/>'s garrison-vs-composition rule) — MV-700
        /// found World 2's turrets failing that check because this field didn't exist yet.</summary>
        public int turret;

        /// <summary>MV-705: the Sludge Drone — authored-composition only, same footing as
        /// <see cref="bolter"/>, and (unlike <see cref="lurker"/>) drawn by the ambient shed cadence like
        /// any other authored kind — it needs no grate to exist.</summary>
        public int sludger;

        /// <summary>MV-707: the Cart Charger — authored-composition only, same footing as
        /// <see cref="bolter"/>/<see cref="sludger"/>, drawn by the ambient shed cadence (it needs no
        /// grate coincidence, unlike <see cref="lurker"/>).</summary>
        public int charger;

        /// <summary>MV-1217: the Dreadnought — authored-composition only, same footing as
        /// <see cref="bolter"/>/<see cref="lurker"/>/<see cref="turret"/>: never drawn by
        /// <see cref="MaxWorlds.Enemies.EnemyMix.AreaCadence"/>'s ambient shed cadence (the ticket's own
        /// "appears only where it is authored as garrison"). Every garrisoned Dreadnought must still be
        /// covered by a count here, the same <see cref="MaxWorlds.Arena.MapValidation"/> garrison-vs-
        /// composition rule <see cref="turret"/>'s own doc comment describes.</summary>
        public int dreadnought;

        /// <summary>MV-1224: the tiny phase-hopper — authored-composition only, same footing as
        /// <see cref="bolter"/>/<see cref="sludger"/>/<see cref="charger"/>, drawn by the ambient shed
        /// cadence (it needs no grate coincidence, unlike <see cref="lurker"/>).</summary>
        public int skitter;

        /// <summary>MV-1228: the Breaker — authored-composition only, same footing as
        /// <see cref="dreadnought"/>: never drawn by <see cref="MaxWorlds.Enemies.EnemyMix.AreaCadence"/>'s
        /// ambient shed cadence (a chained enemy has no shed to be released from) — it appears only
        /// where it is authored as garrison. Every garrisoned Breaker must still be covered by a count
        /// here, the same <see cref="MaxWorlds.Arena.MapValidation"/> garrison-vs-composition rule
        /// <see cref="turret"/>'s own doc comment describes.</summary>
        public int breaker;

        /// <summary>MV-1238: the Tractor — authored-composition only, same footing as
        /// <see cref="dreadnought"/>/<see cref="breaker"/>: never drawn by
        /// <see cref="MaxWorlds.Enemies.EnemyMix.AreaCadence"/>'s ambient shed cadence (a stationary
        /// emplacement has no shed to be released from) — it appears only where it is authored as
        /// garrison. Every garrisoned Tractor must still be covered by a count here, the same
        /// <see cref="MaxWorlds.Arena.MapValidation"/> garrison-vs-composition rule <see cref="turret"/>'s
        /// own doc comment describes.</summary>
        public int tractor;

        /// <summary>MV-1244: the Welder — authored-composition only, same footing as
        /// <see cref="dreadnought"/>/<see cref="breaker"/>/<see cref="tractor"/>: never drawn by
        /// <see cref="MaxWorlds.Enemies.EnemyMix.AreaCadence"/>'s ambient shed cadence (it only ever
        /// appears where it is authored as garrison beside a cradle) — EXCEPT that a cradle's own
        /// <see cref="WorldCradle.composition"/> (its own, separate <see cref="WorldComposition"/>
        /// instance) may also author a <c>welder</c> count so the cradle itself occasionally builds one, per
        /// the ticket's own "let cradles in areas 8 onward include welder in their composition". Every
        /// garrisoned Welder must still be covered by a count here, the same
        /// <see cref="MaxWorlds.Arena.MapValidation"/> garrison-vs-composition rule <see cref="turret"/>'s
        /// own doc comment describes.</summary>
        public int welder;

        /// <summary>MV-1279: the Shield Projector — authored-composition only, same footing as
        /// <see cref="dreadnought"/>/<see cref="breaker"/>/<see cref="tractor"/>/<see cref="welder"/>:
        /// never drawn by <see cref="MaxWorlds.Enemies.EnemyMix.AreaCadence"/>'s ambient shed cadence
        /// (the ticket's own "no dial unlocks it") — it appears only where it is authored as garrison.
        /// Every garrisoned Projector must still be covered by a count here, the same
        /// <see cref="MaxWorlds.Arena.MapValidation"/> garrison-vs-composition rule <see cref="turret"/>'s
        /// own doc comment describes.</summary>
        public int projector;

        /// <summary>MV-1280: the Jammer — authored-composition only, same footing as
        /// <see cref="dreadnought"/>/<see cref="breaker"/>/<see cref="tractor"/>/<see cref="welder"/>/
        /// <see cref="projector"/>: never drawn by <see cref="MaxWorlds.Enemies.EnemyMix.AreaCadence"/>'s
        /// ambient shed cadence — it appears only where it is authored as garrison. Every garrisoned
        /// Jammer must still be covered by a count here, the same <see cref="MaxWorlds.Arena.MapValidation"/>
        /// garrison-vs-composition rule <see cref="turret"/>'s own doc comment describes.</summary>
        public int jammer;

        /// <summary>MV-1344: ORBITAL — authored-composition only, same footing as <see cref="jammer"/>.
        /// Every garrisoned Orbital must be covered by a count here (MapValidation's garrison-vs-composition rule).</summary>
        public int orbital;

        /// <summary>MV-1426: ARC STRIKER — authored-composition only, same footing as <see cref="orbital"/>.</summary>
        public int arcstriker;

        /// <summary>True if any kind actually has a count — the real "was this authored" signal.
        /// <c>JsonUtility</c> materialises a non-null <see cref="WorldComposition"/> for every area
        /// once ANY area in the array carries the field, even ones whose JSON omits it entirely (a
        /// documented JsonUtility quirk: nested <c>[Serializable]</c> class fields round-trip through
        /// their own default constructor rather than staying null when absent) — so a plain
        /// null-check would wrongly treat an un-authored area as "authored: 0 robots everywhere".</summary>
        public bool IsAuthored =>
            rusher > 0 || bruiser > 0 || heavy > 0 || brute > 0 || gunner > 0 || launcher > 0 ||
            blinker > 0 || bolter > 0 || lurker > 0 || turret > 0 || sludger > 0 || charger > 0 ||
            dreadnought > 0 || skitter > 0 || breaker > 0 || tractor > 0 || welder > 0 || projector > 0 ||
            jammer > 0 || orbital > 0 || arcstriker > 0;

        /// <summary>MV-1220: explicit opt-in, default false. JsonUtility's 0-means-"not authored"
        /// idiom cannot tell "this area authors zero Rushers on purpose" (world1's a9: authored
        /// <see cref="bolter"/> = 9, every dial-driven field left at its default 0, meaning "pure
        /// Bolters, no Rushers") apart from "this field was never written, let the dial decide" —
        /// both serialise identically. So blending can never be inferred from which fields happen
        /// to be zero; it must be a field an author sets on purpose. Only once this is true does
        /// <see cref="WorldConfig.SolveComposition"/> blend this composition's authored-only kinds
        /// (bolter/lurker/turret/sludger/charger/dreadnought) onto the dial-derived solve instead
        /// of replacing it entirely (MV-365's default, still what every area without this flag
        /// gets) — letting a new authored-only kind be added to an otherwise dial-derived area
        /// without having to also restate every dial-driven kind's current solved count by hand.</summary>
        public bool blendWithDial;

        /// <summary>MV-1235: true only when this composition's counts REPLACE the dial-derived solve
        /// entirely rather than blending onto it — <see cref="IsAuthored"/> and NOT
        /// <see cref="blendWithDial"/>. A <see cref="blendWithDial"/> composition's Rusher/Bruiser/Heavy/
        /// Brute/Gunner/Launcher/Blinker counts come straight off the dial solve (<see cref="BlendOnto"/>
        /// keeps every one of <c>dialSolved</c>'s), so callers deciding whether a count is hand-designed
        /// or dial-derived (e.g. <see cref="RusherCap"/>'s "only ever applies to a dial-derived solve")
        /// must ask this, not plain <see cref="IsAuthored"/> — which was the bug: <see cref="IsAuthored"/>
        /// alone reads a blended area as hand-designed, letting its dial-derived Rushers skip the cap.</summary>
        public bool IsAuthoredExclusive => IsAuthored && !blendWithDial;

        /// <summary>MV-1347: counts one <paramref name="kind"/> into this composition. The single place
        /// every garrison-to-composition tally goes through, so a kind added to
        /// <see cref="MaxWorlds.Enemies.EnemyKind"/> can't be silently dropped by a per-caller switch.
        /// Throws on an unhandled kind so a new enum value fails loudly here.</summary>
        public void Add(MaxWorlds.Enemies.EnemyKind kind)
        {
            switch (kind)
            {
                case MaxWorlds.Enemies.EnemyKind.Rusher: rusher++; break;
                case MaxWorlds.Enemies.EnemyKind.Bruiser: bruiser++; break;
                case MaxWorlds.Enemies.EnemyKind.Heavy: heavy++; break;
                case MaxWorlds.Enemies.EnemyKind.Brute: brute++; break;
                case MaxWorlds.Enemies.EnemyKind.Gunner: gunner++; break;
                case MaxWorlds.Enemies.EnemyKind.Launcher: launcher++; break;
                case MaxWorlds.Enemies.EnemyKind.Blinker: blinker++; break;
                case MaxWorlds.Enemies.EnemyKind.Bolter: bolter++; break;
                case MaxWorlds.Enemies.EnemyKind.Lurker: lurker++; break;
                case MaxWorlds.Enemies.EnemyKind.Turret: turret++; break;
                case MaxWorlds.Enemies.EnemyKind.Sludger: sludger++; break;
                case MaxWorlds.Enemies.EnemyKind.Charger: charger++; break;
                case MaxWorlds.Enemies.EnemyKind.Dreadnought: dreadnought++; break;
                case MaxWorlds.Enemies.EnemyKind.Skitter: skitter++; break;
                case MaxWorlds.Enemies.EnemyKind.Breaker: breaker++; break;
                case MaxWorlds.Enemies.EnemyKind.Tractor: tractor++; break;
                case MaxWorlds.Enemies.EnemyKind.Welder: welder++; break;
                case MaxWorlds.Enemies.EnemyKind.Projector: projector++; break;
                case MaxWorlds.Enemies.EnemyKind.Jammer: jammer++; break;
                case MaxWorlds.Enemies.EnemyKind.Orbital: orbital++; break;
                case MaxWorlds.Enemies.EnemyKind.ArcStriker: arcstriker++; break;
                default: throw new System.ArgumentOutOfRangeException(nameof(kind), kind, "WorldComposition.Add: unhandled EnemyKind");
            }
        }

        public DifficultyEngine.Composition ToEngineComposition() =>
            new DifficultyEngine.Composition(rusher, bruiser, heavy, brute, gunner, launcher, blinker, bolter, lurker, sludger, charger, turret, dreadnought, skitter, breaker, tractor, welder, projector, jammer, orbital, arcstriker);

        /// <summary>MV-1220: carries THIS composition's authored-composition-only counts (bolter/
        /// lurker/turret/sludger/charger/dreadnought) onto <paramref name="dialSolved"/>'s
        /// dial-driven counts, instead of replacing the whole composition the way
        /// <see cref="ToEngineComposition"/> does. Only ever called when <see cref="blendWithDial"/>
        /// is true.</summary>
        public DifficultyEngine.Composition BlendOnto(DifficultyEngine.Composition dialSolved) =>
            new DifficultyEngine.Composition(
                dialSolved.Rusher, dialSolved.Bruiser, dialSolved.Heavy, dialSolved.Brute,
                dialSolved.Gunner, dialSolved.Launcher, dialSolved.Blinker,
                bolter, lurker, sludger, charger, turret, dreadnought, skitter, breaker, tractor, welder, projector, jammer, orbital, arcstriker);

        /// <summary>MV-1234: the inverse of <see cref="ToEngineComposition"/> — a solved
        /// <see cref="DifficultyEngine.Composition"/> (e.g. from <see cref="WorldConfig.SolveComposition"/>'s
        /// own <see cref="blendWithDial"/> branch) back into this shape, needed because
        /// <see cref="MaxWorlds.Enemies.EnemyMix.AreaCadence"/>'s constructor — and so
        /// <see cref="MaxWorlds.Enemies.EnemySpawner.ConfigureAreaComposition"/> — only ever accepts a
        /// <see cref="WorldComposition"/>, never the solver's own type.</summary>
        public static WorldComposition FromEngineComposition(DifficultyEngine.Composition c) =>
            new WorldComposition
            {
                rusher = c.Rusher, bruiser = c.Bruiser, heavy = c.Heavy, brute = c.Brute,
                gunner = c.Gunner, launcher = c.Launcher, blinker = c.Blinker, bolter = c.Bolter,
                lurker = c.Lurker, turret = c.Turret, sludger = c.Sludger, charger = c.Charger,
                dreadnought = c.Dreadnought, skitter = c.Skitter, breaker = c.Breaker, tractor = c.Tractor,
                welder = c.Welder, projector = c.Projector, jammer = c.Jammer, orbital = c.Orbital, arcstriker = c.ArcStriker,
            };
    }

    /// <summary>A world's partial restat/reskin of one <see cref="EnemyKind"/> (MV-701) — e.g. World 2's
    /// Rusher wears this as the "Scrap Rat": same <see cref="EnemyKind"/>, same <see cref="EnemyShape"/>
    /// and collider (never overridable, per the ticket's own "do not re-raise"), different stats and
    /// look. <see cref="kind"/> is the same lowercase key set <see cref="WorldComposition"/>/
    /// <see cref="WorldGarrisonEntry"/> already use. Every OTHER field is optional: 0/empty/zero means
    /// "not authored" (the same idiom <see cref="WorldConfig.wallHeight"/> already uses), so a world
    /// that only wants to rename a kind doesn't have to also repeat its full base stat block. Resolved
    /// onto the base table by <see cref="MaxWorlds.Enemies.EnemyArchetype.For"/>.</summary>
    [Serializable]
    public sealed class WorldEnemyOverride
    {
        public string kind;
        public string displayName;
        public float moveSpeed;

        /// <summary>MV-1475: move speed as a multiple of <see cref="MaxWorlds.Enemies.EnemyArchetype.R"/>
        /// (the speed-tier unit: FAST 1.7, MEDIUM 1.0, SLOW ~0.5), so a world's speeds can't drift
        /// off the tiers. Wins over <see cref="moveSpeed"/> when both are set; 0 = not authored.</summary>
        public float speedR;
        public float maxHealth;
        public float contactDamage;
        public Vector3 bodyScale;
        public string colourRole;
        public string skin;

        /// <summary>MV-715: World 3's Puffer Mine wants a longer telegraph than the base Launcher's
        /// (a clearer "it's about to lob" tell) without restating every other stat — same 0-means-
        /// "not authored" idiom as every other field here.</summary>
        public float telegraphTime;

        /// <summary>MV-1016: stamps this kind as a Splicer — a role, not a new <see cref="EnemyKind"/>
        /// (World 3's gunner, the "MINE URCHIN"). Default false, same "not authored" idiom as every
        /// other field here; resolved onto <see cref="MaxWorlds.Enemies.EnemyArchetype.Splicer"/> by
        /// <see cref="MaxWorlds.Enemies.EnemyArchetype.WithOverride"/>.</summary>
        public bool splicer;

        /// <summary>MV-1429: stamps this kind as a MARKSMAN (City bolter only) — it holds 9-13 m from Max,
        /// shows a 0.6 s red aim line, then fires one bright 50-damage bolt, and wears the tripod rail-gun
        /// body. A role flag, same idiom as <see cref="splicer"/>; default false = today's Bolter exactly.</summary>
        public bool marksman;
    }

    /// <summary>A sludge slow-zone (MV-692) — a rect in AREA-LOCAL metres (like <see cref="WorldArea.origin"/>,
    /// <see cref="x"/>/<see cref="z"/> are the rect's MIN corner, not its centre), authored inside the
    /// area that carries it. Any mover whose feet fall inside it is slowed to
    /// <see cref="WorldDials.sludgeSpeedMultiplier"/> of its normal speed — see <see cref="MapGeometry.SlowZones"/>.</summary>
    [Serializable]
    public sealed class WorldSludge
    {
        public string id;
        public float x;
        public float z;
        public float w;
        public float d;

        /// <summary>MV-1164: an authored override for ONE long crossing plank, replacing the normal
        /// MV-801 auto-spaced crossings along this rect's own run axis (its wider dimension — same
        /// "wider dimension is the run" rule <see cref="MaxWorlds.Rendering.StormdrainKit"/>'s own flow
        /// direction already uses) — for a channel whose automatic placement can't be relied on to land
        /// where a specific piece of level geometry needs it (World 2 a8's cover column blocking the
        /// only route past it). WORLD-space (not area-local like <see cref="x"/>/<see cref="z"/> —
        /// there is no rect corner to be relative to for a single coordinate along an axis), the
        /// crossing's own centre along the run axis. Ignored unless <see cref="crossingLength"/> is
        /// positive.</summary>
        public float crossingAt;

        /// <summary>MV-1164: the override crossing's own length along the run axis, in metres. &lt;= 0
        /// (every sludge rect authored before this field existed) keeps the normal auto-spaced
        /// crossings — see <see cref="crossingAt"/>.</summary>
        public float crossingLength;
    }

    /// <summary>A walkable deck rect (MV-692) — same area-local MIN-corner convention as
    /// <see cref="WorldSludge"/>. <see cref="height"/> is the elevation of its walkable top surface in
    /// metres; 0 (unauthored) falls back to <see cref="WorldDials.deckHeight"/>.</summary>
    [Serializable]
    public sealed class WorldDeck
    {
        public string id;
        public float x;
        public float z;
        public float w;
        public float d;
        public float height;

        /// <summary>MV-852: this deck's non-mouth edges get a solid, collider-bearing parapet (blocks
        /// Max/robots, projectiles pass over) instead of the ordinary collider-free MV-821 edge band.
        /// Defaults false for every deck authored before this field existed.</summary>
        public bool walled;
    }

    /// <summary>A ramp rect joining the floor to an adjacent deck cell (MV-692) — same area-local
    /// MIN-corner convention as <see cref="WorldSludge"/>. Carries no orientation of its own: it must
    /// touch exactly one edge of exactly one authored <see cref="WorldDeck"/> rect, and the loader
    /// derives which way it climbs from that adjacency (<see cref="WorldMapLoader"/>).</summary>
    [Serializable]
    public sealed class WorldRamp
    {
        public string id;
        public float x;
        public float z;
        public float w;
        public float d;
    }

    /// <summary>One authored plasma vent (MV-1240) — a static floor hazard that fires on a timer, a
    /// rect in AREA-LOCAL metres (MIN corner), same convention as <see cref="WorldSludge"/>. The cycle
    /// timing and damage amount are not authored per-instance — they are the one shared rule every vent
    /// in the game follows (<see cref="MaxWorlds.Arena.MapVentDamage"/>) — only where a vent stands and
    /// how big it is are a level author's own call.</summary>
    [Serializable]
    public sealed class WorldVent
    {
        public string id;
        public float x;
        public float z;
        public float w;
        public float d;
    }

    /// <summary>A current lane (MV-1300) — Reef rule CURRENTS, a fixed water-flow rect in AREA-LOCAL
    /// metres (MIN corner), same convention as <see cref="WorldSludge"/>. Anything on the ground inside
    /// it drifts at <see cref="speed"/> m/s toward <see cref="dir"/> — see
    /// <see cref="MapGeometry.CurrentDriftAt"/>. Reused by airlocks (MV-1305) and Anchorhead's whirlpool
    /// (MV-1303) rather than either inventing its own push.</summary>
    [Serializable]
    public sealed class WorldCurrent
    {
        public string id;
        public float x;
        public float z;
        public float w;
        public float d;

        /// <summary>One of "N"/"E"/"S"/"W" — the same cardinal convention <see cref="Wall"/> already
        /// uses. Unrecognised/unauthored falls back to N, the same safe-default idiom
        /// <see cref="MapRuntime.ExitOutwardDir"/>'s own switch already follows.</summary>
        public string dir;

        /// <summary>m/s. Default 2.0 (the ticket's own number) — every current authored before a
        /// different speed is ever needed loads at that pace unchanged.</summary>
        public float speed = 2f;

        /// <summary>Seconds between flips (MV-1307). 0 (default) = never reverses — every current
        /// authored before this ticket loads unchanged. &gt; 0 means the lane runs its authored
        /// <see cref="dir"/> for this many seconds, then the opposite for the same span, repeating — see
        /// <see cref="MapGeometry.CurrentDriftAt"/>.</summary>
        public float reverseEvery;
    }

    /// <summary>A locked deck-cell opening (MV-697) — same area-local MIN-corner convention as
    /// <see cref="WorldSludge"/>, authored on the same <see cref="WorldArea"/> record as the
    /// <see cref="WorldDeck"/> it sits on. Built as an <see cref="AreaGate"/> lying flat at the deck's
    /// height rather than upright in a wall. <see cref="opensWith"/> carries the same
    /// <see cref="GateCondition"/> syntax a wall <see cref="WorldGate"/> does and MV-703's
    /// <see cref="MapValidation"/> rules validate it the same way — but unlike a wall gate, nothing yet
    /// wires a built hatch into <see cref="WorldRunner"/>'s condition-gate lock/unlock loop, so a hatch
    /// still behaves as if it read <c>"primary"</c> at runtime: breakable by sustained primary fire like
    /// an ordinary gate, whatever condition is actually authored here. That runtime wiring is a
    /// follow-up, not this ticket's.</summary>
    [Serializable]
    public sealed class WorldHatch
    {
        public string id;
        public float x;
        public float z;
        public float w;
        public float d;
        public string opensWith = "primary";
    }

    /// <summary>A Replicator's authored position and doubling budget (MV-706) — World 2's factory:
    /// a box that never spawns on its own, but doubles any robot that reaches its hatch. <see cref="x"/>/
    /// <see cref="z"/> are ABSOLUTE world metres (box centre), same convention as <see cref="WorldShed"/>
    /// (MV-1294: corrected — <see cref="WorldMapLoader.TryLoad"/> hands both straight through with no
    /// area-origin offset, unlike a genuinely area-local record such as <see cref="WorldSludge"/>, which
    /// IS resolved against the area's own <see cref="WorldArea.WorldRectOf"/>; this comment previously
    /// said "area-local", which was never true of either). <see cref="capacity"/> is the maximum number
    /// of doublings this one box can ever perform — Lee's exact-count rule: the worst case per area is
    /// the authored composition plus Σ every replicator's capacity, by design, never a dial retuned
    /// live.</summary>
    [Serializable]
    public sealed class WorldReplicator
    {
        public string id;
        public float x;
        public float z;
        public int capacity;

        /// <summary>MV-860: which side of the box is the IN face — the side robots queue and walk in
        /// from ("N"|"S"|"E"|"W"). Default "S" is today's behaviour (unrotated: the hatch on the box's
        /// local -Z face), so every config authored before this field existed loads unchanged. The
        /// twins' OUT face is always the opposite side. Resolved onto the built <see cref="MapEntity"/>
        /// by <see cref="WorldMapLoader"/> (reusing its otherwise-ramp-only <see cref="MapEntity.facing"/>
        /// field) and applied by <see cref="MaxWorlds.Factories.Replicator.SetFacing"/>.</summary>
        public string facing = "S";

        /// <summary>MV-1635: optional authored spot (absolute world x, z) for this replicator's tethered booster. Absent
        /// (JsonUtility default-constructs it at 0,0) = not authored. If ANY replicator in an area authors one, exactly
        /// the replicators that do carry a booster, at that spot.</summary>
        public WorldShedTower boosterSpot;
    }

    /// <summary>One Assembly Cradle (MV-1223/1227 behaviour+look; schema wiring is MV-1232's own —
    /// <see cref="MaxWorlds.Factories.AssemblyCradle"/> existed with no <see cref="WorldConfig"/>
    /// plumbing until this ticket's Hangar Bay needed to author one for real). Same shape as
    /// <see cref="WorldReplicator"/>: a position plus which side the finished robot walks out of
    /// ("N"|"S"|"E"|"W", default "S"), resolved onto the built <see cref="MapEntity"/> via its own
    /// <see cref="MapEntity.facing"/> field.</summary>
    [Serializable]
    public sealed class WorldCradle
    {
        public string id;
        public float x;
        public float z;
        public string facing = "S";

        /// <summary>Which kinds this cradle is allowed to build, and in what ratio — its own
        /// <see cref="MaxWorlds.Enemies.EnemySpawner.ConfigureAreaComposition"/> call, independent of
        /// the area's own <see cref="WorldArea.composition"/> (which only governs the pre-placed
        /// garrison). Null means "not authored" — <see cref="WorldMapLoader"/> falls back to a
        /// single rusher, the Mothership's own Drone, so an unauthored cradle still builds SOMETHING
        /// rather than sitting silently empty.</summary>
        public WorldComposition composition;
    }

    /// <summary>One authored obstacle in an area — shrubbery, a hedge row, a planter (MV-318). Carries
    /// the same fields as <see cref="MapEntity"/>'s cover shape so <see cref="WorldMapLoader"/> can
    /// hand it straight to the engine that already knows how to build, validate and dress cover
    /// (<see cref="MapRuntime.BuildCover"/>, <see cref="MapValidation"/>, <see cref="BackyardDressing"/>'s
    /// hedge case) — an area's shrubbery is nothing new to that pipeline, only a new source feeding it.</summary>
    [Serializable]
    public sealed class WorldCover
    {
        public string id;
        public float x;
        public float z;
        public float width = 1f;
        public float height = 1f;
        public float depth = 1f;
        public string shape = "box";
        public string dressing = "none";

        /// <summary>MV-917: explicit cover behaviour — <c>"solid"</c> (blocks movement, sight and
        /// shots) or <c>"see_through"</c> (blocks movement only). Default <c>"solid"</c> so a config
        /// authored before this field existed loads unchanged. World 2's pipe barriers (<c>|</c>) and
        /// collapsed gratings (<c>X</c>) are the intended see-through cases; that data lands separately
        /// (see <see cref="MapRuntime.BuildCover"/> for why the existing dressing-keyed exemption stays
        /// alongside this field rather than being replaced by it).</summary>
        public string coverKind = "solid";

        /// <summary>MV-1412: a wedge's solid corner (SE | SW | NW | NE); ignored by every other shape.</summary>
        public string corner = "SE";

        /// <summary>MV-1298: this piece's HP — 0 (every piece authored before this field existed)
        /// means indestructible, unchanged. A piece with <c>hp &gt; 0</c> takes damage from shots of
        /// ANY team that it blocks and breaks once its HP reaches zero (<see cref="MaxWorlds.Factories.DestructibleCover"/>).
        /// Placement of any destructible piece is a separate ticket (MV-1302); this field only adds the
        /// capability.</summary>
        public float hp = 0f;

        /// <summary>MV-1320: true if breaking this piece reveals a secret cache (1 Supercell + 4
        /// Parts) behind a single subtle hairline crack, instead of the ordinary cracked-stages look —
        /// Phase 3's "optional things to find". Only meaningful with <see cref="hp"/> &gt; 0;
        /// <see cref="WorldMapLoader"/> logs an error and ignores this flag on an indestructible piece
        /// (hp 0), since a secret that can never be broken makes no sense to author. Default false, so
        /// every piece authored before this field existed is unchanged.</summary>
        public bool secret = false;
    }

    /// <summary>One authored floor-paint/street-furniture decal (MV-1177) — a rect given by its CENTRE
    /// and full size, in ABSOLUTE world metres (unlike <see cref="WorldSludge"/>/<see cref="WorldDeck"/>,
    /// which are area-local MIN-corner rects: a surface has no gameplay collider to resolve against an
    /// area's own origin, so there is no reason to make an author do that arithmetic by hand). Purely
    /// cosmetic — read by <see cref="Arena.CityDressing"/>, never by <see cref="MapValidation"/> or
    /// <see cref="WorldMapLoader"/>'s own entity conversion. <see cref="kind"/> is one of
    /// <c>pavement, kerb, edgeline, centreline, zebra, hatch, bay, pad, manhole, drain, puddle, arrowE,
    /// arrowW, deck</c> — an unrecognised kind logs one warning and is skipped, the same "forward
    /// compatible, never throws" idiom <see cref="EntityKind.Unknown"/> already keeps for entities.</summary>
    [Serializable]
    public sealed class WorldSurface
    {
        public string id;
        public string kind;
        public float x;
        public float z;
        public float w;
        public float d;
    }

    /// <summary>One authored floor decoration in an area (MV-1215) — e.g. the Reef's glow hatch
    /// (<c>kind: "hatch"</c>): walkable, collider-free, purely cosmetic. <see cref="x"/>/<see cref="z"/>
    /// are area-local (the MIN-corner convention <see cref="WorldSludge"/> already uses), <see cref="w"/>/
    /// <see cref="d"/> its footprint. An unrecognised <see cref="kind"/> is simply never matched by
    /// <see cref="ReefAreaKit.BuildDecor"/> — same forward-compatible idiom <see cref="WorldSurface"/>'s
    /// own doc comment already uses.</summary>
    [Serializable]
    public sealed class WorldAreaDecor
    {
        public string kind;
        public float x;
        public float z;
        public float w = 1f;
        public float d = 1f;
    }

    /// <summary>One authored observation-window run along an area's own edge wall (MV-1215) — ocean
    /// ports dressing that wall's run, built by <see cref="Rendering.ReefKit.BuildObservationWindow"/>
    /// and scaled to the world's own <see cref="WorldConfig.wallHeight"/>. <see cref="from"/>/
    /// <see cref="to"/> are fractions (0..1) of the wall's own span, the same convention a
    /// <see cref="WorldGateEndpoint.pos"/> already uses. Decoration only — the wall's own collider and
    /// sight-blocking are unchanged.</summary>
    [Serializable]
    public sealed class WorldAreaWindow
    {
        public string wall;
        public float from;
        public float to = 1f;
    }

    /// <summary>A City substation pylon (MV-1294) — feeds a relay (<see cref="WorldReplicator"/>) or a
    /// boss (<see cref="WorldBoss"/>) in the same area: while any pylon naming that target's id in
    /// <see cref="feeds"/> is still alive, the target cannot be damaged (MV-1304's relay dome, MV-1309's
    /// GRIDLOCK shield). <see cref="x"/>/<see cref="z"/> are ABSOLUTE world metres (mast centre), same
    /// convention as <see cref="WorldReplicator"/> above — not area-local.</summary>
    [Serializable]
    public sealed class WorldPylon
    {
        public string id;
        public float x;
        public float z;

        /// <summary>The id of the device (shed, replicator/relay, cradle) or boss this pylon feeds, in ANY
        /// area of the world (MV-1680; a pylon lives in the area it stands in). Resolved by
        /// <see cref="MaxWorlds.Factories.Pylon.LiveFeedersOf"/> against every registered pylon's own
        /// live <see cref="MaxWorlds.Factories.Pylon.IsAlive"/>.</summary>
        public string feeds;

        /// <summary>MV-1682: guns on the pylon's roof, up to 3 (slot A front-left, B front-right, C rear): spiker, laser or missile. Default none.</summary>
        public string[] guns = System.Array.Empty<string>();

        /// <summary>MV-1685 (City chains): the id of the earlier pylon in this pylon's chain, in any area, feeding any
        /// device. While that pylon stands this one is fully shielded. Empty (default) = not chained.</summary>
        public string after = "";
    }

    /// <summary>An explosive canister (MV-1296) — a player-triggered hazard: shoot it down and its
    /// blast may damage or remove robots too (<see cref="docs/DECISIONS.md"/> §4, "Hazards: world-run
    /// vs player-triggered", Lee 27 Oct 2026), unlike a world-run hazard such as <see cref="WorldSludge"/>.
    /// <see cref="x"/>/<see cref="z"/> are ABSOLUTE world metres (drum centre), same convention as
    /// <see cref="WorldReplicator"/>/<see cref="WorldPylon"/> above — not area-local. No placement is
    /// authored by this ticket; <see cref="WorldArea.canisters"/> defaults empty.</summary>
    [Serializable]
    public sealed class WorldCanister
    {
        public string id;
        public float x;
        public float z;
    }

    /// <summary>A Rocket Crate (MV-1448) — a walk-over pickup worth +10 Shoulder Rack rockets, lit and
    /// collectable only while all 10 fit under the world's <see cref="WorldDefinition.RocketCapacity"/>.
    /// Same shape and absolute-world-metres convention as <see cref="WorldCanister"/>; collected once per
    /// run by id. <see cref="WorldArea.rocketCrates"/> defaults empty; placing them is a data ticket.</summary>
    [Serializable]
    public sealed class WorldRocketCrate
    {
        public string id;
        public float x;
        public float z;
    }

    /// <summary>A Parts Cache (MV-1478) - a sealed pod that holds the area's Parts in a world with
    /// <see cref="WorldDefinition.UsesPartsCaches"/>. Same shape and absolute-world-metres convention as
    /// <see cref="WorldRocketCrate"/>; one per area with a garrison.</summary>
    [Serializable]
    public sealed class WorldPartsCache
    {
        public string id;
        public float x;
        public float z;
    }

    /// <summary>The ZERO POINT plinth (MV-1606) - built only while RIG node e_zp is not owned. Same shape and
    /// absolute-world-metres convention as <see cref="WorldRocketCrate"/>.</summary>
    [Serializable]
    public sealed class WorldZeroPointPlinth
    {
        public string id;
        public float x;
        public float z;
    }

    /// <summary>A Mothership airlock panel (MV-1305) — rule AIRLOCKS (Lee, 27 Oct 2026). Another
    /// PLAYER-triggered hazard, same footing as <see cref="WorldCanister"/>: any player-side hit while
    /// READY blows it, and the resulting pull is explicitly licensed to remove robots too
    /// (<c>docs/DECISIONS.md</c> §4, "Hazards: world-run vs player-triggered"). <see cref="x"/>/
    /// <see cref="z"/> are ABSOLUTE world metres (panel centre), same convention as
    /// <see cref="WorldReplicator"/>/<see cref="WorldPylon"/>/<see cref="WorldCanister"/> above — on an
    /// outer hull wall. No placement is authored by this ticket; <see cref="WorldArea.airlocks"/>
    /// defaults empty (placement is MV-1310's own).</summary>
    [Serializable]
    public sealed class WorldAirlock
    {
        public string id;
        public float x;
        public float z;

        /// <summary>The direction into the room this panel opens toward ("N"|"E"|"S"|"W"), same
        /// cardinal convention <see cref="Wall"/>/<see cref="WorldCurrent.dir"/> already use. Cosmetic
        /// only (which way the built door faces) — the pull/kill radius around
        /// <see cref="MaxWorlds.Factories.AirlockPanel"/> is a plain radial distance, not axis-gated.</summary>
        public string facing = "N";
    }

    /// <summary>A challenge pad (MV-1318) — a player-triggered 3-wave gauntlet: Max standing inside its
    /// ring while READY starts it, three waves beam in around it, and clearing all three rewards a
    /// Supercell (two if Max took no hit). <see cref="x"/>/<see cref="z"/> are ABSOLUTE world metres (ring
    /// centre), same convention as <see cref="WorldPylon"/>/<see cref="WorldCanister"/>/<see cref="WorldAirlock"/>
    /// above — not area-local. One attempt per pad; WON/FAILED is saved used and never re-starts.</summary>
    [Serializable]
    public sealed class WorldChallenge
    {
        public string id;
        public float x;
        public float z;

        /// <summary>MV-1649: the pad is a rectangle <see cref="w"/> (X) by <see cref="d"/> (Z) metres, centred on
        /// <see cref="x"/>/<see cref="z"/>. Absent in the JSON = 3 x 3 m. Under <see cref="MinSide"/> is rejected.</summary>
        public float w = DefaultSide;
        public float d = DefaultSide;

        public const float DefaultSide = 3f;
        public const float MinSide = 1f;
    }

    /// <summary>A repair bay (MV-1319) — a player-triggered, one-shot full heal: Max standing inside its
    /// ring while READY heals him to full HP and tops his Force Field's absorb budget back to its current
    /// cap, then goes dark for good. <see cref="x"/>/<see cref="z"/> are ABSOLUTE world metres (ring
    /// centre), same convention as <see cref="WorldChallenge"/>/<see cref="WorldPylon"/>/<see cref="WorldCanister"/>
    /// above — not area-local. One use per bay; USED is saved and never resets.</summary>
    [Serializable]
    public sealed class WorldRepairBay
    {
        public string id;
        public float x;
        public float z;
    }

    /// <summary>A vault (MV-1321) — a 4-wall greybox enclosure with a gold door, opened by walking Max
    /// into <see cref="MaxWorlds.Factories.Vault"/>'s open radius while he holds the VaultKey its own
    /// area's KEY elite (<see cref="WorldGarrisonEntry.carriesKey"/>) dropped. <see cref="x"/>/
    /// <see cref="z"/> are ABSOLUTE world metres (box centre), same convention as
    /// <see cref="WorldChallenge"/>/<see cref="WorldRepairBay"/> above — not area-local.
    /// <see cref="w"/>/<see cref="d"/> default to 6x6 m; <see cref="door"/> is which side the 2.4 m gold
    /// door sits on ("N"/"E"/"S"/"W", same cardinal convention <see cref="WorldAirlock.facing"/> uses).
    /// Optional; vaults are never required to clear an area or a world (ticket: "no gate or exit may
    /// depend on one").</summary>
    [Serializable]
    public sealed class WorldVault
    {
        public string id;
        public float x;
        public float z;
        public float w = 6f;
        public float d = 6f;
        public string door = "S";
    }

    /// <summary>One area of a world map: a 2D rectangle at an arbitrary origin — NOT constrained to a
    /// shared centre-line the way the old corridor engine's rooms were (MV-267). <see cref="origin"/>
    /// is the rectangle's MIN corner (matches how the design board's <c>world1_config.json</c> is
    /// authored), unlike <see cref="MapZone"/> which is authored by its centre.</summary>
    [Serializable]
    public sealed class WorldArea
    {
        public string id;
        public int index;
        public string name;

        /// <summary>What the area is for — free text, but "entry", "boss" and "exit" are read as
        /// substrings so "boss+exit" (the compost clearing, which is both) says both at once without
        /// a combinable-flags field.</summary>
        public string role = "normal";

        public WorldAreaOrigin origin;
        public WorldAreaSize size;

        // Origination fields (garrison/sheds/threat budget) — parsed since MV-267 so a world config
        // that carries them round-trips without loss; read for real by the origination engine
        // (MV-269): hasShed drives SupplyLineNetwork, garrisonDensity drives Garrison.SeedCount.
        public bool hasShed;
        public string garrisonDensity;

        // World-content fields (MV-270): where a shed area's factory body actually stands. Optional —
        // most areas carry none.
        public float targetThreatBudget;
        public string notes;
        public WorldShed shed;

        /// <summary>Multiple sheds in one area (MV-475) — world 1's level design places up to 7 in a
        /// single area, which the single <see cref="shed"/> field cannot express. Not read directly by
        /// anything; call <see cref="Sheds"/> instead, which resolves this against the legacy
        /// <see cref="shed"/> field so callers never branch on which one a config authored.</summary>
        public WorldShed[] sheds;

        /// <summary>Replicators authored into this area (MV-706) — World 2's factory in place of a
        /// shed. Optional; most areas (and every World 1 area) carry none. Unlike <see cref="Sheds"/>
        /// there is no legacy single-field fallback to resolve — replicators shipped only after the
        /// array form already existed.</summary>
        public WorldReplicator[] replicators = Array.Empty<WorldReplicator>();

        /// <summary>Assembly Cradles authored into this area (MV-1232) — the Mothership's own
        /// build-a-robot machine, the Ship counterpart of a shed/replicator. Optional; most areas
        /// (every one but the Hangar Bay, today) carry none.</summary>
        public WorldCradle[] cradles = Array.Empty<WorldCradle>();

        /// <summary>Substation pylons authored into this area (MV-1294) — the City's own power-feed
        /// structure, feeding a relay or a boss in the same area. Optional; most areas (every one but
        /// the City's relay/boss areas) carry none.</summary>
        public WorldPylon[] pylons = Array.Empty<WorldPylon>();

        /// <summary>Explosive canisters authored into this area (MV-1296). Optional; no config authors
        /// any yet — placement is a separate ticket (MV-1302).</summary>
        public WorldCanister[] canisters = Array.Empty<WorldCanister>();

        /// <summary>Rocket Crates authored into this area (MV-1448). Optional; none authored yet.</summary>
        public WorldRocketCrate[] rocketCrates = Array.Empty<WorldRocketCrate>();

        /// <summary>Parts Caches authored into this area (MV-1478). Optional; only the worlds with
        /// <see cref="WorldDefinition.UsesPartsCaches"/> author any.</summary>
        public WorldPartsCache[] partsCaches = Array.Empty<WorldPartsCache>();

        /// <summary>The ZERO POINT plinth authored into this area (MV-1606). Optional; only Reef area 1 authors one.</summary>
        public WorldZeroPointPlinth[] zeroPointPlinths = Array.Empty<WorldZeroPointPlinth>();

        /// <summary>Airlock panels authored into this area (MV-1305). Optional; no config authors any
        /// yet — placement is a separate ticket (MV-1310).</summary>
        public WorldAirlock[] airlocks = Array.Empty<WorldAirlock>();

        /// <summary>Challenge pads authored into this area (MV-1318). Optional; most areas carry none.</summary>
        public WorldChallenge[] challenges = Array.Empty<WorldChallenge>();

        /// <summary>Repair bays authored into this area (MV-1319). Optional; most areas carry none.</summary>
        public WorldRepairBay[] repairBays = Array.Empty<WorldRepairBay>();

        /// <summary>Vaults authored into this area (MV-1321). Optional; most areas carry none.</summary>
        public WorldVault[] vaults = Array.Empty<WorldVault>();

        public WorldBoss boss;

        /// <summary>Multiple bosses in one area (MV-561) — world 1 v4 puts two in a20 and three in a30,
        /// which the single <see cref="boss"/> field cannot express. Not read directly by anything; call
        /// <see cref="Bosses"/> instead, which resolves this against the legacy <see cref="boss"/> field
        /// so callers never branch on which one a config authored — same shape as <see cref="sheds"/>
        /// vs <see cref="shed"/> (MV-475).</summary>
        public WorldBoss[] bosses;

        /// <summary>Shrubbery/hedge rows authored into this area (MV-318) — obstacles a robot or Max
        /// must go around, not through, but never enough of them to seal a path (the ordinary Cover
        /// invariants in <see cref="MapValidation"/> enforce that, same as they always have). Optional
        /// — most areas carry none until authored.</summary>
        public WorldCover[] cover = Array.Empty<WorldCover>();

        /// <summary>Floor-paint/street-furniture decals authored into this area (MV-1177), absolute
        /// world-space rects — see <see cref="WorldSurface"/>. Optional; most areas (every one but
        /// Market Street, today) carry none.</summary>
        public WorldSurface[] surfaces = Array.Empty<WorldSurface>();

        /// <summary>This area's authored enemy composition (MV-365) — null means "not authored yet,
        /// fall back to the dial-derived budget solve" (<see cref="WorldConfig.SolveComposition"/>).
        /// Most Phase B areas carry one; nothing requires every area to.</summary>
        public WorldComposition composition;

        /// <summary>Authored, exact garrison placements (MV-559) — when non-empty,
        /// <see cref="MaxWorlds.Enemies.Garrison.SeedPositions"/> places these first, in authored order,
        /// each at its authored <c>kind</c>, and only fills any remaining seed slots from the ring.
        /// Optional; most areas carry none and behave exactly as before.</summary>
        public WorldGarrisonEntry[] garrison = Array.Empty<WorldGarrisonEntry>();

        /// <summary>Floor decorations authored into this area (MV-1215) — e.g. the Reef's glow hatch.
        /// Optional; most areas carry none.</summary>
        public WorldAreaDecor[] decor = Array.Empty<WorldAreaDecor>();

        /// <summary>Observation-window runs authored along this area's own edge walls (MV-1215).
        /// Optional; most areas carry none.</summary>
        public WorldAreaWindow[] windows = Array.Empty<WorldAreaWindow>();

        /// <summary>This area's wall-mounted dressing (MV-1215, decided 17 Oct 2026) — <c>"racks"</c>,
        /// <c>"planters"</c> or <c>"pipes"</c>, mounted on the inner face of every one of its own edge
        /// walls (never a window run or a gate opening — see <see cref="ReefAreaKit.BuildWallDressing"/>).
        /// Empty (unauthored, every area today) means none — the same "empty means not authored" idiom
        /// <see cref="WorldConfig.pressureNoun"/> already uses.</summary>
        public string wallDressing = "";

        /// <summary>This area's room-type landmark (MV-1258, Lee's 17 Oct table): one of
        /// <c>"cargo_hold"</c>, <c>"engine_room"</c>, <c>"reactor_bay"</c>, <c>"gallery"</c>,
        /// <c>"pressure_lock"</c> or <c>"crew_hydroponics"</c>, read by <see cref="ReefSetPieces"/> to
        /// build one hero set piece per area so every room type reads as a landmark the player
        /// remembers. Empty (unauthored — The Anchor Chain Well, a15, is the one area Lee's table
        /// leaves out) means none, the same "empty means not authored" idiom <see cref="wallDressing"/>
        /// already uses.</summary>
        public string roomType = "";

        /// <summary>This area's garrison entries for ONE VISIT (MV-711): when an area's own id appears
        /// twice in <see cref="WorldConfig.route"/> at two different levels (The Reef's under/over
        /// bridge pass), each visit seeds only the entries authored at its own <see cref="WorldGarrisonEntry.level"/> —
        /// reusing that field's existing elevation-tier meaning as the visit selector, since the two
        /// coincide by construction (the first pass is the floor, the second is the deck). An area never
        /// revisited simply has every entry at level 0, so calling this with <paramref name="visitLevel"/>
        /// 0 is a no-op identical to reading <see cref="garrison"/> directly.</summary>
        public WorldGarrisonEntry[] GarrisonForVisit(int visitLevel)
        {
            if (garrison == null || garrison.Length == 0) return Array.Empty<WorldGarrisonEntry>();
            return Array.FindAll(garrison, g => g != null && g.level == visitLevel);
        }

        /// <summary>Authored grates (MV-688) a Grate Lurker garrisoned into this area may rise from and
        /// reappear at. Optional — most areas carry none.</summary>
        public WorldGrate[] grates = Array.Empty<WorldGrate>();

        /// <summary>Sludge slow-zones authored into this area (MV-692), area-local rects. Optional —
        /// most areas carry none.</summary>
        public WorldSludge[] sludge = Array.Empty<WorldSludge>();

        /// <summary>Current lanes authored into this area (MV-1300), area-local rects. Optional —
        /// most areas carry none.</summary>
        public WorldCurrent[] currents = Array.Empty<WorldCurrent>();

        /// <summary>Walkable decks authored into this area (MV-692), area-local rects. Optional — most
        /// areas carry none.</summary>
        public WorldDeck[] decks = Array.Empty<WorldDeck>();

        /// <summary>Ramps joining the floor to a deck cell (MV-692), area-local rects. Optional — most
        /// areas carry none.</summary>
        public WorldRamp[] ramps = Array.Empty<WorldRamp>();

        /// <summary>Plasma vents authored into this area (MV-1240), area-local rects. Optional — most
        /// areas carry none.</summary>
        public WorldVent[] vents = Array.Empty<WorldVent>();

        /// <summary>Locked deck-cell openings (MV-697), area-local rects — see <see cref="WorldHatch"/>.
        /// Optional — most areas carry none.</summary>
        public WorldHatch[] hatches = Array.Empty<WorldHatch>();

        /// <summary>Elevation tier (MV-697): 0 is the floor, 1 is a deck. Most areas never author this —
        /// a plain floor room stays 0. An area authored with <see cref="overlays"/> set is always the
        /// deck side of the pair and carries 1.</summary>
        public int level;

        /// <summary>The id of the area THIS one is a vertical overlay of (MV-697) — a second visit to a
        /// footprint World 2 already built once, on the gantries over it (e.g. Junction Hall's floor
        /// area re-entered later, at deck height, as its own area record). An overlay area shares its
        /// target's <see cref="origin"/>/<see cref="size"/> by definition:
        /// <see cref="WorldMapLoader.TryLoad"/> copies them from the target once
        /// <see cref="MapValidation"/> has proven any authored value here agrees, and it builds neither a
        /// second floor/fence nor a second sludge/cover pass for it — only this area's OWN
        /// <see cref="decks"/>/<see cref="ramps"/>/<see cref="hatches"/>/<see cref="garrison"/>/
        /// <see cref="composition"/> and its own gates. Null (the common case) means an ordinary,
        /// independent area.</summary>
        public string overlays;

        /// <summary>A named encounter shape for this area (MV-365) — data only, read by
        /// <see cref="MaxWorlds.Enemies.AreaAccumulationDirector"/> to bias WHERE within the room a
        /// particular kind spawns (composition alone only says how many; some scenarios need
        /// placement too). Currently understood: <c>"centerDenial"</c> — Launcher-kind spawns bias
        /// toward the room's centre instead of the usual far-side-from-door band, so its missile
        /// barrage reads as "denied ground in the middle" rather than another far-wall cluster.
        /// Empty/unrecognised values fall back to ordinary placement.</summary>
        public string scenario = "";

        /// <summary>Corner weapon-fitting tier authored onto every shed in this area (MV-547, shed
        /// roadmap stage 2) — "none"|"spiker"|"laser"|"missile", parsed by
        /// <see cref="ShedFittingKindEnums.Parse"/>. One fitting type per area; mixed types are out of
        /// scope. Default "none" — most areas carry no fittings.</summary>
        public string shedFittings = "none";

        /// <summary>How many of a shed's (up to 4) roof corners actually carry a fitting (MV-547),
        /// clamped 0-4 by <see cref="WorldMapLoader"/>. Meaningless when <see cref="shedFittings"/>
        /// resolves to <see cref="ShedFittingKind.None"/>. Default 4 (every corner) once a tier IS
        /// authored — an area has to explicitly dial this down, not opt in from zero.</summary>
        public int shedFittingCount = 4;

        public float XMin => origin?.x ?? 0f;
        public float XMax => XMin + (size?.w ?? 0f);
        public float ZMin => origin?.z ?? 0f;
        public float ZMax => ZMin + (size?.d ?? 0f);

        public Vector2 CenterXz => new Vector2((XMin + XMax) * 0.5f, (ZMin + ZMax) * 0.5f);
        public Rect Footprint => new Rect(XMin, ZMin, XMax - XMin, ZMax - ZMin);

        /// <summary>This area's sheds, resolved (MV-475): <see cref="sheds"/> when authored, else the
        /// legacy single <see cref="shed"/> wrapped in a one-element array, else none. Gated on
        /// <see cref="hasShed"/> exactly as every call site already gated itself before this
        /// existed — <c>shed</c> alone is not a reliable "was this authored" signal, since JsonUtility
        /// materialises a non-null default for it on every area the moment ANY area in the config's
        /// array authors one (same quirk documented on <see cref="WorldComposition.IsAuthored"/>).
        /// The one place that branches, so no caller has to.</summary>
        public WorldShed[] Sheds()
        {
            if (!hasShed) return Array.Empty<WorldShed>();
            if (sheds != null && sheds.Length > 0) return sheds;
            return shed != null ? new[] { shed } : Array.Empty<WorldShed>();
        }

        /// <summary>The stable, unique entity id for the shed at <paramref name="index"/> of
        /// <paramref name="count"/> total sheds in this area (MV-475): <c>"{id}_shed"</c> when there is
        /// exactly one — so a legacy single-shed config's entity id, and every save/test that names it,
        /// is unchanged — or <c>"{id}_shed{n}"</c> (1-based) when there is more than one. Every caller
        /// that builds or resolves a shed entity (<see cref="WorldMapLoader"/>, <see cref="WorldRunner"/>,
        /// <see cref="MaxWorlds.Enemies.SupplyLineNetwork"/>) uses this same rule so their ids never
        /// disagree.</summary>
        public string ShedId(int index, int count) => count <= 1 ? $"{id}_shed" : $"{id}_shed{index + 1}";

        /// <summary>This area's bosses, resolved (MV-561): <see cref="bosses"/> when authored, else the
        /// legacy single <see cref="boss"/> wrapped in a one-element array, else none. <see cref="boss"/>
        /// is a nested <c>[Serializable]</c> field, so JsonUtility default-constructs it even when the
        /// JSON never authors a "boss" object at all (the same quirk <see cref="WorldComposition.IsAuthored"/>
        /// documents) — an unauthored one reads back as (0,0), not null, so it is only treated as real
        /// once it carries a non-origin position. The one place that branches, so
        /// <see cref="WorldMapLoader"/> doesn't have to.</summary>
        public WorldBoss[] Bosses()
        {
            if (bosses != null && bosses.Length > 0) return bosses;
            return boss != null && (boss.x != 0f || boss.z != 0f) ? new[] { boss } : Array.Empty<WorldBoss>();
        }

        /// <summary>The entity id for the boss at <paramref name="index"/> of <paramref name="count"/>
        /// resolved bosses in this area (MV-561): <paramref name="b"/>'s own authored <see cref="WorldBoss.id"/>
        /// when it has one — so <c>world1_config.json</c>'s "big_bermuda" keeps meaning exactly what it
        /// always has, unchanged — or <c>"{id}_boss"</c> (single) / <c>"{id}_boss{n}"</c> (multiple),
        /// 1-based, when it doesn't. Unlike <see cref="ShedId"/>, a boss's authored id is real content
        /// (a fight needs a name), not an authoring-only reference, so it takes priority over the
        /// fallback rather than being ignored by it.</summary>
        public string BossId(WorldBoss b, int index, int count) =>
            !string.IsNullOrEmpty(b?.id) ? b.id : (count <= 1 ? $"{id}_boss" : $"{id}_boss{index + 1}");

        public bool IsEntryRole => HasRole("entry");
        public bool IsBossRole => HasRole("boss");
        public bool IsExitRole => HasRole("exit");

        /// <summary>A crossing area rather than a fight room (MV-692, e.g. a gantry over a sludge
        /// channel) — <see cref="MapValidation.MinFightRoomWidth"/> is not applied to one.</summary>
        public bool IsBridgeRole => HasRole("bridge");

        private bool HasRole(string token) =>
            role != null && role.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>An area-local <c>{x,z,w,d}</c> rect (MV-692: <see cref="WorldSludge"/>,
        /// <see cref="WorldDeck"/>, <see cref="WorldRamp"/>) resolved to a world-space footprint — same
        /// MIN-corner convention <see cref="origin"/>/<see cref="size"/> already use.</summary>
        public Rect WorldRectOf(float localX, float localZ, float w, float d) =>
            new Rect(XMin + localX, ZMin + localZ, w, d);

        /// <summary>The fixed coordinate a wall sits on — every point on the N/S wall shares a Z, every
        /// point on the E/W wall shares an X.</summary>
        public float WallCoord(Wall wall) => wall switch
        {
            Wall.N => ZMax,
            Wall.S => ZMin,
            Wall.E => XMax,
            Wall.W => XMin,
            _ => 0f,
        };

        /// <summary>The span a wall runs along — X for the N/S walls, Z for the E/W walls. A gate's
        /// <c>pos</c> (0..1) is a fraction of this.</summary>
        public Span WallSpan(Wall wall) =>
            (wall == Wall.N || wall == Wall.S) ? new Span(XMin, XMax) : new Span(ZMin, ZMax);

        /// <summary>True if this wall's line is a constant Z (so the span it runs along is X).</summary>
        public bool WallRunsAlongX(Wall wall) => wall == Wall.N || wall == Wall.S;
    }

    /// <summary>One end of a gate: which area, which of its four walls, and how far along that wall
    /// (0 = the wall's first corner, 1 = its last).</summary>
    [Serializable]
    public sealed class WorldGateEndpoint
    {
        public string area;
        public string wall;
        public float pos;
    }

    /// <summary>A doorway between two areas' walls, placed at a fraction along each rather than forced
    /// onto a shared centre-line (MV-267). <see cref="opensWith"/> parses into a
    /// <see cref="GateCondition"/> (MV-703, validated by <see cref="MapValidation"/>) — Start/Primary/
    /// Sluice gates open by their own HP alone (<see cref="AreaGate"/>); the shed/replicator conditions
    /// hold the gate <see cref="AreaGate.Locked"/> until <see cref="WorldRunner.RefreshGateLocks"/>
    /// resolves them true.</summary>
    [Serializable]
    public sealed class WorldGate
    {
        public string id;
        public WorldGateEndpoint from;
        public WorldGateEndpoint to;
        public float width;
        public string opensWith = "start";
    }

    /// <summary>A world-space support column for a <see cref="WorldBridge"/> (MV-711) — built as ordinary
    /// floor-level cover so it participates in <see cref="MapValidation.Cover"/> exactly like an authored
    /// <see cref="WorldCover"/> box does.</summary>
    [Serializable]
    public sealed class WorldBridgePier
    {
        public float x;
        public float z;
    }

    /// <summary>A deck span between two AREAS rather than within one (MV-711) — World 3's signature: the
    /// route passes under a bridge on its first visit and over it on its second. <see cref="from"/>/
    /// <see cref="to"/> are the same <c>{area, wall, pos}</c> shape a <see cref="WorldGate"/> endpoint
    /// uses, but unlike a gate's two endpoints, a bridge's two walls are NOT required to sit on the same
    /// line — the gap between them (<see cref="WorldArea.WallCoord"/> on one side, the other area's on
    /// the other) is exactly what the bridge spans. <see cref="height"/> is the deck's top elevation
    /// above the floor, metres; 0 (unauthored) falls back to <see cref="WorldDials.deckHeight"/>, same
    /// idiom as <see cref="WorldDeck.height"/>.</summary>
    [Serializable]
    public sealed class WorldBridge
    {
        public string id;
        public WorldGateEndpoint from;
        public WorldGateEndpoint to;
        public float width;
        public float height;
        public WorldBridgePier[] piers = Array.Empty<WorldBridgePier>();

        /// <summary>Resolves this bridge's world-space footprint from <see cref="from"/>/<see cref="to"/>
        /// against <paramref name="cfg"/>'s areas — the same averaged-fraction idiom
        /// <see cref="WorldMapLoader.ResolveDoorPosition"/> uses for a gate, except the two wall
        /// coordinates are left as the gap's own min/max rather than required to coincide. Named failures
        /// throughout so <see cref="MapValidation"/> can report every bridge's problems in one pass rather
        /// than stopping at the first.</summary>
        public bool TryResolveFootprint(WorldConfig cfg, out Rect rect, out string reason)
        {
            rect = default;

            WorldArea fromArea = cfg?.Area(from?.area);
            WorldArea toArea = cfg?.Area(to?.area);

            if (from == null) { reason = $"bridge '{id}' has no 'from' endpoint"; return false; }
            if (to == null) { reason = $"bridge '{id}' has no 'to' endpoint"; return false; }
            if (fromArea == null) { reason = $"bridge '{id}' references area '{from.area}', which does not exist"; return false; }
            if (toArea == null) { reason = $"bridge '{id}' references area '{to.area}', which does not exist"; return false; }

            if (!WallEnums.TryParse(from.wall, out Wall fromWall))
            { reason = $"bridge '{id}' has an unknown from-wall '{from.wall}' — expected N, E, S or W"; return false; }
            if (!WallEnums.TryParse(to.wall, out Wall toWall))
            { reason = $"bridge '{id}' has an unknown to-wall '{to.wall}' — expected N, E, S or W"; return false; }

            if (from.pos < 0f || from.pos > 1f)
            { reason = $"bridge '{id}' does not land on floor — its from-pos {from.pos} is outside [0, 1]"; return false; }
            if (to.pos < 0f || to.pos > 1f)
            { reason = $"bridge '{id}' does not land on floor — its to-pos {to.pos} is outside [0, 1]"; return false; }

            if (toWall != WallEnums.Opposite(fromWall))
            {
                reason = $"bridge '{id}' joins '{fromArea.id}'s {fromWall} wall to '{toArea.id}'s {toWall} wall — " +
                         $"they must be opposite walls ({fromWall}↔{WallEnums.Opposite(fromWall)})";
                return false;
            }

            Span fromSpan = fromArea.WallSpan(fromWall);
            Span toSpan = toArea.WallSpan(toWall);
            float posFrom = fromSpan.Min + Mathf.Clamp01(from.pos) * fromSpan.Length;
            float posTo = toSpan.Min + Mathf.Clamp01(to.pos) * toSpan.Length;
            float along = (posFrom + posTo) * 0.5f;
            float half = width * 0.5f;

            float c1 = fromArea.WallCoord(fromWall);
            float c2 = toArea.WallCoord(toWall);
            float cMin = Mathf.Min(c1, c2), cMax = Mathf.Max(c1, c2);

            rect = fromArea.WallRunsAlongX(fromWall)
                ? new Rect(along - half, cMin, width, cMax - cMin)
                : new Rect(cMin, along - half, cMax - cMin, width);

            reason = null;
            return true;
        }
    }

    /// <summary>One stop on a world's authored route (MV-711) — not the ordered list of AREAS, the
    /// ordered list of VISITS: an id may appear more than once, at a different <see cref="level"/> each
    /// time (The Reef's signature — under a bridge, then over it). Gate conditions and progress counting
    /// must key off the visit's INDEX in this array, not <see cref="area"/> alone, or a second visit
    /// reads as an area already cleared. <see cref="level"/> doubles as the visit selector for
    /// <see cref="WorldArea.GarrisonForVisit"/> — the same field <see cref="WorldGarrisonEntry.level"/>
    /// already carries for elevation tier, since the two meanings coincide by construction: the first
    /// pass is the floor visit, the second is the deck/bridge visit.</summary>
    [Serializable]
    public sealed class WorldRouteVisit
    {
        public string area;
        public int level;
    }

    /// <summary>The <c>band</c> dial — how far the fun ratio R = MPL÷EPL is allowed to swing in Max's
    /// favour (<see cref="up"/>) or against him (<see cref="down"/>), Confluence MVW 34439170 §4/§8.4.
    /// Carried for calibration reference; the band's actual enforcement is
    /// <see cref="MaxWorlds.Enemies.PowerScoring.BandLow"/>/<c>BandHigh</c>, which this ticket does not
    /// derive from these two numbers automatically — that mapping is a playtest-tuning question for
    /// ticket 4/MV-270, not this ticket's engine.</summary>
    [Serializable]
    public sealed class WorldBand
    {
        public float up;
        public float down;
    }

    /// <summary>The <c>toughnessCurve</c> sub-dial (Confluence MVW 34439170 §8.6). Field names match
    /// the locked <c>world1_config.json</c> exactly — not <see cref="MaxWorlds.Enemies.ToughnessCurve"/>'s
    /// own field names — so the config round-trips without loss; <see cref="ToEngineCurve"/> bridges to
    /// the engine's own model. <see cref="toughSubstitutionPct"/> is carried losslessly but not read by
    /// this ticket's engine — <see cref="tankShareEnd"/> is what actually drives
    /// <see cref="MaxWorlds.Enemies.DifficultyEngine.SolveComposition"/> here.</summary>
    [Serializable]
    public sealed class WorldToughnessCurve
    {
        public int heavyFromArea = 5;
        public int bruteFromArea = 8;
        public float toughSubstitutionPct;
        public float tankShareEnd = 0.70f;

        // MV-293's ranged/teleport kinds (MV-310) — same intro-area idiom as heavy/bruteFromArea
        // above, carried losslessly through the JSON round-trip.
        public int gunnerFromArea = 2;
        public int launcherFromArea = 3;
        public int blinkerFromArea = 4;
        public float specialSharePct = 12f;

        /// <summary>Bridges to the engine's own linear-drift model (MV-268). Tank share starts at 0 at
        /// <see cref="heavyFromArea"/> (nothing tanky before then, matching the engine class's own
        /// default) and drifts to <see cref="tankShareEnd"/> by <paramref name="lastArea"/>. Reads the
        /// Settings panel's World-dial overrides (<see cref="DevTuning.WorldHeavyFromArea"/> etc.) the
        /// same <c>Or()</c> idiom as every other live-tunable number in the game.</summary>
        public ToughnessCurve ToEngineCurve(int lastArea) => new ToughnessCurve
        {
            heavyFromArea = Mathf.RoundToInt(DevTuning.Or(DevTuning.WorldHeavyFromArea, heavyFromArea)),
            bruteFromArea = Mathf.RoundToInt(DevTuning.Or(DevTuning.WorldBruteFromArea, bruteFromArea)),
            tankShareAtHeavyIntro = 0f,
            tankShareAtEnd = DevTuning.Or(DevTuning.WorldTankShareEnd, tankShareEnd),
            lastArea = Mathf.Max(1, lastArea),
            gunnerFromArea = gunnerFromArea,
            launcherFromArea = launcherFromArea,
            blinkerFromArea = blinkerFromArea,
            specialSharePct = specialSharePct,
        };
    }

    /// <summary>MV-1678: how long Max's average-build primary takes to kill one of a class. Per class
    /// [ttk at area 1 (s), ttk at the last area (s), cap as a share of one full tank of primary fire], linear between the
    /// two areas. HP = DPS(n) x min(ttk, cap x TankSeconds(n)).</summary>
    [Serializable]
    public sealed class ToughnessTtk
    {
        public float[] small = { 0.8f, 1.0f, 0.07f };
        public float[] medium = { 2.5f, 3.2f, 0.20f };
        public float[] heavy = { 5f, 6.5f, 0.35f };
        public float[] brute = { 8f, 10f, 0.50f };
        public float[] breaker = { 12f, 15f, 0.70f };
        public float[] shed = { 8f, 10f, 0.50f };
        public float[] gun = { 2.5f, 3.2f, 0.20f };
        public float[] pylon = { 5f, 6.5f, 0.35f };   // MV-1682
        public float[] partsCache = { 3f, 4f, 0.25f };

        private static readonly float[] DefaultPylon = { 5f, 6.5f, 0.35f };

        public float[] For(ToughnessClass c)
        {
            switch (c)
            {
                case ToughnessClass.Small: return small;
                case ToughnessClass.Medium: return medium;
                case ToughnessClass.Heavy: return heavy;
                case ToughnessClass.Brute: return brute;
                case ToughnessClass.Breaker: return breaker;
                case ToughnessClass.Shed: return shed;
                case ToughnessClass.Gun: return gun;
                case ToughnessClass.Pylon: return pylon != null && pylon.Length >= 3 ? pylon : DefaultPylon;
                default: return partsCache;
            }
        }
    }

    /// <summary>MV-1683: the device production table - the ONE place device cadence and caps live. Each pair is
    /// { area 1, last area }, linear by area index (see <see cref="At"/>). A world config may override any pair in
    /// its <c>dials.deviceProduction</c>; the field initialisers are the shipped table.</summary>
    [Serializable]
    public sealed class DeviceProduction
    {
        public float[] shedIntervalSeconds = { 5f, 3f };
        public float[] shedAliveCap = { 4f, 6f };
        public float[] replicatorDoublings = { 4f, 6f };
        public float[] relayDoublings = { 6f, 6f };
        public float[] cradleIntervalSeconds = { 4f, 3f };
        public float[] cradleAliveCap = { 6f, 8f };

        /// <summary>Linear by t = (area - 1) / (areaCount - 1), clamped to [0, 1]; t = 0 when areaCount &lt; 2.</summary>
        public static float At(float[] pair, int area, int areaCount)
        {
            if (pair == null || pair.Length == 0) return 0f;
            if (pair.Length == 1) return pair[0];
            float t = areaCount < 2 ? 0f : Mathf.Clamp01((area - 1) / (float)(areaCount - 1));
            return Mathf.Lerp(pair[0], pair[1], t);
        }

        public static int AtInt(float[] pair, int area, int areaCount) => Mathf.RoundToInt(At(pair, area, areaCount));
    }

    public enum ToughnessClass { Small, Medium, Heavy, Brute, Breaker, Shed, Gun, PartsCache, Pylon }

    /// <summary>The ~8 designer dials (Confluence MVW 34439170 §8, MV-269): everything a world tunes
    /// by hand, with per-area budgets/composition/pacing all derived from these by the engine (MV-268)
    /// rather than authored per-area.</summary>
    [Serializable]
    public sealed class WorldDials
    {
        public int areaCount;
        public float baseThreat;
        public float threatGrowth;

        /// <summary>MV-1671: retired - kept only so existing configs still parse. Toughness is now
        /// <see cref="toughnessTtk"/>; nothing reads this.</summary>
        public float threatRampEnd = 1.5f;

        /// <summary>MV-1678: per-class robot/device toughness as seconds-to-kill at Max's average-build primary, capped by a
        /// share of his tank. Editable per world without code (replaces the MV-1671 loadout shares).</summary>
        public ToughnessTtk toughnessTtk = new ToughnessTtk();

        public const string DamageFirstModel = "damageFirst";

        /// <summary>MV-1689: which primary-power curve ROBOT classes (Small..Breaker) are sized to: "evenSpread" (default; every RIG node
        /// at the even-spread level) or "damageFirst" (all banked Parts spent on p_dmg first). Devices and sentinels always use even-spread.</summary>
        public string toughnessPowerModel = "evenSpread";

        /// <summary>MV-1683: device cadence and caps by area (replaces the Invasion clock for devices).</summary>
        public DeviceProduction deviceProduction = new DeviceProduction();

        /// <summary>MV-1661: the ceiling of the separate DAMAGE ramp. Default 1.0 - robot damage only keeps pace
        /// with Max's effective health; dial up if the world proves too easy.</summary>
        public float threatDamageRampEnd = 1.0f;
        public WorldBand band;
        public float[] pacingRhythm = Array.Empty<float>();
        public WorldToughnessCurve toughnessCurve;
        public int powerupCadence;

        /// <summary>Speed a mover is scaled to while its feet are inside a <see cref="WorldSludge"/>
        /// rect (MV-692). 0 in the JSON means "not authored" would read as "sludge stops you dead",
        /// which is never intended — so this carries the design default directly rather than through
        /// <see cref="WorldMapLoader"/>'s usual "0 means fall back" idiom.</summary>
        public float sludgeSpeedMultiplier = 0.6f;

        /// <summary>MV-1685 (Reef): metres/second a pylon standing in a current lane ping-pongs along it. 0 = no drift.</summary>
        public float pylonDriftSpeed = 0f;

        /// <summary>MV-1685 (Mothership): seconds in which every pylon of a device must fall once the first does, or the
        /// fallen ones rebuild. 0 = rule off.</summary>
        public float linkedPylonWindowSeconds = 0f;

        /// <summary>MV-1686: pylons in areas before this carry no guns; from it on, one gun. 0 = gate off.</summary>
        public int pylonGunsFromArea = 0;
        /// <summary>MV-1686: from this area the one pylon gun is a Laser. 0 = off.</summary>
        public int pylonLaserFromArea = 0;
        /// <summary>MV-1686: from this area the one pylon gun is a Missile. 0 = off.</summary>
        public int pylonMissileFromArea = 0;
        /// <summary>MV-1686: a shed in an area before this must not be mobile. 0 = gate off.</summary>
        public int mobileShedsFromArea = 0;
        /// <summary>MV-1686: every shed is fed by exactly this many pylons, in its own (or the adjacent) area. 0 = off.</summary>
        public int pylonsPerShed = 0;

        /// <summary>Elevation, in metres, a <see cref="WorldDeck"/> builds at when it doesn't author its
        /// own <see cref="WorldDeck.height"/> (MV-692).</summary>
        public float deckHeight = 2.5f;

        /// <summary>MV-1278: percent chance (0-100) a robot spawned from this world rolls elite.
        /// 0 (every config authored before this field existed) means never.</summary>
        public float eliteChancePct = 0f;

        /// <summary>MV-1456: optional elite-chance ramp, percent at area 1 / at the last area. Negative
        /// (absent in JSON) means "no ramp" - <see cref="eliteChancePct"/> applies flat. Both must be
        /// authored (>= 0) for the ramp to take effect.</summary>
        public float eliteChanceFromPct = -1f;
        /// <summary>MV-1456: see <see cref="eliteChanceFromPct"/>.</summary>
        public float eliteChanceToPct = -1f;

        /// <summary>MV-1456: the elite chance (0-100) for 1-based <paramref name="areaIndex"/>. With both ramp
        /// dials authored: from + (to - from) x (n - 1) / (areaCount - 1); otherwise the flat
        /// <see cref="eliteChancePct"/>.</summary>
        public float EliteChancePctForArea(int areaIndex)
        {
            if (eliteLateFromArea > 0 && areaIndex >= eliteLateFromArea) return eliteLateChancePct;
            if (eliteChanceFromPct < 0f || eliteChanceToPct < 0f) return eliteChancePct;
            if (areaCount <= 1) return eliteChanceFromPct;
            float t = Mathf.Clamp01((areaIndex - 1) / (float)(areaCount - 1));
            return eliteChanceFromPct + (eliteChanceToPct - eliteChanceFromPct) * t;
        }

        /// <summary>MV-1427: squad/post tactics (wake together, hold for the volley, bodyguard, hold the
        /// post, blink behind). Default false; true only in city_config.json.</summary>
        public bool squadTactics = false;

        /// <summary>MV-1428: every enemy shot in this world is drawn bright (orange/red/blue-white, 0.25 m
        /// core, 1 m trail) and a Launcher in area 10+ fires a 2-missile salvo. Default false; true only in
        /// city_config.json.</summary>
        public bool brightHostileProjectiles = false;

        /// <summary>MV-1433: Bolter, Arc Striker, Gunner, Launcher and Turret never roll the Shielded elite
        /// plate in this world (a ranged robot always faces Max, so the plate is always in the way). Default
        /// false; true only in city_config.json.</summary>
        public bool rangedNeverShielded = false;

        /// <summary>MV-1430: multiplies the damage of every Gunner beam, Launcher missile, Turret glob and
        /// Orbital missile in this world. Default 1 = unchanged; 1.5 in city_config.json. Never touches the
        /// Bolter or the Arc Striker.</summary>
        public float rangedDamageMultiplier = 1f;

        /// <summary>MV-1430: a relay (Replicator) emits only while fewer than this many robots are alive in
        /// its area. 0 (not authored) = no area cap, i.e. today's behaviour exactly; 12 in city_config.json.</summary>
        public int aliveCap = 0;

        /// <summary>MV-1430: multiplies an explosive canister blast's damage to ROBOTS only (Max and Sentinels
        /// unchanged). Default 1 = unchanged; 2 in city_config.json.</summary>
        public float hazardRobotDamageMultiplier = 1f;

        /// <summary>MV-1278: how many LIVE elites one area may hold at once before the roll stops
        /// offering a new one — not a per-world total, a per-area ceiling.</summary>
        public int eliteMaxPerArea = 3;

        /// <summary>MV-1586: optional "late" elite band. When &gt; 0, every area with index &gt;= this uses
        /// <see cref="eliteLateChancePct"/> and <see cref="eliteLateMaxPerArea"/> instead of the flat/ramped
        /// chance and <see cref="eliteMaxPerArea"/>. 0 (absent) = off, every other world unchanged.</summary>
        public int eliteLateFromArea = 0;
        /// <summary>MV-1586: see <see cref="eliteLateFromArea"/>.</summary>
        public float eliteLateChancePct = 0f;
        /// <summary>MV-1586: see <see cref="eliteLateFromArea"/>.</summary>
        public int eliteLateMaxPerArea = 3;

        /// <summary>MV-1586: the live-elite cap for 1-based <paramref name="areaIndex"/> - the late band's
        /// <see cref="eliteLateMaxPerArea"/> inside it, otherwise <see cref="eliteMaxPerArea"/>.</summary>
        public int EliteMaxPerAreaFor(int areaIndex) =>
            eliteLateFromArea > 0 && areaIndex >= eliteLateFromArea ? eliteLateMaxPerArea : eliteMaxPerArea;

        /// <summary>MV-1278: this world's authored affix pool, lowercase keys matching
        /// <see cref="MaxWorlds.Enemies.EliteAffix"/>'s names (<see cref="MaxWorlds.Enemies.EliteAffixes.TryParse"/>).
        /// Filtered to only the IMPLEMENTED ones before a roll ever reads it
        /// (<see cref="MaxWorlds.Enemies.EliteAffixes.IsImplemented"/>) — an elite whose filtered list
        /// is empty is a plain elite, not a refused roll.</summary>
        public string[] eliteAffixes = Array.Empty<string>();

        public PacingRhythm EnginePacing =>
            new PacingRhythm(pacingRhythm != null && pacingRhythm.Length > 0 ? pacingRhythm : new[] { 1f });
    }

    /// <summary>One robot archetype's Threat Value (Confluence MVW 34439170 §4). The JSON's
    /// <c>enemyTypes</c> object is keyed by a fixed, closed set of archetype names matching
    /// <see cref="EnemyKind"/> (small/large/heavy/brute) — <c>JsonUtility</c> has no dictionary support,
    /// but since the set never grows without a new <see cref="EnemyKind"/> to match, four named fields
    /// round-trip it exactly as well as a map would.</summary>
    [Serializable]
    public sealed class WorldEnemyTypeEntry
    {
        public float thv;
    }

    /// <summary>The <c>enemyTypes</c> THV table (Confluence MVW 34439170 §4, MV-269) — a world's own
    /// per-archetype Threat Values, read instead of <see cref="ThreatValues"/>'s flat placeholders once
    /// a world config supplies them.</summary>
    [Serializable]
    public sealed class WorldEnemyTypes
    {
        public WorldEnemyTypeEntry small;
        public WorldEnemyTypeEntry large;
        public WorldEnemyTypeEntry heavy;
        public WorldEnemyTypeEntry brute;

        // MV-293's ranged/teleport kinds (MV-310) — optional in the JSON; a world authored before
        // these existed simply omits them, and Thv() below falls back to the engine's flat
        // ThreatValues placeholder rather than reading a missing 0.
        public WorldEnemyTypeEntry gunner;
        public WorldEnemyTypeEntry launcher;
        public WorldEnemyTypeEntry blinker;

        // MV-539: optional in the JSON, same "a world authored before this existed simply omits it"
        // fallback as gunner/launcher/blinker above.
        public WorldEnemyTypeEntry bolter;

        // MV-688: same optional/fallback footing as bolter above.
        public WorldEnemyTypeEntry lurker;

        // MV-705: same optional/fallback footing as bolter above.
        public WorldEnemyTypeEntry sludger;

        // MV-707: same optional/fallback footing as bolter above.
        public WorldEnemyTypeEntry charger;

        // MV-700: same optional/fallback footing as bolter above — the Pipe Turret (MV-691) had no
        // entry here yet, so an authored "turret" THV silently fell through to small's.
        public WorldEnemyTypeEntry turret;

        // MV-1217: same optional/fallback footing as bolter above.
        public WorldEnemyTypeEntry dreadnought;

        // MV-1224: same optional/fallback footing as bolter above.
        public WorldEnemyTypeEntry skitter;

        // MV-1228: same optional/fallback footing as bolter above.
        public WorldEnemyTypeEntry breaker;

        // MV-1238: same optional/fallback footing as bolter above — without this entry Tractor would
        // fall through the switch below to `small`'s authored THV instead of its own (the exact MV-700
        // defect class breaker/turret/etc. were each added here specifically to avoid).
        public WorldEnemyTypeEntry tractor;

        // MV-1279: same optional/fallback footing as tractor above.
        public WorldEnemyTypeEntry projector;

        // MV-1280: same optional/fallback footing as tractor above.
        public WorldEnemyTypeEntry jammer;

        // MV-1344: same optional/fallback footing as jammer above.
        public WorldEnemyTypeEntry orbital;

        // MV-1426: same optional/fallback footing as orbital above.
        public WorldEnemyTypeEntry arcstriker;

        public float Thv(EnemyKind kind)
        {
            WorldEnemyTypeEntry e = kind switch
            {
                EnemyKind.Bruiser => large,
                EnemyKind.Heavy => heavy,
                EnemyKind.Brute => brute,
                EnemyKind.Gunner => gunner,
                EnemyKind.Launcher => launcher,
                EnemyKind.Blinker => blinker,
                EnemyKind.Bolter => bolter,
                EnemyKind.Lurker => lurker,
                EnemyKind.Sludger => sludger,
                EnemyKind.Charger => charger,
                EnemyKind.Turret => turret,
                EnemyKind.Dreadnought => dreadnought,
                EnemyKind.Skitter => skitter,
                EnemyKind.Breaker => breaker,
                EnemyKind.Tractor => tractor,
                EnemyKind.Projector => projector,
                EnemyKind.Jammer => jammer,
                EnemyKind.Orbital => orbital,
                EnemyKind.ArcStriker => arcstriker,
                _ => small,
            };
            return e != null ? e.thv : ThreatValues.Of(kind);
        }

        /// <summary>Σ THV of a solved area composition, weighted by THIS world's own table rather than
        /// the engine's flat placeholders — what <see cref="WorldConfig.SigmaThreatValue"/> and, through
        /// it, EPL (<see cref="MaxWorlds.Enemies.PowerScoring"/>) actually spend.</summary>
        public float WeightedThv(DifficultyEngine.Composition c) =>
            c.Rusher * Thv(EnemyKind.Rusher) + c.Bruiser * Thv(EnemyKind.Bruiser) +
            c.Heavy * Thv(EnemyKind.Heavy) + c.Brute * Thv(EnemyKind.Brute) +
            c.Gunner * Thv(EnemyKind.Gunner) + c.Launcher * Thv(EnemyKind.Launcher) +
            c.Blinker * Thv(EnemyKind.Blinker) + c.Bolter * Thv(EnemyKind.Bolter) +
            c.Lurker * Thv(EnemyKind.Lurker) + c.Sludger * Thv(EnemyKind.Sludger) +
            c.Charger * Thv(EnemyKind.Charger) + c.Dreadnought * Thv(EnemyKind.Dreadnought) +
            c.Skitter * Thv(EnemyKind.Skitter) + c.Breaker * Thv(EnemyKind.Breaker) +
            c.Projector * Thv(EnemyKind.Projector) + c.Jammer * Thv(EnemyKind.Jammer) + c.Orbital * Thv(EnemyKind.Orbital) + c.ArcStriker * Thv(EnemyKind.ArcStriker);
    }

    /// <summary>A whole world's map, in the 2D-area-placement schema (MV-267, Confluence MVW 34439170
    /// §7-8), plus the 8 designer dials and per-type threat values a world tunes (MV-269, §4/§8). The
    /// schema is <c>MaxVsTheWorlds/world-config@0.6-draft</c> — <c>$schema</c> and <c>revision</c> are
    /// free-text provenance, not read by any engine, so JsonUtility (which cannot bind a field named
    /// <c>$schema</c>) simply ignores the former; <see cref="revision"/> is carried because it IS a
    /// valid identifier.</summary>
    [Serializable]
    public sealed class WorldConfig
    {
        public string world = "Untitled World";
        public string revision;

        /// <summary>MV-1684: true on the five shipped world configs. Makes <see cref="MapValidation.ValidateWorldConfig"/> hold every
        /// pylon that feeds a device to <see cref="PylonPlacementRules"/>. Off by default so a hand-built test world with a pylon
        /// 4 m from its relay (the MV-1294 / MV-1304 / MV-1592 fixtures) still loads.</summary>
        public bool pylonRules;

        /// <summary>MV-741: the fixed word the Invasion Dial shows for the current pressure on THIS
        /// world (e.g. World 2's "FLOOD"), replacing the default three-band INVASION/INFESTATION/
        /// DOMINATION cycle a world that leaves this empty (World 1) still gets. Same "empty means not
        /// authored" idiom as <see cref="wallHeight"/>.</summary>
        public string pressureNoun = "";

        /// <summary>MV-741: the permanent line under the Invasion Dial saying what rising pressure does
        /// on THIS world (e.g. World 2's "THE STORMDRAIN IS FILLING"). Empty falls back to World 1's
        /// default caption, same idiom as <see cref="pressureNoun"/>.</summary>
        public string pressureCaption = "";

        /// <summary>MV-1201: the word the bottom banner uses in place of "REPLICATORS" for a world
        /// whose sources are Replicators (the City's own "RELAYS" — "they're not replicators in this
        /// world", Lee 16 Oct). Empty (every world but the City today) means "REPLICATORS", same "empty
        /// means not authored" idiom as <see cref="pressureNoun"/>.</summary>
        public string replicatorNoun = "";

        /// <summary>Height, in metres, of the arena's walls/fences (MV-277). 0 (the JSON default when
        /// the field is omitted) means "not authored" — <see cref="WorldMapLoader.TryLoad"/> falls back
        /// to <see cref="MapData.DefaultWallHeight"/> rather than building unwalkable zero-height walls.</summary>
        public float wallHeight;

        /// <summary>MV-750: which Backyard-only scenery set (see <see cref="MapData.GardenDressingKit"/>)
        /// this world's rooms get dressed with — <c>"garden"</c> for World 1, empty for every other
        /// world (the "empty means not authored" idiom <see cref="pressureNoun"/> already uses). Carried
        /// straight onto <see cref="MapData.dressingKit"/> by <see cref="WorldMapLoader.TryLoad"/>, which
        /// is what <see cref="MaxWorlds.Arena.BackyardDressing"/>, <see cref="MaxWorlds.Arena.BackyardHomeShed"/>
        /// and <see cref="MaxWorlds.Arena.BackyardBackdrop"/> actually read at runtime — this field only
        /// exists so a world config can author it.</summary>
        public string dressingKit = "";

        /// <summary>MV-1550: optional list of area ids (e.g. "a3") whose FIRST shed (in area play order) carries a
        /// tethered ability Device. When a world authors it, only those sheds carry one and MV-1532's every-other-shed
        /// parity selection is not used; empty (not authored) keeps the parity selection.</summary>
        public string[] deviceAreas = Array.Empty<string>();

        public WorldArea[] areas = Array.Empty<WorldArea>();
        public WorldGate[] gates = Array.Empty<WorldGate>();

        /// <summary>World-level deck spans between areas (MV-711) — see <see cref="WorldBridge"/>.
        /// Authored alongside <see cref="gates"/>, NOT nested inside a <see cref="WorldArea"/>: a bridge
        /// belongs to no single area, it spans the gap between two.</summary>
        public WorldBridge[] bridges = Array.Empty<WorldBridge>();

        /// <summary>The world's ordered sequence of area VISITS (MV-711) — see <see cref="WorldRouteVisit"/>.
        /// Empty for every world authored before this ticket; nothing yet requires it to be non-empty.</summary>
        public WorldRouteVisit[] route = Array.Empty<WorldRouteVisit>();

        public WorldDials dials;
        public WorldEnemyTypes enemyTypes;

        /// <summary>Per-world restat/reskin overrides (MV-701) — see <see cref="WorldEnemyOverride"/>.
        /// Empty for every world that doesn't need one (World 1's whole roster is the base table).</summary>
        public WorldEnemyOverride[] enemyOverrides = Array.Empty<WorldEnemyOverride>();

        /// <summary>This world's override for <paramref name="kind"/>, or null if it authors none —
        /// what <see cref="MaxWorlds.Enemies.EnemyArchetype.For"/> applies over the base table.</summary>
        public WorldEnemyOverride EnemyOverrideFor(EnemyKind kind)
        {
            if (enemyOverrides == null) return null;
            foreach (WorldEnemyOverride ov in enemyOverrides)
            {
                if (ov == null || string.IsNullOrEmpty(ov.kind)) continue;
                if (EnemyKindNames.TryParse(ov.kind, out EnemyKind k) && k == kind) return ov;
            }
            return null;
        }

        public WorldArea Area(string areaId)
        {
            if (areas == null || string.IsNullOrEmpty(areaId)) return null;
            foreach (WorldArea a in areas)
                if (a != null && a.id == areaId) return a;
            return null;
        }

        /// <summary>The combat area at the dials' 1-based <paramref name="index"/> (matches
        /// <c>WorldArea.index</c> for a1..aN — distinct from the entry stub at 0 and the boss room at
        /// N+1, neither of which carry a threat budget).</summary>
        public WorldArea AreaByIndex(int index)
        {
            if (areas == null) return null;
            foreach (WorldArea a in areas)
                if (a != null && a.index == index) return a;
            return null;
        }

        /// <summary>Every authored gate's <c>from.area</c> id whose <c>to.area</c> is
        /// <paramref name="toAreaId"/>, in <see cref="gates"/>' own authored order (MV-1065) — the
        /// real inbound edges of the world's PLAY-order route graph, as opposed to <see cref="AreaByIndex"/>'s
        /// raw INDEX order (which a gantry-deck loop like World 2's a10/a11/a12 visits twice, through
        /// two different gates, so a plain index predecessor is sometimes simply wrong). Deck gates
        /// (<c>opensWith</c> carrying the <c>[DECK]</c> suffix) are ordinary <see cref="WorldGate"/>
        /// entries and are included with no special casing, UNLESS <paramref name="level"/> is given
        /// (MV-1091): then only a gate whose own <see cref="WorldMapLoader.GateLevel"/> matches it
        /// counts — the fix for an in-place-deck area (one area id visited at two elevations, World 2's
        /// a10/a11/a12) where a floor-only retreat and a genuine deck arrival both land on the same area
        /// id and must not be allowed to validate each other's gate.</summary>
        public IEnumerable<string> InboundGateSourceIds(string toAreaId, int? level = null)
        {
            if (gates == null || string.IsNullOrEmpty(toAreaId)) yield break;
            foreach (WorldGate g in gates)
            {
                if (g?.to == null || g.to.area != toAreaId) continue;
                if (level.HasValue && WorldMapLoader.GateLevel(g) != level.Value) continue;
                if (!string.IsNullOrEmpty(g.from?.area)) yield return g.from.area;
            }
        }

        /// <summary>This world's solved enemy composition for combat area <paramref name="areaIndex"/>
        /// (MV-268's budget solver, driven by THIS world's own <see cref="dials"/>) — the single source
        /// both <see cref="MaxWorlds.Enemies.Garrison"/> and <see cref="MaxWorlds.Enemies.PowerScoring"/>
        /// solve against, so garrison seeding and EPL scoring can never quietly disagree about how many
        /// enemies area N has. Zero areas outside <c>[1, dials.areaCount]</c> — there is no budget for
        /// the entry stub, the boss room, or anywhere past the world's own end.</summary>
        public DifficultyEngine.Composition SolveComposition(int areaIndex)
        {
            if (dials == null || areaIndex < 1 || areaIndex > dials.areaCount) return default;

            WorldComposition authored = AreaByIndex(areaIndex)?.composition;

            // MV-365: an authored composition IS the answer for this area — it replaces the
            // dial-derived budget solve below entirely rather than being blended with it, so an
            // authored arena reads exactly as designed instead of as an approximation of a
            // budget. MV-1220: UNLESS it explicitly opts into WorldComposition.blendWithDial, in
            // which case it blends onto the dial solve below instead — see that field's own
            // comment for why this can only ever be an explicit opt-in, never inferred.
            if (authored != null && authored.IsAuthoredExclusive) return authored.ToEngineComposition();

            float baseThreat = DevTuning.Or(DevTuning.WorldBaseThreat, dials.baseThreat);
            float threatGrowth = DevTuning.Or(DevTuning.WorldThreatGrowth, dials.threatGrowth);
            float budget = DifficultyEngine.TargetBudget(areaIndex, baseThreat, threatGrowth, dials.EnginePacing);
            ToughnessCurve toughness = dials.toughnessCurve?.ToEngineCurve(dials.areaCount);
            DifficultyEngine.Composition dialSolved = DifficultyEngine.SolveComposition(areaIndex, budget, toughness);

            if (authored != null && authored.blendWithDial) return authored.BlendOnto(dialSolved);

            return dialSolved;
        }

        /// <summary>Σ THV for combat area <paramref name="areaIndex"/>, weighted by this world's own
        /// <see cref="enemyTypes"/> table — the per-area term EPL sums (Confluence MVW 34439170 §4).</summary>
        public float SigmaThreatValue(int areaIndex) => enemyTypes?.WeightedThv(SolveComposition(areaIndex)) ?? 0f;
    }
}
