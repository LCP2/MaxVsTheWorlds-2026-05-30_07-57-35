using System;
using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Audio;
using MaxWorlds.Bosses;
using MaxWorlds.Core;
using MaxWorlds.Pickups;
using MaxWorlds.Rendering;
using MaxWorlds.Save;
using MaxWorlds.Weapons;

namespace MaxWorlds.Arena
{
    /// <summary>Stable per-world names (MV-1141) that never change when worlds are reordered or a new
    /// one is inserted between two existing ones — unlike a 0-based world index, which shifts the moment
    /// the City lands between World 2 and today's World 3.</summary>
    public static class WorldIds
    {
        public const string Backyard = "backyard";
        public const string Stormdrain = "stormdrain";
        public const string City = "city";
        public const string Reef = "reef";
        public const string Mothership = "mothership";
    }

    /// <summary>Which dressing pass <c>BackyardPath.ApplyWorldMaterials</c> runs for a world's own kit
    /// (MV-1141) — today's three cosmetic passes, named instead of picked by comparing a world index.</summary>
    public enum WorldKit
    {
        Garden,
        Stormdrain,
        Reef,
        City,
        /// <summary>MV-1230: the Mothership's own ship kit — rust/teal split bulkheads, deck plating,
        /// dropships, drop pods, crates, glass cases, a conveyor.</summary>
        Ship,
    }

    /// <summary>Which gate skin a world's own doors wear (MV-1141) — read by both
    /// <c>BackyardPath</c>'s own gate dressing and <c>WorldJoinSequence.ApplyDestinationSkin</c>'s
    /// corridor-arrival door, so the two sites agree by construction rather than by two separately
    /// maintained world checks.</summary>
    public enum WorldGateSkin
    {
        None,
        Stormdrain,
        Reef,
        City,
        /// <summary>MV-1249: the Mothership's own doors — a property-block tint, the same non-destructive
        /// idiom <see cref="MaxWorlds.Arena.AreaGate.ApplyReefSkin"/> uses.</summary>
        Ship,
    }

    /// <summary>How a world's own finale exit works (MV-1143) — <c>Corridor</c>: a door, then a
    /// corridor into the next world (<see cref="WorldDefinition.Entry"/> carries the geometry).
    /// <c>DoorOnly</c>: a door that opens with nothing behind it — the last world's own finale exit,
    /// watched directly by <see cref="MaxWorlds.VFX.WorldFinaleGate"/> instead of handed off to
    /// <see cref="MaxWorlds.Intro.WorldJoinSequence"/>.</summary>
    public enum WorldExitMode
    {
        Corridor,
        DoorOnly,
    }

    /// <summary>Which populated rig state this world's own DEV row button hands the tester (MV-1180)
    /// — read by <see cref="MaxWorlds.UI.HomeScreen.StartDevWorld"/>. <c>FreshRun</c>: a brand-new
    /// profile, nothing owned. <c>PreviousWorldExitRig</c>: the rig a player who just finished the
    /// previous world would carry in — ENERGY/MOVE (and SECONDARY, where
    /// <see cref="WorldDefinition.CarrySecondaryAcrossMorph"/> is true) unlocked and maxed to the
    /// previous world's own caps, SUPPORT left locked. <c>MaxedRig</c>: every category unlocked and
    /// every node on this world's own board raised to its own max — a world exists to test its own
    /// content, not to make the tester grind a rig first.</summary>
    public enum DevStartLoadout
    {
        FreshRun,
        PreviousWorldExitRig,
        MaxedRig,
    }

    /// <summary>Which <c>WorldJoinDressing</c> pass dresses the EXIT side of this world's own corridor
    /// (MV-1143), named for the method it calls — <c>None</c> for a <see cref="WorldExitMode.DoorOnly"/>
    /// row, which has no corridor to dress.</summary>
    public enum ExitCorridorDressingKind
    {
        None,
        Exit,
        ExitReef,
        ExitCity,
        /// <summary>MV-1229: the Reef's own exit -- the drop-pod launch tube into the Mothership.</summary>
        PodLaunch,
    }

    /// <summary>Which <c>WorldJoinDressing</c> pass dresses the arrival shell built when Max arrives IN
    /// this world (MV-1143), named for the method it calls — <c>None</c> for the first world, which
    /// nothing ever arrives into by corridor.</summary>
    public enum ArrivalDressingKind
    {
        None,
        Arrival,
        ArrivalReef,
        ArrivalCity,
        /// <summary>MV-1229: the Mothership's own arrival -- the drop-pod launch tube continued onto
        /// its own stub.</summary>
        ArrivalPodLift,
    }

    /// <summary>A world's Sentinel look (MV-1141) — moved here from <c>Sentinel</c>'s own private
    /// <c>Styles</c> table, which used to be the one other per-world row living outside this catalog.</summary>
    public readonly struct SentinelStyle
    {
        public readonly Color Body;
        public readonly Color Accent;
        public readonly Color Eye;
        public readonly float EmissionFactor;
        public readonly Color BoltColor;
        public readonly float BoltThicknessScale;

        public SentinelStyle(Color body, Color accent, Color eye, float emissionFactor,
            Color boltColor, float boltThicknessScale)
        {
            Body = body;
            Accent = accent;
            Eye = eye;
            EmissionFactor = emissionFactor;
            BoltColor = boltColor;
            BoltThicknessScale = boltThicknessScale;
        }
    }

    /// <summary>Everything that makes a world look, light, dress, arm its sentinels and sound like
    /// itself (MV-1141) — one row per world, in play order, read by every system that used to decide the
    /// same thing from a raw world number compared in place.</summary>
    public sealed class WorldDefinition
    {
        /// <summary>Stable, order-independent name — see <see cref="WorldIds"/>.</summary>
        public string Id;

        /// <summary>The <c>Resources/Worlds/*.json</c> key — see <see cref="WorldLibrary"/>.</summary>
        public string ConfigKey;

        public BiomePalette Palette;
        public BackyardLook Look;

        /// <summary>Whether this world's own skybox should be removed — today true for a sealed
        /// interior (Stormdrain, Reef), false for the Backyard's open sky. Derived from
        /// <see cref="Palette"/> rather than independently authored: <see cref="BackyardLighting"/>
        /// (Rendering) can only ever read <see cref="Palette"/> itself off the active biome, never this
        /// catalog (Arena/Gameplay), so the one place this fact can live without drifting out of sync
        /// is the palette's own data field — see <see cref="BiomePalette.RemovesSkybox"/>. That field
        /// is excluded from <see cref="BiomePalette"/>'s own <c>Equals</c> (see its doc) specifically so
        /// adding it never breaks a pre-existing "unchanged field-for-field" test snapshot.</summary>
        public bool RemovesSkybox => Palette.RemovesSkybox;

        public WorldKit Kit;
        public WorldGateSkin GateSkin;
        public SentinelStyle Style;

        /// <summary>True only for World 1 — see <c>Sentinel.FireBeam</c>.</summary>
        public bool FiresWaterBeam;

        public MusicWorld Music;

        /// <summary>How far a pickup's ground ring alpha is scaled back on this world's own floor — see
        /// <c>PickupArtDirector.ShowRing</c>. 1 = no scaling.</summary>
        public float RingAlphaScale;

        /// <summary>MV-1566: multiplier on the play camera's resting distance for this world. World 1 = 1
        /// (unchanged); Worlds 2-5 sit at <see cref="OuterWorldCameraDistanceScale"/> because their 3 m
        /// walls (and World 2's 2.5 m decks) made the same distance read more zoomed in. Applied by
        /// <c>FixedAngleCameraRig.SetWorld</c>.</summary>
        public float CameraDistanceScale;

        /// <summary>MV-1176: the accent colour a corridor/arrival shell's guide lights point toward when
        /// leading INTO this world — moved here from <c>WorldJoinSequence.GuideLightAccent</c>'s own
        /// literal-index switch, which the City's insertion would otherwise have silently fallen through
        /// on (its default case already resolves to the right tone by luck, not by design).</summary>
        public Color GuideLightAccent;

        /// <summary>MV-1343: whether the play camera renders with HDR on for this world — true only
        /// for the Mothership's own neon look (MV-1273), which is the one world that actually needs
        /// HDR's headroom. HDR doubles colour-buffer bandwidth on a tile GPU (the earlier MV-662
        /// thermal review named it the prime suspect), so every other world renders LDR. Read by
        /// <see cref="MaxWorlds.Rendering.BackyardLighting.ActiveUsesHdr"/> — see
        /// <see cref="BackyardPath.ApplyWorldMaterials"/> for the hand-off, the same "Arena sets, Rendering
        /// reads" split <see cref="WorldDefinition.Look"/> already follows.</summary>
        public bool UsesHdr;

        // --- MV-1142: weapons, RIG board and economy ---

        /// <summary>The <c>Resources</c> path for this world's own RIG board — see
        /// <see cref="MaxWorlds.Weapons.RigBoardLibrary.ForWorld"/>.</summary>
        public string RigBoardResourcePath;

        /// <summary>Which PRIMARY weapon this world's Weapon Core morph grants — see
        /// <see cref="MaxWorlds.Weapons.WeaponSystemState.ApplyWorldLoadout"/>.</summary>
        public WeaponCatalog.PrimaryKind PrimaryWeapon;

        /// <summary>Which SECONDARY weapon this world's Weapon Core morph grants.</summary>
        public SecondaryKind SecondaryWeapon;

        /// <summary>Whether SECONDARY's levels and unlock carry in from the world played before this
        /// one, instead of resetting to a fresh locked tree — true only for a world that keeps the
        /// previous world's SECONDARY ids on its own board (today, the Reef keeps World 2's Shoulder
        /// Rack). See <see cref="MaxWorlds.Weapons.WeaponSystemState.ApplyWeaponCoreMorph"/>.</summary>
        public bool CarrySecondaryAcrossMorph;

        /// <summary>Whether SECONDARY arrives mystery-locked (<c>RigState.ActivateSecondaryMystery</c>)
        /// the moment the Weapon Core morph lands in this world — false wherever
        /// <see cref="CarrySecondaryAcrossMorph"/> is true, since there is nothing left to
        /// mystery-lock.</summary>
        public bool SecondaryMysteryLockedOnMorph;

        /// <summary>Whether this world's PRIMARY arrives with its SPLIT node (<c>p_spr</c>) already
        /// owned at level 1 the instant the Weapon Core morph grants it (MV-1128) — true only for a
        /// world whose PRIMARY is already a multi-beam weapon (today, the Reef's UNDERTOW).</summary>
        public bool PrimarySplitSeeded;

        /// <summary>The cell-cost multiplier applied to this world's own PRIMARY/SECONDARY nodes — see
        /// <see cref="MaxWorlds.Weapons.CellSpend"/>. ENERGY/MOVE/SUPPORT are never scaled by this.</summary>
        public float PrimarySecondaryCostMultiplier;

        /// <summary>MV-1165: this world's own across-the-board cell-cost scale, applied on top of
        /// <see cref="PrimarySecondaryCostMultiplier"/> to every node in every family (including
        /// <c>u_slt</c>'s flat price) — see <see cref="MaxWorlds.Weapons.CellSpend"/>. 1 = no change
        /// from the global ladder; the Stormdrain's row is the only one below 1 (Lee, 11 Oct: World 2's
        /// upgrades read too expensive).</summary>
        public float UpgradeCostScale;

        /// <summary>This world's per-area Parts budget multiplier — see
        /// <see cref="MaxWorlds.Pickups.CellEconomyTuning.WorldPartsMultiplier"/>. A delegate rather
        /// than a plain float because the Reef's row stays live-tunable via the Settings panel's "W3
        /// parts x" knob (<see cref="MaxWorlds.Core.DevTuning.ReefPartsMultiplier"/>) for the life of
        /// the process, not just at <see cref="WorldCatalog.BuildShippedRows"/> time.</summary>
        public Func<float> PartsMultiplier;

        /// <summary>MV-1359: Parts an idle-destroyed Assembly Cradle pays in this world, or 0 for the
        /// shared default (<see cref="MaxWorlds.Factories.AssemblyCradle.PayoutParts"/>). Only the
        /// Mothership overrides it. Resolve through <see cref="MaxWorlds.Factories.AssemblyCradle.PayoutPartsFor"/>.</summary>
        public int CradlePayoutParts;

        /// <summary>A Supercell is granted every this-many areas in this world — 1 means every area.
        /// See <see cref="MaxWorlds.Pickups.PickupDirector"/>'s own Supercell rule.</summary>
        public int SupercellCadenceAreas;

        /// <summary>Whether the Rack Module pickup drops in this world — see
        /// <see cref="MaxWorlds.Pickups.PickupDirector"/>'s own Rack Module rule.</summary>
        public bool RackModuleDropsHere;

        /// <summary>Seconds between Big Bermuda's brood volleys in this world (MV-1155), read by
        /// <see cref="MaxWorlds.Bosses.BroodVolley"/> ahead of <see cref="MaxWorlds.Bosses.BossTuning.VolleyInterval"/>,
        /// which stays as the default every other row uses. World 1 only slows to 4.5s (Lee, 10 Oct:
        /// "producing robots too quickly") — World 2/World 3's Big Bermuda fights are untouched.</summary>
        public float BossVolleyIntervalSeconds;

        // --- MV-1143: exit, corridor and arrival ---

        /// <summary>How this world's own finale exit works — see <see cref="WorldExitMode"/>.</summary>
        public WorldExitMode ExitMode;

        /// <summary>Which wall this world's own finale door cuts — read by
        /// <see cref="WorldTransitions.ApplyExitDoorway"/> for either <see cref="ExitMode"/>.</summary>
        public Wall ExitWall;

        /// <summary>Where along <see cref="ExitWall"/> the door sits (0..1) — read by
        /// <see cref="WorldTransitions.ApplyExitDoorway"/> for either <see cref="ExitMode"/>.</summary>
        public float ExitDoorPos;

        /// <summary>The corridor and arrival geometry this world's exit carries — set only for
        /// <see cref="WorldExitMode.Corridor"/>; null for <see cref="WorldExitMode.DoorOnly"/>, which has
        /// no corridor to walk.</summary>
        public WorldTransitionEntry Entry;

        /// <summary>Which corridor dressing pass runs on the EXIT side when Max leaves this world — see
        /// <see cref="ExitCorridorDressingKind"/>.</summary>
        public ExitCorridorDressingKind ExitDressing;

        /// <summary>Which arrival dressing pass runs when Max ARRIVES in this world — see
        /// <see cref="ArrivalDressingKind"/>.</summary>
        public ArrivalDressingKind ArrivalDressing;

        /// <summary>Whether the legacy <c>BackyardExitGate</c> decoration runs in this world — true only
        /// for the Backyard; every other world's own finale door (MV-956/964) is the real exit.</summary>
        public bool RunsLegacyExitGate;

        /// <summary>Which populated rig state this world's own DEV row button hands the tester — see
        /// <see cref="DevStartLoadout"/>.</summary>
        public DevStartLoadout DevStart;

        // --- MV-1185: DEV-start wallet floor ---

        /// <summary>The Parts (<see cref="MaxWorlds.Pickups.PickupWallet.PowerCells"/>) floor a DEV
        /// world start raises the bank to, if it's lower — never reduces an existing higher balance.
        /// An authored, per-world estimate of "what a typical player would be carrying" (no telemetry
        /// yet), retunable by Lee. See <see cref="WorldCatalog.ApplyDevStartFloor"/>.</summary>
        public int DevStartParts;

        /// <summary>The Power Cells (<see cref="MaxWorlds.Pickups.PickupWallet.PowerCellsSecondary"/>)
        /// floor a DEV world start raises the bank to, if it's lower. Same "never reduces" rule as
        /// <see cref="DevStartParts"/>.</summary>
        public int DevStartCells;

        /// <summary>MV-1448: the most Shoulder Rack rockets (<see cref="MaxWorlds.Pickups.PickupWallet.PowerCellsSecondary"/>)
        /// the rack holds in this world — no source can raise the count above it. Also the top of the
        /// world-start band, whose bottom is <see cref="DevStartCells"/> (the field keeps its name: since
        /// MV-1448 it is the floor of EVERY world start, not just a DEV one).</summary>
        public int RocketCapacity;

        /// <summary>MV-1671: how many rockets a FULL rack counts as in the retired MV-1671 full-loadout damage
        /// (the toughness model). MV-1491 removed the in-game hold limit (<see cref="RocketCapacity"/> is 0 everywhere), so the model
        /// keeps the MV-1448 rack sizes (10/20/30/40/40) as its own constant; it never limits what Max can carry.</summary>
        public int RocketRackModelSize;

        /// <summary>MV-1455: Parts one large kill drops in this world, a flat rate through the same
        /// fractional accumulator the per-area budget uses (so 1.4 averages 1.4). 0 (the default) = this
        /// world keeps today's per-area budget (<see cref="MaxWorlds.Pickups.CellEconomyTuning.CellsForArea"/> x
        /// <see cref="PartsMultiplier"/>, spread over the area's solved large count). Only the City sets it.
        /// Calibrated with <see cref="MaxWorlds.Pickups.WorldEconomyModel"/>.</summary>
        public float PartsPerLargeKill;

        /// <summary>MV-1455: Shoulder Rack rockets one large kill drops in this world (same fractional
        /// accumulator, same <see cref="RocketCapacity"/> cap). Negative (the default, -1) = today's rule:
        /// 1 rocket per Part dropped (<see cref="MaxWorlds.Pickups.CellEconomyTuning.DefaultPowerCellDropRatio"/>),
        /// so every world but the City reproduces its current behaviour exactly.</summary>
        public float RocketsPerLargeKill = -1f;

        /// <summary>MV-1690: the share of a large kill's Parts-linked secondary ammo this world drops (MV-1677 set 1/3 for
        /// every world; Lee found World 1 starved). Defaults to <see cref="MaxWorlds.Pickups.CellEconomyTuning.SecondaryKillDropShare"/>;
        /// only World 1 raises it. Does not apply to a world's flat <see cref="RocketsPerLargeKill"/> branch's authored value
        /// beyond the same multiply, so City and Reef (default share) are unchanged.</summary>
        public float SecondaryKillDropShare = MaxWorlds.Pickups.CellEconomyTuning.SecondaryKillDropShare;

        /// <summary>MV-1690: secondary ammo (Power Cell secondary) one SMALL kill adds to a deterministic accumulator in this
        /// world (0.2 = one per five small kills). 0 (the default) = small kills drop nothing, as before. Only World 1 sets it.</summary>
        public float SmallKillSecondaryAmmo;

        /// <summary>MV-1478 (Lee, 27 Nov: "after World 2, Parts should have locations"): true = robots in this world
        /// drop NO Parts; each area's Parts sit in a sealed Parts Cache (<see cref="MaxWorlds.Factories.PartsCache"/>)
        /// that opens once the area's own robots are dead. Worlds 3-5 only. Read through this flag, never a world number.</summary>
        public bool UsesPartsCaches;

        /// <summary>MV-1478: a Parts Cache's HP in this world - the ONE tuning constant per world. Authored so about 2.5 s of
        /// sustained fire from the world's typical primary at mid-world POWER (roughly 70-90 damage a second) opens it.</summary>
        public float PartsCacheHealth;

        /// <summary>MV-1585: how many machines carry a tethered booster, per area band. Null (every world but the Stormdrain)
        /// = every machine carries one (MV-1573). See <see cref="BoosterThinning"/>.</summary>
        public BoosterThinning BoosterThinning;

        /// <summary>MV-1587: this world's own per-area kill budget (Parts a full clear of 1-based area n pays), as a curve.
        /// When set, kills in an area stop paying once that budget is paid (replicator twins included) and
        /// <see cref="MaxWorlds.Pickups.WorldEconomyModel"/> books exactly this per area. Null (every world but the
        /// Stormdrain) = the legacy uncapped <c>CellsForArea x PartsMultiplier</c> roll.</summary>
        public Func<int, float> KillBudget;
    }

    /// <summary>MV-1585: World-level booster placement data. Within each band of areas, of every <c>Of</c> machines in the band (play
    /// order across the whole band, MV-1634) the first <c>Keep</c> carry a booster; no area carries more than <see cref="MaxPerArea"/> (0 = no cap).</summary>
    public sealed class BoosterThinning
    {
        public struct Band
        {
            public int FirstArea, LastArea, Keep, Of;
            public Band(int firstArea, int lastArea, int keep, int of) { FirstArea = firstArea; LastArea = lastArea; Keep = keep; Of = of; }
        }

        public Band[] Bands = System.Array.Empty<Band>();
        public int MaxPerArea;

        /// <summary>MV-1634: the band index <paramref name="area"/> falls in, or -1 (no band = every machine carries one).</summary>
        public int BandIndexOf(int area)
        {
            for (int i = 0; i < Bands.Length; i++)
                if (area >= Bands[i].FirstArea && area <= Bands[i].LastArea) return i;
            return -1;
        }

        /// <summary>Whether the machine at 0-based play-order <paramref name="ordinalInBand"/> counted across the WHOLE band
        /// (MV-1634: not within one area) carries a booster (before the <see cref="MaxPerArea"/> cap).</summary>
        public bool Carries(int area, int ordinalInBand)
        {
            int bi = BandIndexOf(area);
            if (bi < 0) return true;
            Band b = Bands[bi];
            return b.Of <= 0 || (ordinalInBand % b.Of) < b.Keep;
        }
    }

    /// <summary>The one table of worlds (MV-1141) — introduced so a fourth world (the City) can be
    /// inserted between today's World 2 and World 3 without silently inheriting the Reef's palette, kit,
    /// sentinels and music the way a raw <c>worldIndex &gt;= 2</c> comparison used to hand it.</summary>
    public static class WorldCatalog
    {
        // --- Sentinel style tones, moved here from Sentinel.cs's own private table (MV-1141) ---

        /// <summary>MV-580: the primary's own blue.</summary>
        private static readonly Color BodyColor = new Color(0.35f, 0.55f, 0.75f);

        /// <summary>MV-1004: World 2 ("Lee: make them red / dark red").</summary>
        private static readonly Color BodyColorWorld2 = new Color(0.847f, 0.149f, 0.110f);

        /// <summary>MV-580: a lighter, cooler tint of <see cref="BodyColor"/>.</summary>
        private static readonly Color BodyAccent = new Color(0.62f, 0.78f, 0.90f);

        /// <summary>MV-1004/MV-1024: World 2's own Accent slot, brightened to #FF5A43.</summary>
        private static readonly Color BodyAccentWorld2 = new Color(1.000f, 0.353f, 0.263f);

        /// <summary>MV-580/MV-806: matches <see cref="SentinelBolt.BoltColor"/> — the eye moves with
        /// whatever the turret actually fires.</summary>
        private static readonly Color EyeColor = SentinelBolt.BoltColor;

        /// <summary>MV-1004: a pale gold lens — a red eye disappears on World 2's own red body.</summary>
        private static readonly Color EyeColorWorld2 = new Color(1.0f, 0.86f, 0.62f);

        /// <summary>MV-1069: World 3's own body/accent/bolt. Hex #1FA84A/#6DFF8A/#4DFF6A.</summary>
        private static readonly Color BodyColorReef = new Color(0.1216f, 0.6588f, 0.2902f);
        private static readonly Color BodyAccentReef = new Color(0.4275f, 1.0f, 0.5412f);
        private static readonly Color BoltColorReef = new Color(0.3020f, 1.0f, 0.4157f);

        /// <summary>MV-1069: pale gold again — a green eye vanishes on World 3's own green body. Hex
        /// #FFDB9E.</summary>
        private static readonly Color EyeColorReef = new Color(1.0f, 0.8588f, 0.6196f);

        /// <summary>MV-782: how far a pickup's ground ring alpha is scaled back on the Stormdrain's dark
        /// floor, moved here from <c>PickupArtDirector</c>'s own constant.</summary>
        private const float StormdrainRingAlphaScale = 0.45f;

        /// <summary>MV-1566 (Lee, 2026-12-08): Worlds 2-5 zoom out to 107% of World 1's camera distance.</summary>
        public const float OuterWorldCameraDistanceScale = 1.07f;

        /// <summary>MV-767: World 2+'s own PRIMARY/SECONDARY cell-cost multiplier, moved here from
        /// <c>CellSpend</c>'s own private constant (MV-1142) — both the Stormdrain's and the Reef's row
        /// price the same 2.5x.</summary>
        private const float PrimarySecondaryCostMultiplierWorld2Plus = 2.5f;

        /// <summary>MV-1165 (Lee, 11 Oct 2026, "the cost of all upgrades is too high. Just notch it down
        /// by 10 or 15%"): 13%, the middle of his range, applied as a 0.87x scale on every Stormdrain
        /// RIG price.</summary>
        private const float UpgradeCostScaleWorld2 = 0.87f;

        /// <summary>MV-1225: the Mothership's own Sentinel body — white, hex #FFF4E0 (Lee, 17 Oct 2026).
        /// Reused for <see cref="SentinelStyle.Accent"/> too — neither was given a separate tone.</summary>
        private static readonly Color BodyColorMothership = new Color(1f, 0.9569f, 0.8784f);

        /// <summary>MV-1225: the Mothership's own Sentinel bolt/eye — gold, hex #F3D27A (Lee, 17 Oct
        /// 2026). Reused for <see cref="SentinelStyle.Eye"/> too, same "the eye moves with whatever the
        /// turret actually fires" rule <see cref="EyeColor"/>'s own doc comment already follows.</summary>
        private static readonly Color BoltColorMothership = new Color(0.9529f, 0.8235f, 0.4784f);

        private static IReadOnlyList<WorldDefinition> s_rows = BuildShippedRows();

        /// <summary>How many worlds exist.</summary>
        public static int Count => s_rows.Count;

        /// <summary>The row for a 0-based world index. Clamped into range: below 0 gives the first row
        /// (every one of today's own expressions already does this with -1), past the end gives the
        /// last row (today a few of those same expressions instead fell back to the Reef/row-0 — see
        /// MV-1141's "Do not re-raise" — accepted, since no shipped path asks for an index past the
        /// end).</summary>
        public static WorldDefinition Get(int worldIndex)
        {
            int clamped = Mathf.Clamp(worldIndex, 0, s_rows.Count - 1);
            return s_rows[clamped];
        }

        /// <summary>Whether a resolved world index's own row fires the water beam (MV-1141/MV-914) —
        /// false for a negative index, which means "no <c>BackyardPath</c> resolved" (a bare EditMode
        /// fixture), not "World 1". <see cref="Get"/>'s own -1-clamps-to-row-0 rule exists for every
        /// OTHER field (palette/look/style all need a sane fallback for that fixture case), but must
        /// not silently turn "no world resolved" into World 1's water beam — the one pre-MV-1141
        /// behaviour <see cref="Sentinel.FireBeam"/> relied on an actual <c>worldIndex == 0</c> for.
        /// Lives here, not as a literal comparison at the call site, so AC2's own grep guard (no
        /// <c>worldIndex &gt;= 0</c>/<c>== 0</c> comparison left in <c>Sentinel.cs</c>) still holds.</summary>
        public static bool FiresWaterBeamAt(int worldIndex) => worldIndex >= 0 && Get(worldIndex).FiresWaterBeam;

        /// <summary>Whether a resolved world index's own row runs the legacy <c>BackyardExitGate</c>
        /// decoration (MV-1143/MV-1045) — false for a negative index ("no <c>BackyardPath</c> resolved"),
        /// the same "no world resolved never defaults to World 1" rule <see cref="FiresWaterBeamAt"/>
        /// already follows.</summary>
        public static bool RunsLegacyExitGateAt(int worldIndex) => worldIndex >= 0 && Get(worldIndex).RunsLegacyExitGate;

        /// <summary>The row index for a stable <see cref="WorldIds"/> name, or -1 if there is no such
        /// world.</summary>
        public static int IndexOf(string id)
        {
            for (int i = 0; i < s_rows.Count; i++)
            {
                if (s_rows[i].Id == id) return i;
            }
            return -1;
        }

        /// <summary>MV-1287: the first row whose own <see cref="WorldDefinition.PrimaryWeapon"/> is
        /// <paramref name="primary"/> — a weapon's "home" board, the one <see cref="MaxWorlds.Weapons.RigBoard.UseLoadout"/>
        /// pulls that weapon's PRIMARY nodes from regardless of which world is actually equipping it.
        /// Falls back to row 0 if no row lists it (never happens for a real <c>PrimaryKind</c>, every one
        /// of which has exactly one home row today).</summary>
        public static int HomeWorldIndexForPrimary(WeaponCatalog.PrimaryKind primary)
        {
            for (int i = 0; i < s_rows.Count; i++)
                if (s_rows[i].PrimaryWeapon == primary) return i;
            return 0;
        }

        /// <summary>MV-1287: the first row whose own <see cref="WorldDefinition.SecondaryWeapon"/> is
        /// <paramref name="secondary"/> — same "home board" role <see cref="HomeWorldIndexForPrimary"/>
        /// plays for a PRIMARY, for a SECONDARY's own nodes instead. The Shoulder Rack's home is the
        /// Stormdrain (the first row to grant it) even though the City and the Reef carry it on too —
        /// their own copies are byte-for-byte the same ids/levels by design (see each board JSON's own
        /// <c>$comment</c>), so pulling from the home row is never a loss.</summary>
        public static int HomeWorldIndexForSecondary(SecondaryKind secondary)
        {
            for (int i = 0; i < s_rows.Count; i++)
                if (s_rows[i].SecondaryWeapon == secondary) return i;
            return 0;
        }

        /// <summary>MV-1289: every PRIMARY a slot owns once it has reached <paramref name="furthestWorldIndex"/>
        /// — the native <see cref="WorldDefinition.PrimaryWeapon"/> of every world from 0 through that
        /// index inclusive (the Weapon Core taken at the end of world N-1 is what grants world N's, so by
        /// the time a slot has reached world N it already owns N's own primary too). Derived from this
        /// catalog's own rows, never a hard-coded list — the LOADOUT screen (MV-1290) reads this to decide
        /// what a slot can pick between.
        ///
        /// MV-1291: once the device-wide <see cref="SaveSystem.AllWeaponsUnlocked"/> flag is set,
        /// <paramref name="furthestWorldIndex"/> is ignored and every row's PRIMARY is owned — including
        /// World 1 of a brand-new or just-RESET slot, since the flag outranks a slot's own progress.</summary>
        public static IEnumerable<WeaponCatalog.PrimaryKind> OwnedPrimariesThroughWorld(int furthestWorldIndex)
        {
            int clamped = SaveSystem.AllWeaponsUnlocked ? s_rows.Count - 1 : Mathf.Clamp(furthestWorldIndex, 0, s_rows.Count - 1);
            for (int i = 0; i <= clamped; i++) yield return s_rows[i].PrimaryWeapon;
        }

        /// <summary>MV-1289: the SECONDARY twin of <see cref="OwnedPrimariesThroughWorld"/>. MV-1291: same
        /// <see cref="SaveSystem.AllWeaponsUnlocked"/> override.</summary>
        public static IEnumerable<SecondaryKind> OwnedSecondariesThroughWorld(int furthestWorldIndex)
        {
            int clamped = SaveSystem.AllWeaponsUnlocked ? s_rows.Count - 1 : Mathf.Clamp(furthestWorldIndex, 0, s_rows.Count - 1);
            for (int i = 0; i <= clamped; i++) yield return s_rows[i].SecondaryWeapon;
        }

        /// <summary>The row whose palette matches whatever <see cref="MaterialLibrary.Palette"/> is
        /// currently active, falling back to the first row when nothing matches — the same "no match =
        /// World 1" default the deleted <c>BackyardLighting.WorldIndexFromPalette</c> used. For callers
        /// (Max's own rig, a missile, a shed turret) that have only the active palette to go on, never a
        /// world index.</summary>
        public static WorldDefinition ForActivePalette()
        {
            for (int i = 0; i < s_rows.Count; i++)
            {
                if (MaterialLibrary.Palette.Equals(s_rows[i].Palette)) return s_rows[i];
            }
            return s_rows[0];
        }

        /// <summary>Problems with the current rows: an empty/duplicate <see cref="WorldDefinition.Id"/>,
        /// an empty <see cref="WorldDefinition.ConfigKey"/> or one that does not load, or a
        /// struct-valued field left at its type's default (never a legitimate authored value for
        /// <see cref="WorldDefinition.Palette"/>/<see cref="WorldDefinition.Look"/>/
        /// <see cref="WorldDefinition.Style"/>/<see cref="WorldDefinition.RingAlphaScale"/>). Later
        /// tickets add their own fields' checks here.</summary>
        public static List<string> Validate()
        {
            var problems = new List<string>();
            var seenIds = new HashSet<string>();

            for (int i = 0; i < s_rows.Count; i++)
            {
                WorldDefinition row = s_rows[i];

                if (string.IsNullOrEmpty(row.Id)) problems.Add($"row {i}: empty Id");
                else if (!seenIds.Add(row.Id)) problems.Add($"row {i}: duplicate Id '{row.Id}'");

                if (string.IsNullOrEmpty(row.ConfigKey)) problems.Add($"row {i}: empty ConfigKey");
                else if (WorldLibrary.Load(row.ConfigKey) == null)
                    problems.Add($"row {i} ('{row.Id}'): ConfigKey '{row.ConfigKey}' did not load");

                if (row.Palette.Equals(default(BiomePalette))) problems.Add($"row {i} ('{row.Id}'): Palette not set");
                if (row.Look.Equals(default(BackyardLook))) problems.Add($"row {i} ('{row.Id}'): Look not set");
                if (row.Style.Equals(default(SentinelStyle))) problems.Add($"row {i} ('{row.Id}'): Style not set");
                if (row.RingAlphaScale <= 0f) problems.Add($"row {i} ('{row.Id}'): RingAlphaScale not set");

                // MV-1168
                if (row.UpgradeCostScale <= 0f) problems.Add($"row {i} ('{row.Id}'): UpgradeCostScale not set");
                if (row.PrimarySecondaryCostMultiplier <= 0f) problems.Add($"row {i} ('{row.Id}'): PrimarySecondaryCostMultiplier not set");

                // MV-1155
                if (row.BossVolleyIntervalSeconds <= 0f)
                    problems.Add($"row {i} ('{row.Id}'): BossVolleyIntervalSeconds not set");

                // MV-1142
                if (string.IsNullOrEmpty(row.RigBoardResourcePath))
                    problems.Add($"row {i} ('{row.Id}'): RigBoardResourcePath empty");
                else if (Resources.Load<TextAsset>(row.RigBoardResourcePath) == null)
                    problems.Add($"row {i} ('{row.Id}'): RigBoardResourcePath '{row.RigBoardResourcePath}' did not load as a TextAsset");

                if (row.SupercellCadenceAreas < 1)
                    problems.Add($"row {i} ('{row.Id}'): SupercellCadenceAreas below 1");

                // MV-1143
                bool isLastRow = i == s_rows.Count - 1;

                if (row.ExitMode == WorldExitMode.Corridor)
                {
                    if (isLastRow)
                        problems.Add($"row {i} ('{row.Id}'): Corridor exit mode but it is the last row — nowhere to go");

                    if (row.Entry == null)
                        problems.Add($"row {i} ('{row.Id}'): Corridor exit mode but no Entry authored");
                    else
                    {
                        if (row.Entry.CorridorLength <= 0f)
                            problems.Add($"row {i} ('{row.Id}'): CorridorLength not above 0");
                        if (row.Entry.ArrivalShellLength <= 0f)
                            problems.Add($"row {i} ('{row.Id}'): ArrivalShellLength not above 0");
                    }
                }

                if (isLastRow && row.ExitMode != WorldExitMode.DoorOnly)
                    problems.Add($"row {i} ('{row.Id}'): last row's exit mode must be DoorOnly");

                // MV-1185
                if (row.DevStartParts < 0) problems.Add($"row {i} ('{row.Id}'): DevStartParts negative");
                if (row.DevStartCells < 0) problems.Add($"row {i} ('{row.Id}'): DevStartCells negative");
                // MV-1448: the world-start band needs a floor under its ceiling, and a crate (+10) must fit.
                // (0 = a row that authors no capacity, i.e. uncapped - test rows only; see ApplyWorldStartLevelling.)
                if (row.RocketCapacity < 0 || (row.RocketCapacity > 0 && row.RocketCapacity < 10))
                    problems.Add($"row {i} ('{row.Id}'): RocketCapacity below one Rocket Crate (10)");
                if (row.RocketCapacity > 0 && row.DevStartCells > row.RocketCapacity)
                    problems.Add($"row {i} ('{row.Id}'): DevStartCells above RocketCapacity");
            }

            return problems;
        }

        /// <summary>MV-1185: raises the wallet to <paramref name="worldIndex"/>'s own authored DEV-start
        /// floor (<see cref="WorldDefinition.DevStartParts"/>/<see cref="WorldDefinition.DevStartCells"/>)
        /// — a FLOOR, never a set: a bank already above either value is left untouched. Called after any
        /// DEV world start (<see cref="MaxWorlds.UI.HomeScreen.StartSlotWorld"/>) and after
        /// <see cref="MaxWorlds.Arena.WorldRunner.JumpToFinaleArea"/>, using the target world's own row.
        /// Normal play never calls this.</summary>
        public static void ApplyDevStartFloor(int worldIndex)
        {
            WorldDefinition row = Get(worldIndex);
            if (PickupWallet.PowerCells < row.DevStartParts) PickupWallet.SetPowerCells(row.DevStartParts);
            ApplyWorldStartLevelling(worldIndex);   // MV-1448: the rocket half is the same band a normal start lands in
        }

        /// <summary>MV-1448: a world is starting (normal play, a DEV start or a jump) - sets the rack's
        /// capacity to <paramref name="worldIndex"/>'s <see cref="WorldDefinition.RocketCapacity"/> and
        /// levels the count into that world's band: <c>clamp(current, DevStartCells, RocketCapacity)</c>.
        /// Arriving from the previous world and starting fresh therefore land in the same place.</summary>
        public static void ApplyWorldStartLevelling(int worldIndex, bool raiseToFloor = true)
        {
            WorldDefinition row = Get(worldIndex);
            // A test row that authors no capacity (0) is uncapped; every shipped row is validated >= 10.
            int cap = row.RocketCapacity > 0 ? row.RocketCapacity : int.MaxValue;
            PickupWallet.SetRocketCapacity(cap);
            // raiseToFloor false = a checkpoint RESUME into this world: only the ceiling applies, so dying
            // and resuming mid-world never refills an empty rack up to the world-start floor.
            int floor = raiseToFloor ? row.DevStartCells : 0;
            PickupWallet.SetPowerCellSecondary(Mathf.Clamp(PickupWallet.PowerCellsSecondary, floor, cap));
        }

        /// <summary>Test seam (MV-1141). No <c>InternalsVisibleTo</c> back to the EditMode test assembly
        /// exists in this project (see MV747NameplateGroupingTests' own note), so this is public rather
        /// than internal, as the ticket's own fallback asks for.</summary>
        public static void UseForTests(IReadOnlyList<WorldDefinition> rows) => s_rows = rows;

        /// <summary>Restores the shipped rows after <see cref="UseForTests"/>.</summary>
        public static void ResetForTests() => s_rows = BuildShippedRows();

        private static IReadOnlyList<WorldDefinition> BuildShippedRows() => new[]
        {
            new WorldDefinition
            {
                Id = WorldIds.Backyard,
                ConfigKey = WorldLibrary.World1,
                Palette = BiomePalette.Backyard,
                Look = BackyardLook.Default,
                Kit = WorldKit.Garden,
                GateSkin = WorldGateSkin.None,
                Style = new SentinelStyle(BodyColor, BodyAccent, EyeColor, emissionFactor: 0f,
                    boltColor: SentinelBolt.BoltColor, boltThicknessScale: 1f),
                FiresWaterBeam = true,
                Music = MusicWorld.Backyard,
                RingAlphaScale = 1f,
                CameraDistanceScale = 1f,
                GuideLightAccent = StormdrainKit.Status,
                // MV-1343: World 1's look gains nothing from HDR -- render LDR.
                UsesHdr = false,
                RigBoardResourcePath = RigBoardLibrary.World1ResourcePath,
                PrimaryWeapon = WeaponCatalog.PrimaryKind.Rcda,
                SecondaryWeapon = SecondaryKind.WaterBalloon,
                SecondaryKillDropShare = 1f,        // MV-1690: World 1 was starved at MV-1677's third
                SmallKillSecondaryAmmo = 0.2f,      // MV-1690: one secondary per five small kills
                CarrySecondaryAcrossMorph = false,
                SecondaryMysteryLockedOnMorph = true,
                PrimarySplitSeeded = false,
                PrimarySecondaryCostMultiplier = 1f,
                UpgradeCostScale = 1f,
                PartsMultiplier = () => CellEconomyTuning.DefaultWorld1PartsMultiplier,
                KillBudget = CellEconomyTuning.World1KillBudget,   // MV-1665
                SupercellCadenceAreas = 1,
                RackModuleDropsHere = false,
                // MV-1155: World 1 only — 3.5 -> 4.5s, Lee's "producing robots too quickly" report.
                BossVolleyIntervalSeconds = 4.5f,
                // MV-964: a30's own E wall into World 2's entry stub, W wall (MV-997: was N -- every
                // arrival enters heading east, so every exit must too, or the corridor's own direction
                // change breaks the continuity it exists for).
                ExitMode = WorldExitMode.Corridor,
                ExitWall = Wall.E,
                ExitDoorPos = 0.5f,
                Entry = new WorldTransitionEntry(fromWorld: 0, exitWall: Wall.E, exitDoorPos: 0.5f, corridorLength: 30f,
                    segmentAEnd: 9f, segmentBEnd: 13f,
                    arrivalWall: Wall.W, arrivalDoorPos: 0.5f, arrivalShellLength: 10f),
                ExitDressing = ExitCorridorDressingKind.Exit,
                ArrivalDressing = ArrivalDressingKind.None,
                RunsLegacyExitGate = true,
                DevStart = DevStartLoadout.FreshRun,
                // MV-1185: a fresh run is unchanged -- FreshRun already lands PickupWallet at 0/0.
                DevStartParts = 0,
                DevStartCells = 0,
                RocketCapacity = 0,
                RocketRackModelSize = 10,   // MV-1671 (the old MV-1448 rack size)
            },
            new WorldDefinition
            {
                Id = WorldIds.Stormdrain,
                ConfigKey = WorldLibrary.World2,
                Palette = BiomePalette.Stormdrain,
                Look = BackyardLook.Stormdrain,
                Kit = WorldKit.Stormdrain,
                GateSkin = WorldGateSkin.Stormdrain,
                Style = new SentinelStyle(BodyColorWorld2, BodyAccentWorld2, EyeColorWorld2, emissionFactor: 0.35f,
                    boltColor: SentinelBolt.BoltColor, boltThicknessScale: 1.6f),
                FiresWaterBeam = false,
                Music = MusicWorld.Stormdrain,
                RingAlphaScale = StormdrainRingAlphaScale,
                CameraDistanceScale = OuterWorldCameraDistanceScale,
                GuideLightAccent = StormdrainKit.Status,
                // MV-1343: unneeded in the Stormdrain's dark, enclosed look -- render LDR.
                UsesHdr = false,
                RigBoardResourcePath = RigBoardLibrary.World2ResourcePath,
                PrimaryWeapon = WeaponCatalog.PrimaryKind.Lppe,
                SecondaryWeapon = SecondaryKind.ShoulderRack,
                CarrySecondaryAcrossMorph = false,
                SecondaryMysteryLockedOnMorph = true,
                PrimarySplitSeeded = false,
                PrimarySecondaryCostMultiplier = PrimarySecondaryCostMultiplierWorld2Plus,
                UpgradeCostScale = UpgradeCostScaleWorld2,
                PartsMultiplier = () => 1f,
                SupercellCadenceAreas = 2,
                RackModuleDropsHere = true,
                // MV-1155: untouched — stays at BossTuning.VolleyInterval's own default.
                BossVolleyIntervalSeconds = BossTuning.VolleyInterval,
                // MV-1140: a31's own E wall into World 3's entry stub, W wall. World 2 grew to a22-a31
                // (ten new areas), moving the finale and exit from a21 to a31: a31's E wall spans
                // x=352, z 22..74, and 0.509615384615 (26.5/52) lands the door mouth at world (352, 48.5).
                ExitMode = WorldExitMode.Corridor,
                ExitWall = Wall.E,
                ExitDoorPos = 0.509615384615f,
                Entry = new WorldTransitionEntry(fromWorld: 1, exitWall: Wall.E, exitDoorPos: 0.509615384615f, corridorLength: 30f,
                    segmentAEnd: 10f, segmentBEnd: 16f,
                    arrivalWall: Wall.W, arrivalDoorPos: 0.5f, arrivalShellLength: 10f),
                // MV-1178: World 2 now climbs out into the City, not the Reef — "the climb out of the
                // sewer". ArrivalDressing stays Arrival (World 2's own row is never arrived INTO by this
                // corridor; that field describes arriving IN this row's own world, which is unrelated).
                ExitDressing = ExitCorridorDressingKind.ExitCity,
                ArrivalDressing = ArrivalDressingKind.Arrival,
                RunsLegacyExitGate = false,
                DevStart = DevStartLoadout.PreviousWorldExitRig,
                // MV-1185: PreviousWorldExitRig caps e_cel at World 1's own maxLevel (4, same on every
                // board), so Capacity resolves to DefaultCapacity(20) + 4*10 = 60 -- 50% rounded down = 30.
                DevStartParts = 30,
                DevStartCells = 15,
                RocketCapacity = 0,
                RocketRackModelSize = 20,   // MV-1671 (the old MV-1448 rack size)
                // MV-1585 (Lee, 10 Dec) / MV-1634 (Lee, 2026-12-14): a1-a23 three of every four machines carry a booster, a24-a31
                // one of every three (counted across the whole band, not per area), never more than 3 in any one area.
                BoosterThinning = new BoosterThinning
                {
                    Bands = new[] { new BoosterThinning.Band(1, 23, 3, 4), new BoosterThinning.Band(24, 31, 1, 3) },
                    MaxPerArea = 3,
                },
                // MV-1587 (Lee, 10 Dec): the Stormdrain's kills pay a capped, evenly shaped per-area budget.
                KillBudget = CellEconomyTuning.World2KillBudget,
            },
            new WorldDefinition
            {
                // MV-1176: the City, inserted between the Stormdrain and the Reef — Lee, 13 Oct:
                // "I NEED THE CITY ADDED AS WORLD THREE AND THE CURRENT WORLD THREE MOVED TO WORLD FOUR."
                Id = WorldIds.City,
                ConfigKey = WorldLibrary.City,
                Palette = BiomePalette.City,
                Look = BackyardLook.City,
                Kit = WorldKit.City,
                GateSkin = WorldGateSkin.City,
                Style = new SentinelStyle(BodyColor, BodyAccent, EyeColor, emissionFactor: 0.35f,
                    boltColor: SentinelBolt.BoltColor, boltThicknessScale: 1.6f),
                FiresWaterBeam = false,
                Music = MusicWorld.City,
                RingAlphaScale = StormdrainRingAlphaScale,
                CameraDistanceScale = OuterWorldCameraDistanceScale,
                GuideLightAccent = CityKit.NeonPink,
                // MV-1343: the City's neon reads fine LDR -- no HDR headroom needed.
                UsesHdr = false,
                RigBoardResourcePath = RigBoardLibrary.CityResourcePath,
                // MV-1195: the City's own primary is RICOCHET now (Lee, 15 Oct: "we designed a
                // completely new weapon for the city area") — World 2's Core morph grants it here;
                // UNDERTOW moves on to the Reef via the City's own bossless-exit hand-over
                // (WorldFinaleGate.OnEnemyKilled) instead of this row.
                PrimaryWeapon = WeaponCatalog.PrimaryKind.Ricochet,
                SecondaryWeapon = SecondaryKind.ShoulderRack,
                CarrySecondaryAcrossMorph = true,
                SecondaryMysteryLockedOnMorph = false,
                // RICOCHET has no SPLIT-style seeded track (rig_board.city.json carries no p_spr).
                PrimarySplitSeeded = false,
                PrimarySecondaryCostMultiplier = PrimarySecondaryCostMultiplierWorld2Plus,
                UpgradeCostScale = 1f,
                PartsMultiplier = () => 1f,
                SupercellCadenceAreas = 2,
                RackModuleDropsHere = false,
                BossVolleyIntervalSeconds = BossTuning.VolleyInterval,
                // MV-1200: the City grows to 30 areas; the exit moves from a1's own E wall (Market
                // Street) to a30's (Station Forecourt), mouth (277, 538) — the Reef's own entry stub.
                ExitMode = WorldExitMode.Corridor,
                ExitWall = Wall.E,
                ExitDoorPos = 0.5f,
                Entry = new WorldTransitionEntry(fromWorld: 2, exitWall: Wall.E, exitDoorPos: 0.5f, corridorLength: 30f,
                    segmentAEnd: 10f, segmentBEnd: 16f,
                    arrivalWall: Wall.W, arrivalDoorPos: 0.5f, arrivalShellLength: 10f),
                // MV-1176 "Do not": plain shells into the Reef for now; the Market Street dressing ticket
                // sets ExitDressing. MV-1178 sets ArrivalDressing below -- the climb corridor ticket.
                // MV-1470: the City -> Reef corridor is one continuous themed run (station street, tiled
                // underpass, harbour gantry to the hull hatch).
                ExitDressing = ExitCorridorDressingKind.ExitReef,
                ArrivalDressing = ArrivalDressingKind.ArrivalCity,
                RunsLegacyExitGate = false,
                DevStart = DevStartLoadout.PreviousWorldExitRig,
                // MV-1185: PreviousWorldExitRig caps e_cel at the Stormdrain's own maxLevel (4, same on
                // every board), so Capacity resolves to 60 the same as every other row here -- 50% = 30.
                DevStartParts = 30,
                DevStartCells = 20,
                RocketCapacity = 0,
                RocketRackModelSize = 30,   // MV-1671 (the old MV-1448 rack size)
                // MV-1455 (Lee, 25 Nov): one flat rate per robot instead of the rising per-area budget, set
                // so the world's total Parts max every RIG node by a30 (WorldEconomyModel / MV1455WorldEconomyTests).
                PartsPerLargeKill = CellEconomyTuning.DefaultCityPartsPerLargeKill,
                RocketsPerLargeKill = CellEconomyTuning.DefaultCityRocketsPerLargeKill,
                UsesPartsCaches = true,   // MV-1478
                PartsCacheHealth = 190f,
            },
            new WorldDefinition
            {
                Id = WorldIds.Reef,
                ConfigKey = WorldLibrary.Reef,
                Palette = BiomePalette.Reef,
                // MV-1250: the Reef's own dark look — navy hull, cyan/magenta accents, dense teal fog.
                // Replaces the Backyard's Default look it shipped with since MV-713 (MV-745/MV-1141's
                // own deferral); see BackyardLook.Reef's doc for the measured before/after.
                Look = BackyardLook.Reef,
                Kit = WorldKit.Reef,
                GateSkin = WorldGateSkin.Reef,
                Style = new SentinelStyle(BodyColorReef, BodyAccentReef, EyeColorReef, emissionFactor: 0.35f,
                    boltColor: BoltColorReef, boltThicknessScale: 1.6f),
                FiresWaterBeam = false,
                Music = MusicWorld.Reef,
                RingAlphaScale = 1f,
                CameraDistanceScale = OuterWorldCameraDistanceScale,
                GuideLightAccent = WorldMaterials.ReefLampViolet,
                // MV-1343: the Reef's MV-1342 relight (teal-green, caustics, light shafts) authors no
                // HDR-boosted emission the way World 5's ShipKit does (MV-1341) -- LDR, like every
                // other non-Mothership row.
                UsesHdr = false,
                RigBoardResourcePath = RigBoardLibrary.ReefResourcePath,
                PrimaryWeapon = WeaponCatalog.PrimaryKind.Undertow,
                SecondaryWeapon = SecondaryKind.ShoulderRack,
                CarrySecondaryAcrossMorph = true,
                SecondaryMysteryLockedOnMorph = false,
                PrimarySplitSeeded = true,
                PrimarySecondaryCostMultiplier = PrimarySecondaryCostMultiplierWorld2Plus,
                UpgradeCostScale = 1f,
                // MV-1029/MV-1142: the Reef's row stays live-tunable via the Settings panel's "W3
                // parts x" knob -- see PartsMultiplier's own doc comment.
                PartsMultiplier = () => DevTuning.Or(DevTuning.ReefPartsMultiplier, CellEconomyTuning.DefaultReefPartsMultiplier),
                SupercellCadenceAreas = 2,
                // MV-1462 (Lee, 25 Nov): one flat rate per robot instead of the back-loaded per-area budget,
                // set so the world's Parts max every RIG node by a30 (MV1462ReefEconomyTests).
                PartsPerLargeKill = CellEconomyTuning.DefaultReefPartsPerLargeKill,
                KillBudget = CellEconomyTuning.ReefKillBudget,   // MV-1677: the Reef's cache amounts follow a budget line (a flat rate could not hit both coverage bands)
                RocketsPerLargeKill = CellEconomyTuning.DefaultReefRocketsPerLargeKill,
                UsesPartsCaches = true,   // MV-1478 (placement: MV-1479)
                PartsCacheHealth = 230f,
                RackModuleDropsHere = false,
                // MV-1155: untouched — stays at BossTuning.VolleyInterval's own default.
                BossVolleyIntervalSeconds = BossTuning.VolleyInterval,
                // MV-1013/MV-1229: a30's E wall (34x34, origin 586,0) -- same "exit runs east" convention
                // every other row already follows. NOT the wall's exact centre (0.5, z 17): Anchorhead sits
                // there too (603, 17, dead centre of the room) with a flanking cover pair on every wall at
                // its own centreline (a30_c17..c20 in reef_config.json) -- a door cut through the centre
                // would open right behind a solid cover box. 0.3 (z 10.2) clears that piece, the south
                // corner cluster (c5-c8, z up to 5.8) and both wall ends, with margin to spare against
                // WorldTransitionCoverageTests' own clearances (2m from cover, 1.9m from a wall end).
                // MV-1229: the Reef is no longer the last world (the Mothership is) -- its finale door now
                // opens onto the drop-pod launch corridor into it, 30 m/0-10/10-22 per the ticket's own
                // three-part split (wet deck / pod tube / ship deck plating).
                ExitMode = WorldExitMode.Corridor,
                ExitWall = Wall.E,
                ExitDoorPos = 0.3f,
                Entry = new WorldTransitionEntry(fromWorld: 3, exitWall: Wall.E, exitDoorPos: 0.3f, corridorLength: 30f,
                    segmentAEnd: 10f, segmentBEnd: 22f,
                    arrivalWall: Wall.W, arrivalDoorPos: 0.5f, arrivalShellLength: 10f),
                ExitDressing = ExitCorridorDressingKind.PodLaunch,
                ArrivalDressing = ArrivalDressingKind.ArrivalReef,
                RunsLegacyExitGate = false,
                DevStart = DevStartLoadout.MaxedRig,
                // MV-1185: MaxedRig maxes e_cel at the Reef's own board too (maxLevel 4, same as every
                // other board), so Capacity resolves to 60 here as well -- 50% = 30.
                DevStartParts = 30,
                DevStartCells = 25,
                RocketCapacity = 0,
                RocketRackModelSize = 40,   // MV-1671 (the old MV-1448 rack size)
            },
            new WorldDefinition
            {
                // MV-1225: World 5, the Mothership -- the fifth and last world (Lee, 17 Oct 2026). Ships
                // as a one-area placeholder; the real 30-area Hangar Bay layout is MV-1232.
                Id = WorldIds.Mothership,
                UsesPartsCaches = true,   // MV-1478 (placement: MV-1479)
                PartsCacheHealth = 270f,
                ConfigKey = WorldLibrary.Mothership,
                // MV-1230: Kit switches to the Mothership's own ship kit.
                // MV-1237: Music gets its own row -- no longer reuses the Reef's.
                // MV-1249: the ship's own palette and gate skin, replacing the Reef's borrowed ones.
                // Look is the deck Max starts in (Hangar, area 1) -- the live per-deck switch as he
                // crosses into another deck is MothershipDeckLighting's job (wired in BackyardPath.Awake),
                // using the same MothershipDecks.LookFor lookup this row's own starting value comes from.
                Palette = BiomePalette.Ship,
                Look = BackyardLook.ShipHangar,
                Kit = WorldKit.Ship,
                GateSkin = WorldGateSkin.Ship,
                Style = new SentinelStyle(BodyColorMothership, BodyColorMothership, BoltColorMothership, emissionFactor: 0.35f,
                    boltColor: BoltColorMothership, boltThicknessScale: 1.6f),
                FiresWaterBeam = false,
                Music = MusicWorld.Mothership,
                RingAlphaScale = 1f,
                CameraDistanceScale = OuterWorldCameraDistanceScale,
                GuideLightAccent = WorldMaterials.ReefLampViolet,
                // MV-1343: the one world whose neon look (MV-1230/MV-1341) actually needs HDR's
                // headroom -- every other row renders LDR.
                UsesHdr = true,
                RigBoardResourcePath = RigBoardLibrary.ShipResourcePath,
                // MV-1210: World 5's own primary is LIGHT MISSILE.
                PrimaryWeapon = WeaponCatalog.PrimaryKind.LightMissile,
                // MV-1236: World 5's own secondary is Orbitals -- the Shoulder Rack is put away on
                // arrival, same as it was before this ticket (CarrySecondaryAcrossMorph/
                // SecondaryMysteryLockedOnMorph below are unchanged by this switch).
                SecondaryWeapon = SecondaryKind.Orbitals,
                CarrySecondaryAcrossMorph = false,
                SecondaryMysteryLockedOnMorph = true,
                PrimarySplitSeeded = false,
                // Economy multipliers copy the Reef row's values (ticket's own instruction).
                PrimarySecondaryCostMultiplier = PrimarySecondaryCostMultiplierWorld2Plus,
                UpgradeCostScale = 1f,
                // MV-1359 (Lee, 13 Nov): fully upgraded by area 21 -- World 5's robot Parts drops and
                // cradle Parts payout are cut so full board coverage lands at areas 27-30.
                PartsMultiplier = () => CellEconomyTuning.DefaultWorld5PartsMultiplier,
                CradlePayoutParts = CellEconomyTuning.DefaultWorld5CradlePayoutParts,
                SupercellCadenceAreas = 2,
                RackModuleDropsHere = false,
                BossVolleyIntervalSeconds = BossTuning.VolleyInterval,
                // MV-1245: the Bridge finale (area 30, "The Bridge") -- the north viewport shutter,
                // centred on the boss's own throne (helmsman at x:675, area spans x:[645,705]) --
                // replacing MV-1225's placeholder east wall now that the real 30-area layout (MV-1233)
                // and the Helmsman (MV-1239) are both in place.
                ExitMode = WorldExitMode.DoorOnly,
                ExitWall = Wall.N,
                ExitDoorPos = 0.5f,
                Entry = null,
                ExitDressing = ExitCorridorDressingKind.None,
                // MV-1229: the drop-pod launch tube continued onto the Mothership's own stub.
                ArrivalDressing = ArrivalDressingKind.ArrivalPodLift,
                RunsLegacyExitGate = false,
                // MV-1185/Lee 14 Oct: a DEV jump starts with what a typical player would carry.
                DevStart = DevStartLoadout.PreviousWorldExitRig,
                DevStartParts = 30,
                DevStartCells = 25,
                RocketCapacity = 0,
                RocketRackModelSize = 40,   // MV-1671 (the old MV-1448 rack size)
            },
        };
    }
}
