using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.VFX;

namespace MaxWorlds.Enemies
{
    /// <summary>
    /// Pools and spawns <see cref="RobotEnemy"/> instances for the slice (YT-36).
    /// Pooling (reuse on death via SetActive) keeps ~20–30 concurrent enemies free
    /// of per-spawn GC churn and leaks. Greybox enemy prefab is assigned in the editor; if none is
    /// set the spawner builds a primitive stand-in so it runs headless.
    ///
    /// Robots leave through the factory's <see cref="FactoryMouth"/> — out of the face pointing at
    /// Max — and then chase him down the lawn (YT-70). They used to appear on a ring centred on
    /// whatever this spawner was attached to, which read as teleporting-in rather than as a stream
    /// pouring out of a source.
    /// </summary>
    [MaxWorlds.Core.PerfSection("robot")]
    public sealed class EnemySpawner : MonoBehaviour, IExitZoneSource
    {
        [SerializeField] private RobotEnemy prefab;

        [Tooltip("Who the stream flows toward (Max). Found by the 'Player' tag if left empty.")]
        [SerializeField] private Transform target;

        [Header("Swarm tuning (YT-63 kiteability — dense but survivable)")]
        [Tooltip("Max robots alive at once, FROM THIS FACTORY. Kept modest so the player can kite " +
                 "instead of drown — and a level with two factories has two of these (YT-92).")]
        // 8, not the 12 a single factory ran: the yard now has two sources, and the number that has to
        // stay survivable is the number of robots on the field, not the number one shed made. Two at 8
        // is a real escalation over one at 12 — more pressure, from two directions — without becoming
        // the wall of bodies that kiteability tuning (YT-63/YT-80) exists to prevent.
        [SerializeField] private int maxLiveEnemies = 8;

        /// <summary>MV-1093: no longer drives <see cref="EffectiveMaxLiveEnemies"/> for a live shed — a
        /// live shed's per-shed cap is now a flat <see cref="maxLiveEnemies"/> at every Invasion Level,
        /// never ramped from this. Kept only as the Settings panel's reference default
        /// (<see cref="AuthoredStartingRobots"/>) for the (now otherwise unused) "Starting robots" knob,
        /// so that control doesn't dangle with no authored value to show.</summary>
        [Tooltip("Formerly ramped a live shed's own cap up from this value (YT-194); MV-1093 made the " +
                 "per-shed cap a flat Max live enemies at every Invasion Level, so this no longer has " +
                 "any live effect.")]
        [SerializeField] private int startingRobots = 0;

        /// <summary>
        /// The FIELD-WIDE budget, across every factory AND every area's ambient/garrison population
        /// (YT-186, generalised to every spawn/placement path by MV-612). <see cref="maxLiveEnemies"/>
        /// only ever capped ONE factory's own count; nothing capped the sum, so when the yard had one
        /// or two sources the effective ceiling was small by accident. YT-185 gave the yard a fourth
        /// factory (mower/greenhouse/toolshed/central), which raised the field's worst-case
        /// concurrent-robot count from 24 (3 x 8) to 32 with no compensating limit — more agents,
        /// more nav, more telegraph/VFX draws, more shadow-casting bodies, all live at the same
        /// instant. This restores the original 24-robot ceiling regardless of how many factories a
        /// level has, so adding sources spreads the swarm across more doors rather than growing it.
        ///
        /// The authored default now lives on <see cref="RobotCompositionTuning.DefaultGlobalRobotBudget"/>,
        /// with a <see cref="DevTuning.GlobalRobotBudget"/> override (Settings panel), so this reads
        /// the SAME shared number <see cref="AreaSpawnQueue.GlobalBudget"/> enforces on the ambient/
        /// garrison side (MV-612) — one budget, not two independent ones that can drift apart.
        /// </summary>
        public static int GlobalMaxLiveEnemies =>
            Mathf.RoundToInt(DevTuning.Or(DevTuning.GlobalRobotBudget, RobotCompositionTuning.DefaultGlobalRobotBudget));

        /// <summary>MV-809: slots a Replicator cycle holds between despawning a consumed robot and
        /// emitting its guaranteed replacement — see <see cref="MaxWorlds.Factories.Replicator"/>'s own
        /// reservation contract. Field-wide, like the budget itself: shared by every Replicator box,
        /// not per-instance.</summary>
        private static int _replicatorReservedSlots;

        /// <summary>Room for one more robot ANYWHERE on the field, not just from this factory. MV-809:
        /// also treats every outstanding Replicator reservation as already spoken for, so an ordinary
        /// spawn (or a second Replicator's own emission) can never steal the one slot a cycle in flight
        /// is guaranteed to get back. MV-1093: reads <see cref="RobotEnemy.AwakeCount"/>, not the raw
        /// <see cref="RobotEnemy.ActiveCount"/> — a sleeping, pre-placed garrison within Max's reach
        /// stays enabled (only <c>AreaAccumulationDirector.ParkByReach</c> parks what's OUTSIDE reach)
        /// and used to eat into this same field-wide budget, starving a shed in a room whose own
        /// population was nowhere near full. A Dormant/Submerged-asleep robot is not a threat yet and
        /// must never block a new one from arriving.</summary>
        /// <summary>MV-1297: the same reservation idea as <see cref="_replicatorReservedSlots"/>, held by
        /// an Assembly Cradle for the whole 4 s build animation it commits to — see
        /// <see cref="ReserveCradleSlot"/>'s own doc for why a cradle can never just check
        /// <see cref="HasGlobalRoom"/> once and then play the animation on a promise.</summary>
        private static int _cradleReservedSlots;

        private static bool GlobalHasRoom =>
            RobotEnemy.AwakeCount + _replicatorReservedSlots + _cradleReservedSlots < GlobalMaxLiveEnemies;

        /// <summary>MV-1297: the field-wide budget check an Assembly Cradle makes before ever starting a
        /// build animation — see <see cref="MaxWorlds.Factories.AssemblyCradle"/>'s own STANDBY doc for
        /// why this has to be checked (and reserved) up front rather than only at the moment it spawns.</summary>
        public static bool HasGlobalRoom => GlobalHasRoom;

        /// <summary>MV-809: called the instant a Replicator despawns a consumed robot — holds that
        /// robot's now-vacant slot until <see cref="ReleaseReplicatorReservation"/> spends it, so
        /// nothing else can fill it out from under the guaranteed replacement.</summary>
        public static void ReserveReplicatorSlot() => _replicatorReservedSlots++;

        /// <summary>MV-809: releases one held reservation — call immediately before spending it (the
        /// guaranteed replacement spawn), so that spawn's own <see cref="GlobalHasRoom"/> check sees the
        /// slot as free again instead of double-counting it.</summary>
        public static void ReleaseReplicatorReservation() =>
            _replicatorReservedSlots = Mathf.Max(0, _replicatorReservedSlots - 1);

        /// <summary>Test/level-reset hygiene for the static reservation counter (MV-809) — same pattern
        /// as <see cref="RobotEnemy.ResetRegistry"/>. Never called by shipped gameplay.</summary>
        public static void ResetReplicatorReservations() => _replicatorReservedSlots = 0;

        /// <summary>MV-1297: held from the instant an Assembly Cradle commits to a build cycle until
        /// either the guaranteed spawn at the end of it (<see cref="ReleaseCradleReservation"/>, called
        /// immediately before that spawn) or the cradle is destroyed mid-build — never silently, and
        /// never a build animation played on a promise another spawner could take back before it
        /// finishes.</summary>
        public static void ReserveCradleSlot() => _cradleReservedSlots++;

        /// <summary>MV-1297: releases one held cradle reservation — same "immediately before spending it"
        /// contract as <see cref="ReleaseReplicatorReservation"/>.</summary>
        public static void ReleaseCradleReservation() =>
            _cradleReservedSlots = Mathf.Max(0, _cradleReservedSlots - 1);

        /// <summary>Test/level-reset hygiene for the static reservation counter (MV-1297) — same pattern
        /// as <see cref="ResetReplicatorReservations"/>. Never called by shipped gameplay.</summary>
        public static void ResetCradleReservations() => _cradleReservedSlots = 0;

        /// <summary>The live-count ceiling THIS factory actually enforces right now: a flat
        /// <see cref="maxLiveEnemies"/> (8) at every Invasion Level for a live shed — MV-1093 removed
        /// the old ramp from <see cref="startingRobots"/> (YT-194's "a fresh run starts with no robots"),
        /// which left a shed producing nothing threatening for the opening stretch of every run (Lee's
        /// "mower hutches are no threat" report). <see cref="startingRobots"/>/<see cref="DevTuning.StartingRobots"/>
        /// are kept only as the authored/Settings-panel reference default (<see cref="AuthoredStartingRobots"/>)
        /// — neither drives this any more.</summary>
        private int EffectiveMaxLiveEnemies => _destroyed ? postDestructionMaxLiveEnemies : maxLiveEnemies;

        /// <summary>The authored starting-robot count, for the Settings panel's reference default
        /// (YT-194) — same pattern as <see cref="AuthoredSpawnIntervalMin"/>.</summary>
        public int AuthoredStartingRobots => startingRobots;

        // MV-1093: spawnIntervalStart/rampSeconds no longer drive a live shed's cadence at all — see
        // CurrentInterval's own LiveSpawnIntervalAtZeroInvasion/AtMaxInvasion, which replaced this ramp
        // outright. Kept only so an already-authored prefab round-trips without data loss.
        [Tooltip("No longer used (MV-1093 replaced the ramp with a flat Invasion-Level lerp).")]
        [SerializeField] private float spawnIntervalStart = 1.8f;
        [Tooltip("Still the Settings panel's reference default (AuthoredSpawnIntervalMin) — no longer " +
                 "drives a live shed's own cadence (MV-1093).")]
        // YT-200: Lee's on-device number, dialled via the Settings panel's Production/min knob (was
        // 1.2s / 50 bots-per-min — this is 12s / 5 bots-per-min).
        // MV-658: baked from Lee's 2026-09-02 tuning pass (was 12s / 5 bots-per-min) — 0.5s / 120 bots-per-min.
        [SerializeField] private float spawnIntervalMin = 0.5f;
        [Tooltip("No longer used (MV-1093 replaced the ramp with a flat Invasion-Level lerp).")]
        [SerializeField] private float rampSeconds = 45f;

        [Header("Post-destruction faucet (MV-456) — a destroyed shed's area stays a renewable cell " +
                "source for a player who grinds here instead of pushing on")]
        [Tooltip("Steady-state spawn interval once this factory has been destroyed. Slower than the " +
                 "live floor on purpose — a trickle, not still a threat.")]
        [SerializeField] private float postDestructionSpawnIntervalMin = 20f;
        [Tooltip("Max robots alive at once from this factory once destroyed — well under the live cap " +
                 "so a grinding player isn't fighting live-shed pressure.")]
        [SerializeField] private int postDestructionMaxLiveEnemies = 4;

        [Header("Mouth (YT-70) — robots pour OUT of the factory, toward Max")]
        [Tooltip("How far in front of the factory a robot lands. Must clear the factory body.")]
        [SerializeField] private float spawnRadius = 3.5f;
        [Tooltip("Half-width of the emission fan, in degrees. Wide enough to read as a stream, " +
                 "narrow enough that nothing appears behind the shed.")]
        [SerializeField] private float mouthHalfAngle = 55f;

        [Header("Mix (YT-66) — two enemy types, so the fight has texture")]
        [Tooltip("Every Nth robot is a bruiser. 1 in 4 keeps them a punctuation mark, not the norm.")]
        [SerializeField] private int bruiserEvery = 4;
        [Tooltip("No bruisers until this many robots have come out — the opening teaches the rusher " +
                 "first, and the bruiser lands as an escalation.")]
        [SerializeField] private int firstBruiserAt = 3;

        [Header("Archetype mix (MV-293) — the same 'every Nth, not before firstAt' idiom as the " +
                "bruiser above, one cadence per new kind. Checked rarest-first, so a coincident slot " +
                "always favours the rarer kind.")]
        [Tooltip("Every Nth robot is a Gunner (ranged laser).")]
        [SerializeField] private int gunnerEvery = 6;
        [Tooltip("No Gunners until this many robots have come out.")]
        [SerializeField] private int firstGunnerAt = 5;
        [Tooltip("Every Nth robot is a Launcher (homing missile).")]
        [SerializeField] private int launcherEvery = 8;
        [Tooltip("No Launchers until this many robots have come out.")]
        [SerializeField] private int firstLauncherAt = 7;
        [Tooltip("Every Nth robot is a Blinker (teleport-flank).")]
        [SerializeField] private int blinkerEvery = 10;
        [Tooltip("No Blinkers until this many robots have come out.")]
        [SerializeField] private int firstBlinkerAt = 9;

        /// <summary>This factory's full archetype mix (MV-293), read live so a Settings-panel or test
        /// override to any cadence takes effect on the very next spawn.</summary>
        private EnemyMix.MixRates CurrentMixRates => new EnemyMix.MixRates(
            bruiserEvery, firstBruiserAt,
            gunnerEvery, firstGunnerAt,
            launcherEvery, firstLauncherAt,
            blinkerEvery, firstBlinkerAt);

        /// <summary>This shed's own area-composition cadence (MV-643) — starts out authoring nothing
        /// (see <see cref="EnemyMix.AreaCadence"/>) until <see cref="ConfigureAreaComposition"/> wires
        /// it up, which <see cref="MaxWorlds.Arena.WorldRunner.Configure"/> does for every real shed.
        /// Deliberately never falls back to <see cref="CurrentMixRates"/>'s global cadence — that
        /// fallback is exactly the bug this ticket removes.</summary>
        private EnemyMix.AreaCadence _areaCadence = new EnemyMix.AreaCadence(null);

        /// <summary>Wires this shed to its own area's authored composition (MV-643): from now on it
        /// only ever emits a kind that composition authors a non-zero count of. Safe to call more than
        /// once (e.g. a hot-reloaded config) — the latest call wins and resets this shed's own
        /// emitted/authored ratios.</summary>
        public void ConfigureAreaComposition(MaxWorlds.Arena.WorldComposition composition) =>
            _areaCadence = new EnemyMix.AreaCadence(composition);

        /// <summary>Test-only visibility into this shed's resolved area cadence (MV-1093) — same footing
        /// as <see cref="LiveCountOf"/>.</summary>
        public EnemyMix.AreaCadence Cadence => _areaCadence;

        /// <summary>This shed's loaded world (MV-701) — wired by <see cref="MaxWorlds.Arena.WorldRunner.Configure"/>
        /// alongside <see cref="ConfigureAreaComposition"/>, so <see cref="SpawnKind"/> can resolve a
        /// world's <see cref="MaxWorlds.Arena.WorldConfig.enemyOverrides"/> (Scrap Rat) instead of always
        /// building the base archetype table. Null (never overridden) is a valid, common state — every
        /// world that authors no overrides, and any spawner this hasn't been called on yet.</summary>
        private MaxWorlds.Arena.WorldConfig _worldConfig;

        public void ConfigureWorldConfig(MaxWorlds.Arena.WorldConfig cfg, int worldIndex = 0)
        {
            _worldConfig = cfg;
            _worldIndex = worldIndex;   // MV-1661: which world's Area Threat curve this spawner's robots take
        }

        private int _worldIndex;

        /// <summary>MV-1430: this world's relay alive cap (0 = no cap).</summary>
        public int AliveCap => _worldConfig?.dials != null ? Mathf.Max(0, _worldConfig.dials.aliveCap) : 0;

        /// <summary>MV-1022: for a mobile shed only — <see cref="Bodies()"/> roots its metre-space
        /// container here instead of this factory's own (moving) transform, so a live robot riding
        /// inside is never dragged by the shed's <c>ClampToArea</c>/hutch-separation steps the way a
        /// child of a moving parent always is, with no physics sweep of its own. Called by
        /// <see cref="MaxWorlds.Arena.Map.MapRuntime.BuildFactory"/> right after
        /// <see cref="MaxWorlds.Factories.MowerHutch.ConfigureMobility"/> for a mobile shed; a static
        /// shed never calls this and keeps the ordinary body-relative container.</summary>
        private Transform _mobileRobotsRoot;

        public void ConfigureMobileRobotsRoot(Transform staticRoot) => _mobileRobotsRoot = staticRoot;

        // --- Death-throes surge (YT-182) — the wreck's last wave. A shed dying shouldn't just go
        // quiet: it spits out a short burst, and on a roll one Bruiser standing in as the "elite"
        // crawling out of the wreck, so each kill is a spike of danger rather than the quietest
        // moment in the fight. Both numbers scale with the Invasion Level (YT-181) — the same
        // source that died calmly at minute one erupts at minute five. ---
        private const int DeathSurgeBurstMin = 2;          // robots at Invasion Level 0 (run start)

        /// <summary>Robots the death-throes surge spits out at full Invasion Level escalation — the
        /// Settings panel's reference default for a pinned <see cref="DevTuning.DeathSurgeBurstSize"/>.</summary>
        public const int DeathSurgeBurstMax = 5;

        /// <summary>Chance [0,1] the surge includes an elite at full escalation (0 at the run's
        /// start) — the Settings panel's reference default for a pinned
        /// <see cref="DevTuning.DeathSurgeEliteChance"/>.</summary>
        public const float DeathSurgeEliteChanceMax = 0.5f;

        /// <summary>Multiplies every archetype's base health when no Settings-panel override is set —
        /// the "Robot health" knob's 100% reference (YT-194, re-baked YT-200, re-baked again MV-315
        /// — was 1.42x).</summary>
        public const float DefaultRobotHealthMultiplier = 1.26f;

        /// <summary>The pinned <see cref="DevTuning.SpawnInterval"/> override's own 100% reference
        /// (YT-200). Before this ticket it was read straight off <see cref="AuthoredSpawnIntervalMin"/>
        /// — "the same underlying number [as Production/min], just in a different unit" — but Lee's
        /// on-device values for the two independent sliders no longer agree (Production/min bakes to
        /// 10% of the old 1.2s/50-bots-per-min pair, Spawn interval bakes to 333% of the same old
        /// 1.2s), which the shared source can't represent at once. Decoupled so each knob gets its
        /// own authored default; was 1.2f before YT-200.</summary>
        public const float DefaultSpawnIntervalPin = 3.996f;

        // One pool PER KIND. A single pool would hand a dead bruiser back as the next rusher, still
        // wearing its box body and its collider — the classic pooling bug.
        private readonly Dictionary<EnemyKind, Stack<RobotEnemy>> _pools =
            new Dictionary<EnemyKind, Stack<RobotEnemy>>();
        private readonly List<RobotEnemy> _live = new List<RobotEnemy>(32);
        private float _timer;
        private float _elapsed;
        private int _emitted;
        private Transform _target;
        private Transform _bodies;          // metre-space container (YT-74)
        private Collider[] _playerColliders;

        public int LiveCount => _live.Count;

        // --- The door (YT-108). Optional: with none set this spawner behaves exactly as it did. ---
        private IFactoryDoor _door;

        /// <summary>Route this factory's robots through a real door. Called by the art layer, which
        /// owns the door; gameplay never constructs one.</summary>
        public void UseDoor(IFactoryDoor door) => _door = door;

        // --- Exit zone (MV-998) — no robot may come to rest inside the mouth this factory emits
        // through. Registered/unregistered off OnEnable/OnDisable, same "no scene scan" idiom as
        // RobotEnemy._active, so RobotEnemy's rest gate and the DormantWakeScheduler safety sweep can
        // ask FactoryExitZones without either side knowing EnemySpawner exists. ---

        private void OnEnable() => FactoryExitZones.Register(this);
        private void OnDisable() => FactoryExitZones.Unregister(this);

        /// <summary>How far <see cref="ResolveMusterPoint"/> clamps a muster point back into whichever
        /// zone this factory's own position sits in — same number/reasoning as
        /// <see cref="MaxWorlds.Weapons.PlayerAbilities.SentinelDeckEdgeMargin"/>.</summary>
        private const float MusterEdgeMargin = 0.5f;

        /// <summary>The live direction this factory's mouth currently faces — the door's own outward
        /// face if it has one, otherwise straight at Max, falling back to the factory's own front face
        /// with no target found (the exact same fallback chain <see cref="SpawnKind"/> uses for
        /// <c>mouth</c>/<c>dir</c>), so a resting robot is judged against the mouth as it actually is
        /// right now — never <see cref="FactoryExitZone"/>'s own generic (and possibly wrong-facing)
        /// fallback — and never as it was when the robot rested.</summary>
        private Vector3 MouthDirection
        {
            get
            {
                Vector3 mouth = _door != null ? _door.OutwardDirection : ToTarget();
                Vector3 flat = new Vector3(mouth.x, 0f, mouth.z);
                return flat.sqrMagnitude > 0.0001f ? flat.normalized : -transform.forward;
            }
        }

        private float MouthHalfAngle => _door != null ? _door.FanHalfAngleDeg : mouthHalfAngle;

        public bool ExitZoneContains(Vector3 point) =>
            FactoryExitZone.InsideHutchZone(point, transform.position, MouthDirection, MouthHalfAngle, spawnRadius);

        public Vector3 MusterPointFor(Vector3 restingPoint, int slotIndex)
        {
            Vector3 dir = MouthDirection;
            Vector3 exit = FactoryMouth.ExitPoint(transform.position, dir, spawnRadius, restingPoint.y);
            return ResolveMusterPoint(exit, dir, slotIndex);
        }

        /// <summary>The raw formula muster point (<see cref="FactoryMouth.MusterPoint"/>), snapped onto
        /// walkable floor inside this factory's own area when a level map is loaded
        /// (<see cref="EnemyNavigation.Map"/> is null in a bare-fixture test, which is exactly when the
        /// raw point is already correct — nothing to clamp against).</summary>
        private Vector3 ResolveMusterPoint(Vector3 exitPoint, Vector3 dir, int slotIndex)
        {
            Vector3 raw = FactoryMouth.MusterPoint(exitPoint, dir, slotIndex);
            MapData map = EnemyNavigation.Map;
            if (map == null) return raw;
            return AreaContainment.ClampToInterior(map, AreaContainment.ZoneAtFactory(map, transform.position),
                map.SnapToWalkableSurface(transform.position, raw, MusterEdgeMargin));   // MV-1494: never off the area
        }

        /// <summary>A robot is due — the cadence has come round and there is room on the field. The
        /// door watches this to know when to start hauling itself up, so that it is open by the time
        /// the robot is ready rather than the robot waiting on a door that had no reason to move.
        /// MV-1093: also false while <see cref="_areaPaused"/> (Max is not standing in this shed's own
        /// area — live or post-destruction trickle alike, no longer only the latter) or while
        /// <see cref="_areaCadence"/> has nothing it may emit at all — without that second check a shed
        /// whose area authors no composition and no emit-able garrison kind (World 3's every area, pre-
        /// fix) wanted to emit forever and the door cycled open and shut on nothing.</summary>
        public bool WantsToEmit =>
            _running && !_areaPaused && _areaCadence.HasAnyAuthored &&
            _timer >= CurrentInterval && _live.Count < EffectiveMaxLiveEnemies && GlobalHasRoom;

        /// <summary>How many robots this factory has ever put on the field. Only ever goes up, so a
        /// test can prove a dead factory emitted NOTHING — which <see cref="LiveCount"/> can't, since
        /// it also falls as robots die.</summary>
        public int Emitted => _emitted;

        /// <summary>Whether this source is still producing. Goes false exactly once, at
        /// <see cref="Stop"/>, and never comes back.</summary>
        public bool IsRunning => _running;

        private bool _running = true;

        /// <summary>
        /// This source is gone — stop producing, permanently (YT-100).
        ///
        /// This is sticky ON PURPOSE, and it does not use <c>enabled</c>. The factory used to stop its
        /// spawns by switching this component off, which looks right and isn't: <c>enabled</c> is a
        /// shared channel with another writer. <see cref="MaxWorlds.Dev.DevModeController"/> re-asserts
        /// <c>spawner.enabled = !IsSpawnPaused</c> over EVERY spawner EVERY frame, so a destroyed
        /// factory switched itself off and dev mode switched it back on one frame later — and kept
        /// producing robots for the rest of the run. Only reproducible with <c>?dev=1</c>, which is
        /// how the game is play-tested.
        ///
        /// So death is recorded as state this object owns outright, and the spawn path asks that
        /// rather than asking whether someone left the component enabled. Whoever else writes
        /// <c>enabled</c> is now free to keep doing so; it cannot resurrect a dead source.
        /// </summary>
        public void Stop() => _running = false;

        /// <summary>MV-1122: which 1-based area this spawner's own position resolves to right now —
        /// stamped onto every robot it spawns (<see cref="SpawnKind"/>) so a shed-spawned robot is
        /// counted, woken and removed by its own area's finale clean-up exactly as a garrison/ambient
        /// one already is. Resolved fresh per spawn, not cached: a mobile shed's own position can have
        /// moved between spawns. Unlike <see cref="MaxWorlds.Factories.Replicator.AreaIndex"/>, this
        /// factory carries no authored area tag of its own (<see cref="MaxWorlds.VFX.WorldFinaleGate.StopFinalAreaProduction"/>'s
        /// own doc comment), so this is resolved from the map the same "position -&gt; zone -&gt; area
        /// index" way <see cref="MaxWorlds.Bosses.BigBermudaBoss.ResolveAreaIndex"/> does. 0 (unstamped)
        /// with no map registered or no zone at this position.</summary>
        private int ResolveAreaIndex()
        {
            MapData map = EnemyNavigation.Map;
            MapZone zone = map?.ZoneAt(transform.position.x, transform.position.z);
            return zone != null ? AreaAccumulationDirector.AreaIndexOf(zone.id) : 0;
        }

        private bool _destroyed;

        /// <summary>Whether this factory has been destroyed and dropped into the post-destruction
        /// trickle (MV-456) — distinct from <see cref="IsRunning"/>: a destroyed source keeps
        /// <c>_running</c> true and just switches <see cref="CurrentInterval"/> and the live cap to
        /// their reduced steady-state values.</summary>
        public bool IsDestroyed => _destroyed;

        /// <summary>This factory is gone but the area stays a renewable cell faucet (MV-456): drop to
        /// a slow steady trickle instead of stopping outright. Called once, from
        /// <see cref="MaxWorlds.Factories.MowerHutch.OnDestroyed"/>, after the death-throes surge — the
        /// surge still fires at the live cap; only this call, right after it, switches the cadence.</summary>
        public void EnterPostDestructionMode() => _destroyed = true;

        private bool _areaPaused;

        /// <summary>Pause/resume this shed's production (MV-456, generalised by MV-1093): it only
        /// produces while the player is actually standing in its own area — live or, once destroyed,
        /// trickling. <see cref="MaxWorlds.Arena.WorldRunner"/> drives this off the player's live
        /// position for EVERY built shed, so a handful of OTHER sheds several rooms back (alive or
        /// destroyed) can never eat into the field-wide <see cref="GlobalMaxLiveEnemies"/> cap the room
        /// the player is actually in depends on — and so a live shed somewhere Max isn't standing reads
        /// as dormant rather than as a threat he can't see or answer.</summary>
        public void SetAreaPaused(bool paused) => _areaPaused = paused;

        private bool _emissionGateOpen = true;

        /// <summary>MV-1295: the Hatchery Clam's own open/shut cycle — gates production exactly like
        /// <see cref="SetAreaPaused"/> already gates "Max isn't standing here", so a shut clam's mouth
        /// stays latched without touching <see cref="_running"/> (which <see cref="Stop"/> reserves for
        /// "dead for good"). A plain shed never calls this, so it stays permanently open.</summary>
        public void SetEmissionGateOpen(bool open) => _emissionGateOpen = open;

        /// <summary>Live count of one kind — lets a test prove the mix actually reaches the field.</summary>
        public int LiveCountOf(EnemyKind kind)
        {
            int n = 0;
            for (int i = 0; i < _live.Count; i++) if (_live[i].Kind == kind) n++;
            return n;
        }

        /// <summary>The authored steady-state interval, for the Settings panel's 100% reference
        /// (YT-170) — same pattern as <see cref="MaxWorlds.Factories.MowerHutch.AuthoredMax"/>.</summary>
        public float AuthoredSpawnIntervalMin => spawnIntervalMin;

        /// <summary>Current seconds-between-spawns. Read live every call, so a Settings-panel
        /// <see cref="DevTuning.SpawnInterval"/> pin takes effect on the very next check and always
        /// wins outright — Lee dialling in an exact number must never be silently sped past by
        /// escalation. Without that pin, MV-1093's flat <see cref="LiveSpawnIntervalAtZeroInvasion"/>→
        /// <see cref="LiveSpawnIntervalAtMaxInvasion"/> lerp applies for a live shed (one robot every
        /// 4.0 s at the run's start, shortening to one every 2.0 s at full Invasion Level escalation —
        /// replacing the old <see cref="spawnIntervalStart"/>→<see cref="spawnIntervalMin"/> ramp and
        /// the <see cref="DifficultyDirector.SpawnIntervalMultiplier"/> product outright, per Lee's
        /// "mower hutches produce robots way too infrequently" report), and
        /// <see cref="postDestructionSpawnIntervalMin"/> (MV-456, untouched) once destroyed.</summary>
        private const float LiveSpawnIntervalAtZeroInvasion = 4.0f;
        private const float LiveSpawnIntervalAtMaxInvasion = 2.0f;

        public float CurrentInterval =>
            DevTuning.SpawnInterval.HasValue
                ? DevTuning.SpawnInterval.Value
                : _destroyed
                    ? postDestructionSpawnIntervalMin
                    : Mathf.Lerp(LiveSpawnIntervalAtZeroInvasion, LiveSpawnIntervalAtMaxInvasion,
                        DifficultyDirector.Normalized);

        /// <summary>The authored steady-state production rate in robots/minute, for the Settings
        /// panel's reference default (YT-194) — same pattern as <see cref="AuthoredSpawnIntervalMin"/>.</summary>
        public float AuthoredProductionPerMinute => spawnIntervalMin > 0f ? 60f / spawnIntervalMin : 0f;

        private void Update() => Tick(Time.deltaTime);

        /// <summary>The per-frame production step (MV-1093), pulled out of <see cref="Update"/> with an
        /// explicit <paramref name="dt"/> — same "Tick(dt), not a bare Update()" shape as
        /// <see cref="DifficultyDirector.Tick"/>/<see cref="MaxWorlds.Factories.Replicator.TickConsumption"/>
        /// — so an EditMode test can drive many simulated seconds of production with no live Unity frame
        /// loop (EditMode never runs one) instead of being limited to whatever <see cref="Time.deltaTime"/>
        /// happens to read outside Play mode.</summary>
        public void Tick(float dt)
        {
            if (!_running) return;
            // MV-1093: only produce while Max stands in this shed's own area — live or post-destruction
            // trickle alike (MV-456's rule, generalised rather than kept as a destroyed-only special case).
            if (_areaPaused) return;
            if (!_emissionGateOpen) return; // MV-1295: a shut Hatchery Clam's mouth stays latched
            // MV-1093: nothing this area may emit — the door must stay shut, not cycle open and shut on
            // nothing (World 3's every shed, pre-fix: no composition, no fallback, WantsToEmit never
            // checked the cadence at all).
            if (!_areaCadence.HasAnyAuthored) return;
            _elapsed += dt;
            _timer += dt;
            if (_timer < CurrentInterval || _live.Count >= EffectiveMaxLiveEnemies || !GlobalHasRoom) return;

            // Wait for the door, WITHOUT resetting the timer (YT-108) — so the robot comes out on the
            // frame the door finishes opening, not a full interval after it. Holding the timer is
            // what makes the door read as the thing releasing them rather than a shutter that
            // happens to be up.
            if (_door != null && !_door.CanEmit) return;

            _timer = 0f;
            SpawnOne();
        }

        private void SpawnOne()
        {
            // Guarded here too, not just in Update: SpawnOne is also called from outside (the press-kit
            // director reflects it to populate a shot). A dead factory must not emit down ANY path.
            if (!_running) return;
            // MV-643: the area's own authored composition is law — an unconfigured/empty-composition
            // area emits nothing (AreaCadence warns once) rather than falling back to a global cadence
            // that could hand out a kind the area never authored.
            if (_areaCadence.TryNextKind(out EnemyKind kind)) SpawnKind(kind);
        }

        /// <summary>Force-spawns exactly <paramref name="count"/> robots of <paramref name="kind"/> at
        /// full health, bypassing the area's own cadence/composition AND the <see cref="_running"/>
        /// latch entirely (MV-706's Replicator: a box that never spawns on its own — <see cref="Stop"/>
        /// is called on it at build time — still has to emit the pair it doubles from). Still respects
        /// the live/global population caps <see cref="SpawnSurge"/> already does, so emitting into an
        /// already-crowded field never blows past them; a capped emission comes out short rather than
        /// silently over budget. <paramref name="noReplicateSeconds"/>, when positive, tags every robot
        /// this call emits <see cref="RobotEnemy.NoReplicate"/> for that long — the "fresh pair can't
        /// immediately walk back in" rule. Returns exactly the robots this call actually spawned (short
        /// of <paramref name="count"/> when a cap bites), so a caller like <see cref="MaxWorlds.Factories.Replicator"/>
        /// (MV-808) can place them itself instead of trusting wherever <see cref="SpawnKind"/> put them.
        /// <paramref name="ignorePerFactoryCap"/> (MV-817): a Replicator's emitted twins are not this
        /// factory's own production stream — <see cref="EffectiveMaxLiveEnemies"/> is an ordinary
        /// shed's own cap and has nothing to do with how many robots a box (whose own live count sits
        /// at 0 — it never spawns on its own) is allowed to hand back. True skips that per-factory check
        /// entirely; <see cref="GlobalHasRoom"/> — and with it the MV-809 reservation — still applies
        /// unconditionally, so this can never spawn past the field-wide budget. <paramref name="ignoreGlobalRoom"/>
        /// (MV-820): a Replicator's guaranteed first twin is never dropped for lack of room — consuming
        /// the robot that produced it already freed the field-wide budget by exactly one, so this call
        /// can bypass <see cref="GlobalHasRoom"/> too and never come back short.</summary>
        public List<RobotEnemy> SpawnExact(EnemyKind kind, int count, float noReplicateSeconds = 0f,
            bool ignorePerFactoryCap = false, bool ignoreGlobalRoom = false)
        {
            var spawned = new List<RobotEnemy>(count);
            for (int i = 0; i < count && (ignorePerFactoryCap || _live.Count < EffectiveMaxLiveEnemies)
                             && (ignoreGlobalRoom || GlobalHasRoom); i++)
            {
                // MV-828 D3: SpawnExact is exclusively how a Replicator emits its doubled twins — they
                // must land awake and attacking, never through the ordinary emergence walk into Dormant
                // (see SpawnKind's own asTwin branch).
                RobotEnemy e = SpawnKind(kind, asTwin: true);
                if (noReplicateSeconds > 0f) e.TagNoReplicate(noReplicateSeconds);
                spawned.Add(e);
            }
            return spawned;
        }

        /// <summary>
        /// Death-throes surge (YT-182): called once, at the instant this factory's health hits zero —
        /// BEFORE <see cref="Stop"/> latches production off for good, so it rides the same <c>_running</c>
        /// guard as every other spawn path rather than needing one of its own. A short burst emerges
        /// (and, on a roll, one Bruiser standing in as the "elite"), so breaking the source reads as a
        /// spike of danger, not the quietest moment in the fight.
        ///
        /// Burst size and elite chance scale with the Invasion Level (<see cref="DifficultyDirector.Normalized"/>)
        /// unless a Settings-panel override pins them flat — same contract as <see cref="CurrentInterval"/>'s
        /// <see cref="DevTuning.SpawnInterval"/> override. The loop still respects
        /// <see cref="EffectiveMaxLiveEnemies"/>: a factory already near its (possibly still-ramping)
        /// cap gets a smaller (or no) burst rather than blowing past it.
        /// </summary>
        public void SpawnSurge()
        {
            if (!_running) return;

            int burst = Mathf.RoundToInt(DevTuning.Or(DevTuning.DeathSurgeBurstSize,
                Mathf.Lerp(DeathSurgeBurstMin, DeathSurgeBurstMax, DifficultyDirector.Normalized)));
            float eliteChance = DevTuning.Or(DevTuning.DeathSurgeEliteChance,
                Mathf.Lerp(0f, DeathSurgeEliteChanceMax, DifficultyDirector.Normalized));

            bool eliteSpawned = false;
            for (int i = 0; i < burst && _live.Count < EffectiveMaxLiveEnemies && GlobalHasRoom; i++)
            {
                // At most one elite per surge — a wreck coughing up a single tough unit reads as a
                // beat; a wreck coughing up a wall of them reads as a bug. MV-643: the elite is the
                // TOUGHEST kind this area actually authors, never an unconditional Bruiser — an area
                // with nothing authored gets no elite (and, via TryNextKind below, no ordinary robot
                // either) rather than one invented out of the old global cadence.
                bool wantsElite = !eliteSpawned && eliteChance > 0f && Random.value < eliteChance;
                if (wantsElite && _areaCadence.TryToughestAuthoredKind(out EnemyKind eliteKind))
                {
                    SpawnKind(eliteKind);
                    eliteSpawned = true;
                }
                else if (_areaCadence.TryNextKind(out EnemyKind kind))
                {
                    SpawnKind(kind);
                }
            }
        }

        /// <summary>The shared spawn machinery: builds/pools, doors it out the mouth, and starts the
        /// emergence walk for one robot of the given <paramref name="kind"/>. <see cref="SpawnOne"/> is
        /// the timer-driven path (asks the mix what's next); <see cref="SpawnSurge"/> is the
        /// death-throes burst (picks the kind itself, so it can force in an elite). <paramref name="asTwin"/>
        /// (MV-828 D3): true only from <see cref="SpawnExact"/> — a Replicator's doubled twin skips the
        /// door/mouth emergence walk (and the Dormant beat it hands off into) entirely, landing awake
        /// and attacking exactly where <see cref="MaxWorlds.Factories.Replicator.PlaceAtOutRamp"/> puts
        /// it, never wandering off toward a doorway that isn't even where it emerged.</summary>
        private RobotEnemy SpawnKind(EnemyKind kind, bool asTwin = false)
        {
            // MV-1661: scaled by Area Threat (Max's modelled power + the challenge ramp) for the area this
            // spawner sits in - no longer by the time-based Invasion Level, which keeps spawn speed only.
            // The Settings panel's "Robot
            // health" knob (YT-194) is a separate, flat baseline applied first — the two compose
            // rather than fight, since WithHealthMultiplier leaves ContactDamage untouched.
            // MV-1278: resolved early (not at its old call site below) so the elite roll can use the
            // same value ResolveAreaIndex() would otherwise recompute a moment later — ResolveAreaIndex
            // is a pure read of this transform's position plus the live map, so hoisting it here changes
            // nothing about what it returns.
            int areaIndex = ResolveAreaIndex();

            EnemyArchetype archetype = EnemyArchetype.For(kind, _worldConfig)
                .WithHealthMultiplier(DevTuning.Or(DevTuning.RobotHealthMultiplier, DefaultRobotHealthMultiplier));
            // MV-1661: Area Threat of the area this spawner sits in (replaces the Invasion Level toughening)
            archetype = AreaThreat.Apply(archetype, _worldConfig, _worldIndex, areaIndex);
            if (EliteRoll.TryRoll(_worldConfig?.dials, kind, areaIndex, out EliteAffix rolledAffix))
                archetype = archetype.WithElite(rolledAffix);
            RobotEnemy e = Take(kind, archetype);

            // Out of the mouth, fanned, facing the way it's about to run. With a real door (YT-108)
            // the door decides which way that is — a robot leaving by a doorway on the west wall
            // cannot also be leaving toward a player standing east of it.
            Vector3 mouth = _door != null ? _door.OutwardDirection : ToTarget();
            float halfAngle = _door != null ? _door.FanHalfAngleDeg : mouthHalfAngle;
            Vector3 dir = FactoryMouth.ExitDirection(
                mouth, -transform.forward, _emitted++, halfAngle);

            // It APPEARS at the door and WALKS OUT to the exit point (YT-100). It used to appear at
            // the exit point already — a full body-length clear of the shed, out on the open lawn,
            // fully formed. Nothing was between it and the player at any instant, so there was no
            // frame in which it read as having come from the building; it read as switched on next
            // to it. Born in the doorway with the hutch still between it and the camera, walking
            // itself out, is the whole difference between a source and a spawn point.
            Vector3 exit = FactoryMouth.ExitPoint(
                transform.position, dir, spawnRadius, archetype.SpawnHeight);
            Vector3 door = FactoryMouth.DoorPoint(
                transform.position, dir, transform.lossyScale, archetype.ColliderRadius,
                spawnRadius, archetype.SpawnHeight);

            e.transform.position = door;
            e.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);

            // MV-1021: OnEnable -> ResetState re-enables this robot's CharacterController the instant
            // SetActive(true) returns, so a non-finite `door` or a degenerate lossyScale reaches PhysX's
            // create call right here if nothing stops it first — one of the three crash logs' own
            // stacks. Refused: this robot is not activated at all; it goes straight back to its pool
            // (same idiom OnEnemyDied uses) and this spawn is skipped rather than crashing the app.
            var cc = e.GetComponent<CharacterController>();
            if (!CharacterControllerSafety.CanCreate(e.transform, cc, out string spawnReason))
            {
                CharacterControllerSafety.LogRefusal("EnemySpawner.SpawnKind", e.gameObject.name,
                    spawnReason, door, e.transform.lossyScale);
                PushToPool(kind, e);
                return e;
            }

            e.gameObject.SetActive(true);
            e.SetAreaIndex(areaIndex); // MV-1122: see ResolveAreaIndex's own doc comment
            e.SetRangedDamageMultiplier(_worldConfig?.dials != null ? _worldConfig.dials.rangedDamageMultiplier : 1f);   // MV-1430

            // AFTER SetActive: OnEnable runs ResetState, which puts a pooled robot back into Chase.
            // Told to emerge first, it would be told to chase a frame later and step out of the door
            // by beelining at Max instead. MV-828 D3: a twin skips this altogether — it is already in
            // Chase from ResetState, and PlaceAtOutRamp overrides this door position a moment later
            // anyway, so there is nothing here for it to walk out of.
            if (!asTwin)
            {
                // MV-998: this robot must not come to rest right back at the mouth it just walked out
                // of — hand it a muster point (past the exit zone) alongside the exit point, so
                // TickEmerge walks it on there before it's allowed to go Dormant.
                Vector3 muster = ResolveMusterPoint(exit, dir, _emitted);
                e.BeginEmergence(exit, muster);
            }

            // Re-applied on every spawn, not just on creation: Unity drops an ignored collider pair
            // when the collider is disabled, and pooling disables it on every death (YT-74).
            LetThePlayerThrough(e.gameObject);

            _live.Add(e);
            return e;
        }

        /// <summary>
        /// Robots must never be able to WALL MAX IN (YT-74). They still collide with the world and
        /// with each other — so cover still breaks them up and they still jostle — but the player
        /// walks through their bodies. Contact damage is a distance check, not a collision, so they
        /// keep hurting him exactly as before; what they lose is the ability to pin him in a corner
        /// and hold him there while the rest of the swarm eats him.
        ///
        /// This is a rule about bodies, not about sizes: even correctly-sized robots can box a
        /// player in when a dozen of them converge, and being unable to move is never fun.
        /// </summary>
        private void LetThePlayerThrough(GameObject enemy)
        {
            if (_playerColliders == null || _playerColliders.Length == 0)
            {
                var p = GameObject.FindGameObjectWithTag("Player");
                if (p == null) return;
                _playerColliders = p.GetComponents<Collider>();   // CharacterController is a Collider
            }

            var enemyColliders = enemy.GetComponents<Collider>();
            foreach (var ec in enemyColliders)
            {
                if (ec == null) continue;
                foreach (var pc in _playerColliders)
                {
                    if (pc == null) continue;
                    Physics.IgnoreCollision(ec, pc, true);
                }
            }
        }

        private RobotEnemy Take(EnemyKind kind, in EnemyArchetype archetype)
        {
            if (_pools.TryGetValue(kind, out var pool) && pool.Count > 0)
            {
                // Re-stamp the pooled robot with THIS spawn's archetype (YT-181): the Invasion Level
                // means the archetype changes over the course of a run, and a pooled robot last built
                // when the level was low would otherwise keep carrying stale, softer stats forever.
                RobotEnemy pooled = pool.Pop();
                pooled.Apply(archetype);
                return pooled;
            }
            return CreateInstance(archetype);
        }

        /// <summary>Direction from the factory to Max — the way the stream flows. Zero if there's
        /// nobody to flow toward, which makes the mouth fall back to the factory's own front face.</summary>
        private Vector3 ToTarget()
        {
            if (_target == null) _target = target;
            if (_target == null)
            {
                var p = GameObject.FindGameObjectWithTag("Player");
                if (p != null) _target = p.transform;
            }
            return _target != null ? _target.position - transform.position : Vector3.zero;
        }

        /// <summary>
        /// The container the robots live in. It exists to CANCEL this spawner's own scale: the
        /// spawner rides on the Mower Hutch, whose body is a cube scaled (3, 2, 3), and anything
        /// parented to it inherits that. A 1.9 m bruiser spawned as a 5.7 m cube with a collider to
        /// match, and walled the player in (YT-74). Robots are authored in metres and must stay in
        /// metres, whatever they happen to be emitted from.
        /// </summary>
        private Transform Bodies()
        {
            if (_bodies == null)
            {
                var container = new GameObject("Robots").transform;
                if (_mobileRobotsRoot != null)
                {
                    // MV-1022: a static, non-moving parent — world position set explicitly to wherever
                    // this shed happens to be right now (its spawn-time mouth), not zeroed onto the root
                    // the way MakeMetreSpace zeroes onto a normal (stationary) parent, since the root
                    // itself sits at the map's own origin, not the shed's.
                    container.SetParent(_mobileRobotsRoot, false);
                    container.position = transform.position;
                    container.rotation = Quaternion.identity;
                    container.localScale = ParentScale.Unscale(_mobileRobotsRoot.lossyScale);
                }
                else
                {
                    ParentScale.MakeMetreSpace(container, transform);
                }
                _bodies = container;
            }
            return _bodies;
        }

        /// <summary>Builds one robot of the given kind. The body is the archetype's silhouette, and
        /// the CharacterController is sized to match what you can see — a controller multiplies its
        /// height/radius by the transform's scale, so a scaled body with a default controller fights
        /// a collider that is the wrong shape for it.</summary>
        private RobotEnemy CreateInstance(in EnemyArchetype a)
        {
            RobotEnemy e;
            if (prefab != null)
            {
                // Stats still differ, but both kinds wear the prefab's body. Fine while the prefab
                // is unset (the greybox path below is what ships); revisit when Phase C art lands
                // and each kind needs its own prefab.
                e = Instantiate(prefab, Bodies());
            }
            else
            {
                var go = GameObject.CreatePrimitive(
                    a.Shape == EnemyShape.Box ? PrimitiveType.Cube : PrimitiveType.Capsule);
                go.name = $"RobotEnemy {a.Kind} (stand-in)";
                go.transform.SetParent(Bodies(), false);   // metre space — see Bodies()
                go.transform.localScale = a.BodyScale;

                // MV-966: CreatePrimitive auto-attaches a BoxCollider/CapsuleCollider that nothing ever
                // removed — same idiom as MapRuntime.BuildFactory's own mobile-shed strip
                // (AreaAccumulationDirector.CreateInstance carries the identical fix). The
                // CharacterController below is meant to be the only collider a robot carries.
                var stray = go.GetComponent<Collider>();
                if (stray != null) Object.DestroyImmediate(stray);

                // MV-1021: go is active at this point (CreatePrimitive makes it so), and
                // AddComponent<CharacterController> on an active GameObject creates the native PhysX
                // controller synchronously — this is the exact call stack one of the three crash logs
                // named. Deactivating first defers that native create until this robot is actually
                // reactivated by EnemySpawner.SpawnKind's own guard below, so THIS call can never be the
                // one that hands PhysX a bad desc. Still validated and logged here (not just there) —
                // the ticket's own "validate the transform BEFORE adding" — so a bad Bodies()/BodyScale
                // at construction time leaves evidence even though SpawnKind's gate is what refuses it.
                go.SetActive(false);
                if (!CharacterControllerSafety.CanCreate(go.transform, null, out string createReason))
                {
                    CharacterControllerSafety.LogRefusal("EnemySpawner.CreateInstance", go.name,
                        createReason, go.transform.position, go.transform.lossyScale);
                }

                var cc = go.AddComponent<CharacterController>();
                // Undo the BODY's scale so the metres asked for are the metres you get. The parent
                // contributes nothing now, by construction.
                float lateral = Mathf.Max(a.BodyScale.x, a.BodyScale.z);
                cc.height = a.ColliderHeight / Mathf.Max(a.BodyScale.y, 1e-4f);
                cc.radius = a.ColliderRadius / Mathf.Max(lateral, 1e-4f);
                cc.center = Vector3.zero;   // primitives are centred on their origin

                e = go.AddComponent<RobotEnemy>();
            }

            // MV-350 diagnostic tag — see RobotSpawnSource. Stamped once, here, regardless of which
            // branch above built the instance.
            e.gameObject.AddComponent<RobotSpawnSource>().Mark($"EnemySpawner@{gameObject.name}");

            e.Apply(a);                 // stats/Kind — MUST land before RobotRig attaches (MV-535):
                                         // RobotRig.Awake() reads _enemy.Kind synchronously to build its
                                         // body, so attaching it before Apply() builds every robot as
                                         // the default Kind (Rusher).

            // MV-527: dressing moved here from RobotRigDirector's per-frame FindObjectsByType<RobotEnemy>
            // sweep — attached once, here, at the one place a NEW instance is actually built (a pooled
            // Take() reuses the same GameObject and skips CreateInstance entirely, so this never runs
            // twice for one robot). This is earlier than the old sweep ever ran, so the
            // [DefaultExecutionOrder(1000)] hack that used to guarantee the sweep saw a same-frame spawn
            // (MV-350) is no longer needed — nothing can render before CreateInstance returns.
            e.gameObject.AddComponent<RobotRig>();
            e.gameObject.AddComponent<RobotSkinDiagnostics>();
            e.Died += OnEnemyDied;
            e.gameObject.SetActive(false);
            return e;
        }

        private void OnEnemyDied(RobotEnemy e)
        {
            _live.Remove(e);
            PushToPool(e.Kind, e);
        }

        /// <summary>Shared with <see cref="OnEnemyDied"/> — MV-1021's SpawnKind guard reuses this same
        /// "back to its OWN pool" idiom for a robot whose reactivation was refused, so it's picked up on
        /// the next spawn of this kind (no leak) instead of sitting alive-but-unpooled.</summary>
        private void PushToPool(EnemyKind kind, RobotEnemy e)
        {
            if (!_pools.TryGetValue(kind, out var pool))
            {
                pool = new Stack<RobotEnemy>();
                _pools[kind] = pool;
            }
            pool.Push(e);
        }
    }
}
