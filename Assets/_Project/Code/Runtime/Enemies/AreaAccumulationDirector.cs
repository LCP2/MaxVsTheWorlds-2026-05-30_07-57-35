using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Save;
using MaxWorlds.VFX;

namespace MaxWorlds.Enemies
{
    /// <summary>
    /// Drives the gated arena's AMBIENT robot population (v0.5 recut spec §2, MV-242): the roaming
    /// crowd every one of the 10 areas carries regardless of a factory. The first time each area is
    /// entered, it queues that area's full population (<see cref="AreaPopulation.ComposeForArea"/> +
    /// <see cref="AreaPopulation.ToughSplitForArea"/>) into one field-wide <see cref="AreaSpawnQueue"/>
    /// and immediately releases everything that fits under the <c>maxActiveRobots</c> concurrent cap —
    /// the room's crowd is standing and active before the player can see it, not trickling in while
    /// they watch (MV-245). Only a roster that overflows the cap stays queued, releasing one at a time
    /// as active robots die (<see cref="Update"/>), the same as before.
    ///
    /// Entry is now GATE-event-driven (<see cref="EnterArea"/>, wired to each <see cref="AreaGate"/>'s
    /// <see cref="AreaGate.Opened"/> by <see cref="BackyardPath"/>): breaking a gate is what actually
    /// grants access to the next room, and it happens a few steps before the player walks through the
    /// doorway — exactly the window MV-245 needs to have the room populated ahead of arrival. This
    /// reverses MV-223/224's original call (position-based, "simpler and exactly as responsive") now
    /// that responsiveness alone is not what the ticket needs — position-crossing is kept in
    /// <see cref="Update"/> purely as a fallback for a zone entered without its gate ever firing
    /// (e.g. area 1, which nothing gates).
    ///
    /// A second, independent source from the three hutches: <see cref="EnemySpawner"/> keeps producing
    /// each factory's own local stream exactly as before (spec: "otherwise unchanged").
    /// </summary>
    [MaxWorlds.Core.PerfSection("robot")]
    public sealed class AreaAccumulationDirector : MonoBehaviour
    {
        /// <summary>Seconds between ambient releases — spaces overflow (over-the-cap) robots out as
        /// slots free, instead of dumping a whole area's death-freed backlog on the player at once.</summary>
        public const float ReleaseInterval = 0.35f;

        /// <summary>Kept clear of a room's walls so a robot never spawns inside geometry.</summary>
        private const float EdgeMargin = 3f;

        /// <summary>MV-937: how far past the zone Max is CURRENTLY tracked as standing in his raw
        /// position must sit before a crossing into a different, gate-linked zone is honoured. Standing
        /// exactly on the shared boundary between two rooms (a gantry doorway — World 2's a12/a11 deck,
        /// this ticket's own measured case) lets ordinary movement noise (measured: +/-0.1m) flip
        /// <see cref="MapData.ZoneAt(float,float,float)"/>'s raw answer every single frame; before this
        /// fix that flip advanced <see cref="_physicalArea"/> and fired <see cref="PlayerCrossedIntoArea"/>
        /// on every one of them, re-running the render gate's full ~30k-renderer pass plus a census
        /// re-record each time — the measured walking-only fps collapse (Lee, 2026-09-24: 0.6-1.8fps
        /// walking a12/a11's own decks vs ~7fps standing). A margin comfortably larger than the measured
        /// jitter, well inside a single room's own scale (10s of metres), so a genuine walk into a new
        /// room — whose own authored centre/spawn points sit far past any edge — is never delayed by
        /// this; only a position still hovering in the doorway itself is held back. See
        /// <see cref="StillNearZone"/>.</summary>
        private const float BoundaryStickyMargin = 0.5f;

        /// <summary>Minimum gap kept between a newly placed robot and any other already-active one, or
        /// a cover prop's footprint — placement retries rather than allowing an overlap.</summary>
        private const float PlacementSpacing = 1.5f;

        /// <summary>Candidate points tried for the ideal spot — clear of cover/robots AND outside the
        /// camera's view — before widening the search (see <see cref="MaxOffScreenAttempts"/>).</summary>
        private const int MaxPlacementAttempts = 12;

        /// <summary>Candidate points tried, ignoring cover/robot overlap, once <see cref="MaxPlacementAttempts"/>
        /// fails to find a spot that is both clear AND off-screen. Never popping into view matters more
        /// than a clean gap from cover or another robot (MV-273) — a robot briefly overlapping cover is
        /// a minor visual glitch; one materialising in front of the player is the bug this exists to
        /// prevent. Only once this ALSO fails (no off-screen point exists in the room at all) does
        /// placement fall back to whatever candidate was last tried.</summary>
        private const int MaxOffScreenAttempts = 24;

        /// <summary>Distinct distance-from-gate tiers a room's spawns cycle through (MV-324) — see
        /// <see cref="SpawnBias.StaggerBand"/>. Enough to break up a simultaneous-arrival mob without
        /// fragmenting a small room's far-side band into slivers.</summary>
        private const int StaggerBandCount = 5;

        /// <summary>How many of a fresh area's ambient spawns start concealed behind cover instead
        /// of joining the fight immediately (MV-363) — one small knot per qualifying room, not a
        /// blanket policy: "not every robot in an area should be hidden".</summary>
        private const int ConcealedGroupSize = 2;

        /// <summary>A room's total ambient population must be at least this before it spares a knot
        /// of robots the player never has to actively find — a 2-3 robot room reads as empty rather
        /// than staged if a third of it is hiding.</summary>
        private const int MinCompositionForConcealment = 4;

        [SerializeField] private RobotEnemy prefab;

        private MapData _map;
        private WorldConfig _worldCfg;
        private IReadOnlyList<CoverPiece> _cover = System.Array.Empty<CoverPiece>();
        private Transform _target;
        private Transform _bodies;
        private AreaSpawnQueue _queue;
        private readonly HashSet<int> _filledAreas = new HashSet<int>();
        private readonly Dictionary<int, int> _largeCountByArea = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _bruiserCountByArea = new Dictionary<int, int>();
        private readonly Dictionary<EnemyKind, Stack<RobotEnemy>> _pools = new Dictionary<EnemyKind, Stack<RobotEnemy>>();
        private Collider[] _playerColliders;
        private float _timer;

        /// <summary>Total Rushers this director has queued so far this run — enforces
        /// <see cref="RusherCap.PerLevel"/> (<see cref="RusherCap.Apply"/>). Reset in
        /// <see cref="Configure"/>, a fresh run.</summary>
        private int _rushersQueuedThisLevel;

        /// <summary>How many robots this director has placed in each area so far, keyed by area
        /// index. Feeds <see cref="SpawnBias.StaggerBand"/> so each one lands in a different
        /// distance-from-gate tier (MV-324). Per-area (MV-417), not a single running counter — an
        /// overflow robot released long after its own area was last filled must still continue that
        /// area's own stagger sequence, not whichever area happens to be filling right now. Seeded to
        /// 0 for an area in <see cref="FillArea"/> and advanced by <see cref="NextSpawnIndex"/> on
        /// every placement into it, instant-fill or later overflow alike.</summary>
        private readonly Dictionary<int, int> _spawnIndexByArea = new Dictionary<int, int>();

        /// <summary>Robots left to place concealed for the area currently being filled (MV-363) —
        /// decremented by <see cref="Spawn"/> as each one lands. Set fresh per area in
        /// <see cref="FillArea"/>; 0 for a room too small to spare a hidden knot.</summary>
        private int _concealedRemainingThisArea;

        /// <summary>Robots pre-placed for an area not yet entered (MV-514) — already standing at their
        /// authored <see cref="Garrison.SeedPositions"/>, dormant, the moment the PREVIOUS area was
        /// filled (see <see cref="PlacePendingGarrison"/>), awaiting <see cref="ActivateGarrisonFor"/>
        /// when this area's own gate actually breaks. Keyed by area; an area with none pending (no
        /// garrisonDensity, or reached without ever being pre-placed - e.g. area 1) has no entry, which
        /// is exactly what tells <see cref="ActivateGarrisonFor"/> to fall back to the old immediate
        /// <see cref="SeedGarrison"/> behaviour.</summary>
        private readonly Dictionary<int, List<RobotEnemy>> _pendingGarrisonByArea = new Dictionary<int, List<RobotEnemy>>();

        /// <summary>Areas whose garrison has already been given its MV-514 head start — guards
        /// <see cref="PlacePendingGarrison"/> so a given area is only ever pre-placed once, the same
        /// one-shot guarantee <see cref="_filledAreas"/> gives the rest of an area's population.</summary>
        private readonly HashSet<int> _garrisonPlacedAreas = new HashSet<int>();

        /// <summary>Which area each currently-active robot this director spawned was placed for (MV-417)
        /// — looked up in <see cref="OnEnemyDied"/> so <see cref="AreaSpawnQueue.ReportDestroyed(int)"/>
        /// frees the right area's slot, now that the cap is per-area rather than field-wide. Entries are
        /// added by <see cref="Spawn"/>/<see cref="SeedGarrison"/> and removed once reported.</summary>
        private readonly Dictionary<RobotEnemy, int> _areaByRobot = new Dictionary<RobotEnemy, int>();

        /// <summary>Consecutive placement failures (every candidate this pass read as on-screen) for one
        /// area (MV-417) — see <see cref="TryFindSpawnPoint"/>. Reset to 0 on any successful placement
        /// or door fallback; once it reaches <see cref="MaxConsecutivePlacementFailures"/> the next
        /// attempt for that area arrives through the door instead of deferring again.</summary>
        private readonly Dictionary<int, int> _consecutivePlacementFailuresByArea = new Dictionary<int, int>();

        /// <summary>How many release intervals (0.35 s each, ~1 s total) a single area is allowed to
        /// keep deferring a placement before it gives up finding an off-screen spot and arrives through
        /// the door instead (MV-417). A robot standing still in the far-side band the whole time would
        /// otherwise exhaust every candidate forever — arriving through a doorway reads as intentional;
        /// never spawning at all does not.</summary>
        private const int MaxConsecutivePlacementFailures = 3;

        /// <summary>The 1-based area the player is currently standing in (or last stood in, once past
        /// the final "area&lt;N&gt;" zone — the compost clearing does not advance it further).</summary>
        public int CurrentArea { get; private set; } = 1;

        /// <summary>Position-only tracking of the area Max is physically standing in, independent of
        /// <see cref="CurrentArea"/> — which <see cref="EnterArea"/> advances early, off the gate
        /// breaking, purely to give a room's population a head start (MV-245). <see cref="PlayerCrossedIntoArea"/>
        /// must NOT fire off that same early signal (MV-396: a sentinel cleared the instant a gate broke,
        /// before Max had actually walked through it), so this is tracked separately and only ever
        /// advances from the live <see cref="MapZone"/> under Max's feet in <see cref="Update"/>.</summary>
        private int _physicalArea = 1;

        /// <summary>Every value <see cref="_physicalArea"/> has ever taken, in order (MV-1002) — what
        /// <see cref="PredecessorOf"/> answers "which area did Max physically come from" out of,
        /// instead of the raw index arithmetic (<c>deathArea - 1</c>) that used to assume a world's
        /// area indices match its play order. Seeded to the starting area in <see cref="Configure"/>;
        /// appended to alongside every real change to <see cref="_physicalArea"/> (both the ordinary
        /// crossing in <see cref="Update"/> and the authoritative reset in <see cref="SetCurrentArea"/>
        /// — a death respawn is itself a real "where Max is now" fact for any death after it).</summary>
        private readonly List<int> _physicalAreaHistory = new List<int>();

        /// <summary>MV-887: the 1-based area <see cref="_physicalArea"/> currently reads — the area
        /// renderer gate's own starting point (<see cref="MaxWorlds.Arena.MapStaticBatchRoot"/>),
        /// read once at its own Start() rather than assuming "area1" the way <see cref="Configure"/>
        /// itself does, so the gate stays correct even if a future change ever starts Max somewhere
        /// else. Read-only: only <see cref="Update"/> and <see cref="SetCurrentArea"/> ever advance or
        /// rewind the physical tracker itself.</summary>
        public int PhysicalArea => _physicalArea;

        /// <summary>Fired the instant Max's actual position crosses into a new area — unlike
        /// <see cref="EnterArea"/> (gate-open-driven, ahead of the player for population purposes), this
        /// reflects where Max physically is right now. What <see cref="MaxWorlds.Arena.Sentinel.DestroyAllActive"/>
        /// subscribes to instead of <see cref="AreaGate.Opened"/> (MV-396).</summary>
        public event System.Action<int> PlayerCrossedIntoArea;

        /// <summary>MV-1065: the respawn predecessor of <paramref name="areaIndex"/> is a ROUTE-GRAPH
        /// answer, not a crossing-history one — <see cref="WorldConfig.InboundGateSourceIds"/>'s set of
        /// authored "from" areas for every gate leading into it (deck gates included). MV-1002's old
        /// approach (blindly taking whatever sat immediately before the LAST physical-history entry of
        /// <paramref name="areaIndex"/>) over-corrected: stepping ahead into the next area and
        /// retreating back re-logs a crossing into <paramref name="areaIndex"/> with THAT next area as
        /// its immediate predecessor, even though no authored gate runs that direction — which is
        /// exactly how a death respawn used to land one area past where Max actually died.
        ///
        /// Fix: scan <see cref="_physicalAreaHistory"/> backward (most recent first) and accept only a
        /// hit whose immediate predecessor is one of the authored inbound "from" areas — a mere
        /// backtrack through an already-open doorway never qualifies, since there is no authored gate
        /// running that direction, so the scan skips past it to the real crossing underneath. A world
        /// that routes through the SAME area twice via two genuinely different authored gates (World 2's
        /// a10/a11/a12 gantry-deck loop, World 3's branches) resolves to whichever one Max is CURRENTLY
        /// on — the most recent validated crossing, found first by this backward scan.
        ///
        /// Falls back to the first authored inbound gate (in <see cref="WorldConfig.gates"/>'s own
        /// order) when no history entry validates at all — e.g. a cold-boot RESUME straight into a
        /// mid-world checkpoint Max never actually walked to this session. Returns 0 ("unknown"/entry
        /// stub) when <paramref name="areaIndex"/> authors no inbound gate (area 1) or no world config
        /// is loaded.</summary>
        public int PredecessorOf(int areaIndex) => PredecessorOf(areaIndex, onDeck: (bool?)null);

        /// <summary>MV-1091: <paramref name="onDeck"/>-aware overload — where <paramref name="areaIndex"/>
        /// is an IN-PLACE-DECK area (<see cref="IsInPlaceDeckArea"/>: one area id carrying both a floor
        /// and a deck garrison, World 2's a10/a11/a12), only an inbound gate whose own level matches
        /// <paramref name="onDeck"/> is accepted as a predecessor. Without this, the backward scan above
        /// validated a candidate purely by "is this area SOME authored source of the death area", with
        /// no check that the matching gate's elevation agreed with how Max actually got there — so a
        /// floor-only retreat through an already-open doorway (a10 -&gt; a11 -&gt; back to a10, all on
        /// the floor) wrongly validated against a10's DECK gate (a11 is also a10's deck-gate source,
        /// g35, used much later on the descending gantry leg), and a death on the floor respawned a
        /// whole area further on than it died (Lee, device, World 2 REPLICATORS 8/41). The 1-arg overload
        /// is unchanged — every existing caller (<see cref="MaxWorlds.Arena.WorldRunner.ResumeCheckpoint"/>,
        /// MV-1002/MV-1065's own tests) keeps matching ANY level, which is still correct where the two
        /// visits are already told apart by crossing through genuinely different gates.</summary>
        public int PredecessorOf(int areaIndex, bool onDeck) => PredecessorOf(areaIndex, (bool?)onDeck);

        private int PredecessorOf(int areaIndex, bool? onDeck)
        {
            WorldArea target = _worldCfg?.AreaByIndex(areaIndex);
            if (target == null) return 0;

            int? levelFilter = onDeck.HasValue && IsInPlaceDeckArea(areaIndex) ? (onDeck.Value ? 1 : 0) : (int?)null;

            List<string> candidateFromIds = new List<string>(_worldCfg.InboundGateSourceIds(target.id, levelFilter));
            if (candidateFromIds.Count == 0) return 0;

            for (int i = _physicalAreaHistory.Count - 1; i >= 1; i--)
            {
                if (_physicalAreaHistory[i] != areaIndex) continue;
                int predecessorIndex = _physicalAreaHistory[i - 1];
                string predecessorId = _worldCfg.AreaByIndex(predecessorIndex)?.id;
                if (predecessorId != null && candidateFromIds.Contains(predecessorId)) return predecessorIndex;
            }

            return _worldCfg.Area(candidateFromIds[0])?.index ?? 0;
        }

        /// <summary>Robots this director currently considers live on the field.</summary>
        public int ActiveCount => _queue?.ActiveCount ?? 0;

        /// <summary>Robots still queued for the current (or a past) area, not yet released.</summary>
        public int QueuedCount => _queue?.QueuedCount ?? 0;

        /// <summary>Robots currently alive in ONE specific area (MV-1078) — unlike <see cref="ActiveCount"/>,
        /// which is field-wide and never reaches zero while an earlier area still has survivors. Scans
        /// <see cref="Object.FindObjectsByType{T}(FindObjectsInactive, FindObjectsSortMode)"/> rather
        /// than <see cref="RobotEnemy.Active"/> — same reasoning as <see cref="ParkByReach"/>'s own doc
        /// comment: <see cref="RobotEnemy.Active"/> is populated from <c>OnEnable</c>, which outside Play
        /// mode is never reliably invoked for a robot placed via <c>AddComponent</c>/pooling, so it stays
        /// empty for every EditMode test (confirmed by MV-1078's own finale-clean-up tests, which read 0
        /// for a real, alive garrison). What <see cref="MaxWorlds.VFX.WorldFinaleGate"/>'s own finale
        /// clean-up counts down.</summary>
        public int ActiveCountForArea(int areaIndex)
        {
            int count = 0;
            foreach (RobotEnemy r in RobotEnemy.All)   // MV-1493: registry (inactive included), not a scene-wide scan
                if (r != null && r.IsAlive && r.AreaIndex == areaIndex) count++;
            return count;
        }

        /// <summary>MV-1478: true once <paramref name="areaIndex"/>'s population has been queued/placed (its gate has opened or
        /// the area before it was entered) - before that the area holds no robots yet, and a Parts Cache must not read that as
        /// "cleared".</summary>
        public bool IsAreaFilled(int areaIndex) => _filledAreas.Contains(areaIndex);

        /// <summary>MV-1478: robots still queued (not yet on the field) for <paramref name="areaIndex"/>.</summary>
        public int QueuedForArea(int areaIndex) => _queue?.QueuedForArea(areaIndex) ?? 0;

        /// <summary>Drops everything still queued (not yet released) for <paramref name="areaIndex"/>
        /// without touching anything already active (MV-1078) — what a world's finale clean-up calls on
        /// its own final area the instant the Weapon Core is collected, so a shed/Replicator's own
        /// already-queued backlog can't keep topping the area up after production there is supposed to
        /// have stopped. Thin passthrough to <see cref="AreaSpawnQueue.RemoveQueued"/>, the same call
        /// <see cref="RestoreArea"/> already makes internally.</summary>
        public void DiscardQueuedForArea(int areaIndex) => _queue?.RemoveQueued(areaIndex);

        /// <summary>The large-robot count <see cref="FillArea"/> solved for 1-based
        /// <paramref name="areaIndex"/> (MV-375) — 0 if that area hasn't been filled yet (or was the
        /// empty entry room). <see cref="MaxWorlds.Pickups.PickupDirector"/> divides its authored
        /// per-area cell/part budget by this so the drop curve is a designed line instead of an
        /// emergent side effect of how many robots this area's population solver happened to place.</summary>
        public int LargeCountForArea(int areaIndex) =>
            _largeCountByArea.TryGetValue(areaIndex, out int count) ? count : 0;

        /// <summary>The Bruiser count <see cref="FillArea"/> solved for 1-based
        /// <paramref name="areaIndex"/> (MV-401) — 0 if that area hasn't been filled yet, or if it was
        /// solved/authored with no Bruisers at all (e.g. world1_config's Area 4 ranged-pressure room,
        /// which is Rusher+Gunner only). <see cref="MaxWorlds.Pickups.PickupDirector"/> counts this
        /// down as Bruisers in the current area die so it can drop the arena's one guaranteed part on
        /// the last one, instead of the old periodic every-N-kills trigger.</summary>
        public int BruiserCountForArea(int areaIndex) =>
            _bruiserCountByArea.TryGetValue(areaIndex, out int count) ? count : 0;

        /// <summary>The live world config this director solves composition against, once
        /// <see cref="ConfigureWorld"/> has been called — exposed so the Settings panel can show the
        /// World &amp; Difficulty dials' authored values as their 100% reference, the same way every
        /// other knob reads its authored default off a live object.</summary>
        public WorldConfig ActiveWorldConfig => _worldCfg;

        /// <summary>The 0-based world index this director was configured against (MV-921) — the world
        /// actually being PLAYED right now, as resolved once at run start by whichever caller built
        /// this director (<see cref="MaxWorlds.Arena.BackyardPath.Awake"/>). Kept here, alongside
        /// <see cref="ActiveWorldConfig"/>, so a consumer that already asks "which world am I in" via
        /// <see cref="ActiveWorldConfig"/> (e.g. <c>BossVictoryPayoff.IsFinalBossAreaDefeat</c>) has the
        /// same active-world concept available as a plain index too, rather than re-deriving it from a
        /// fresh, possibly-stale <c>SaveSlotData.WorldIndex</c> read of its own — the mismatch between
        /// those two readings (the world being played vs. the save's own furthest-progress marker) was
        /// MV-921's root cause. Defaults to 0 (World 1) until <see cref="ConfigureWorld"/> is called.</summary>
        public int ActiveWorldIndex { get; private set; }

        /// <summary>Wires this director to a built map and starts Area 1's population. Call once, right
        /// after <see cref="MapRuntime.Build"/>. <paramref name="cover"/> is the cover the same build
        /// actually placed — used so a robot is never spawned on top of a hedge or planter.</summary>
        public void Configure(MapData map, IReadOnlyList<CoverPiece> cover)
        {
            _map = map;
            _cover = cover ?? System.Array.Empty<CoverPiece>();
            _queue = new AreaSpawnQueue(
                Mathf.RoundToInt(DevTuning.Or(DevTuning.MaxActiveRobots, RobotCompositionTuning.DefaultMaxActiveRobots)),
                Mathf.RoundToInt(DevTuning.Or(DevTuning.GlobalRobotBudget, RobotCompositionTuning.DefaultGlobalRobotBudget)));
            _filledAreas.Clear();
            _largeCountByArea.Clear();
            _areaByRobot.Clear();
            _consecutivePlacementFailuresByArea.Clear();
            _pendingGarrisonByArea.Clear();
            _garrisonPlacedAreas.Clear();
            _rushersQueuedThisLevel = 0;
            CurrentArea = 1;
            _physicalArea = 1;
            _physicalAreaHistory.Clear();
            _physicalAreaHistory.Add(1);
            LastEnteredGateId = null;
            FillArea(1);
        }

        /// <summary>Feeds this director a live world config (MV-270): once set, <see cref="FillArea"/>
        /// sources an area's composition from the difficulty engine's own budget solver
        /// (<see cref="WorldConfig.SolveComposition"/>) instead of the old hand-tuned
        /// <see cref="AreaPopulation"/> formula — "drive its enemies through the difficulty engine"
        /// (World &amp; Difficulty Framework §5/§10 step 4). Call any time before the area in question
        /// is first filled; areas already filled are not retroactively re-composed.</summary>
        /// <param name="worldIndex">MV-921: the 0-based world this config was resolved for — see
        /// <see cref="ActiveWorldIndex"/>. Optional (defaults to World 1) so every pre-existing caller
        /// that only cares about composition/garrison behaviour keeps compiling unchanged.</param>
        public void ConfigureWorld(WorldConfig cfg, int worldIndex = 0)
        {
            _worldCfg = cfg;
            ActiveWorldIndex = worldIndex;
        }

        /// <summary>Grants a room's population a head start: called the instant the gate into it breaks
        /// (<see cref="AreaGate.Opened"/>), which is before the player has actually walked through the
        /// doorway. Idempotent — <see cref="FillArea"/> only ever queues a given area once, so a late
        /// position-crossing fallback call can never double-populate it.
        ///
        /// MV-524 part 2: also where a mid-run checkpoint is captured — the ticket's own choice of hook
        /// ("capture a checkpoint on area entry"). <see cref="SaveSystem.CaptureActiveCheckpoint"/> is a
        /// no-op with no active profile (capture/press-kit/perf-capture runs, tests), so this is safe to
        /// call unconditionally.
        ///
        /// MV-1096: <paramref name="gateId"/> is the specific gate (<see cref="MaxWorlds.Arena.BackyardPath.WireAreaGatesToPopulation"/>'s
        /// own wiring already knows which one broke) — recorded into <see cref="LastEnteredGateId"/>
        /// BEFORE the early-return guard below, since that guard exists only to keep this area's own
        /// population a one-shot and must never block a two-level area's SECOND gate (World 2's
        /// a10/a11/a12, floor then deck) from updating which gate Max most recently walked through.</summary>
        public void EnterArea(int areaIndex, string gateId = null)
        {
            if (!string.IsNullOrEmpty(gateId)) LastEnteredGateId = gateId;

            if (areaIndex <= CurrentArea)
            {
                // MV-1659: CurrentArea is a high-water mark, so a gate to a higher-numbered area opening
                // first (V17's a18 hub) left every lower area unfilled for good. Filled is tracked per
                // area: an unfilled area still fills here. FillArea is itself idempotent.
                if (areaIndex > 0 && !_filledAreas.Contains(areaIndex)) FillArea(areaIndex);
                return;
            }
            CurrentArea = areaIndex;
            FillArea(areaIndex);
            SaveSystem.CaptureActiveCheckpoint(areaIndex, ActiveWorldIndex, LastEnteredGateId);

            // MV-993: a forced telemetry row + flush right on entry, chasing the a20->a21 crossing hard
            // crash — see Bootstrap.RecordAreaEntry's own doc comment for why this can't wait for the
            // next scheduled once-a-second row. Same "no active recorder = no-op" contract as
            // CaptureActiveCheckpoint above, safe to call unconditionally.
            Bootstrap.RecordAreaEntry($"area{areaIndex}");
        }

        /// <summary>MV-1096: the id of the gate Max most recently, physically, walked through — see
        /// <see cref="EnterArea"/>. Null until the first one (area 1, which nothing gates) or when no
        /// world config is loaded. What <see cref="SaveSystem.CaptureActiveCheckpoint"/> is given both
        /// here and from <see cref="MaxWorlds.Arena.WorldRunner.CapturePauseCheckpoint"/>, so a save
        /// always carries the SAME answer to "which gate" regardless of which of the two triggers wrote
        /// it.</summary>
        public string LastEnteredGateId { get; private set; }

        /// <summary>The 1-based area number of an "area&lt;N&gt;" zone id, or 0 for anything else
        /// (the compost clearing, an unrecognised id, standing in the void). A caller that already has
        /// the <see cref="MapZone"/> itself should read <see cref="MapZone.AreaIndex"/> directly instead
        /// (MV-963) — this string overload (moved to <see cref="MapEnums.AreaIndexOf"/>) still allocates
        /// nothing, but a zone's own cached field skips the parse entirely.</summary>
        public static int AreaIndexOf(string zoneId) => MapEnums.AreaIndexOf(zoneId);

        /// <summary>True if <paramref name="to"/> is reachable from <paramref name="from"/> by an
        /// authored <see cref="MapLink"/> (MV-833) — area 0 (standing in the void, or an unrecognised
        /// zone) is never linked to anything, so a jump out of nothing is always refused rather than
        /// resolved by an empty-id link match.</summary>
        private bool IsLinkedArea(int from, int to)
        {
            if (from <= 0 || to <= 0 || _map == null) return false;
            return _map.AreLinked($"area{from}", $"area{to}");
        }

        /// <summary>MV-966, Change 1: every area index reachable from <paramref name="physicalArea"/>
        /// for parking purposes — itself, every area an authored <see cref="MapLink"/> joins to it
        /// (<see cref="IsLinkedArea"/>), and every area sharing a zone's exact footprint with one of
        /// those (a deck overlay and the floor it roofs, <see cref="MapZone.ShareFootprint"/>). The same
        /// "current + linked + footprint-sharing" active set <see cref="MaxWorlds.Arena.Map.MapStaticBatchRoot.ApplyAreaGate"/>
        /// already computes for renderer gating, generalised here to area indices for
        /// <see cref="ParkByReach"/>.</summary>
        private HashSet<int> ReachableAreas(int physicalArea)
        {
            var reachable = new HashSet<int> { physicalArea };
            if (_map?.zones == null) return reachable;

            var activeZones = new List<MapZone>();
            MapZone current = _map.Zone($"area{physicalArea}");
            if (current != null) activeZones.Add(current);

            foreach (MapZone z in _map.zones)
            {
                if (z == null || z.AreaIndex <= 0 || z.AreaIndex == physicalArea) continue;
                if (!IsLinkedArea(physicalArea, z.AreaIndex)) continue;
                reachable.Add(z.AreaIndex);
                activeZones.Add(z);
            }

            foreach (MapZone z in _map.zones)
            {
                if (z == null || z.AreaIndex <= 0 || reachable.Contains(z.AreaIndex)) continue;
                foreach (MapZone match in activeZones)
                {
                    if (!MapZone.ShareFootprint(z, match)) continue;
                    reachable.Add(z.AreaIndex);
                    break;
                }
            }

            return reachable;
        }

        /// <summary>MV-966, Change 1: parks (deactivates) every <see cref="RobotEnemy.IsResting"/> robot
        /// whose area isn't in <see cref="ReachableAreas"/> and unparks every one that now is —
        /// evaluated synchronously on every zone crossing (<see cref="SetCurrentArea"/>/<see cref="Update"/>),
        /// so a robot's own wake check never runs the same frame its area falls out of reach. Awake
        /// robots (mid-Chase, Search, Alert...) are left alone regardless of area — an already-engaged
        /// robot is never yanked off the field mid-pursuit. Scans <see cref="Object.FindObjectsByType{T}(FindObjectsInactive, FindObjectsSortMode)"/>
        /// rather than <see cref="RobotEnemy.Active"/> (same reasoning as <see cref="RestoreArea"/>):
        /// an already-parked robot is inactive, which <see cref="RobotEnemy.Active"/> never contains,
        /// and outside Play mode it is never populated at all.</summary>
        private HashSet<int> _reachableNow;

        /// <summary>MV-1493: true when <paramref name="areaIndex"/> is the area Max is in or one it links to (what
        /// <see cref="ParkByReach"/> last computed). Everything per-area that polls (a Parts Cache's census) runs only for these.
        /// True for every area before a map is configured (nothing computed yet).</summary>
        public bool IsAreaInReach(int areaIndex) => _reachableNow == null || _reachableNow.Contains(areaIndex);

        private void ParkByReach(int physicalArea)
        {
            if (_map == null) return;
            HashSet<int> reachable = ReachableAreas(physicalArea);
            _reachableNow = reachable;

            foreach (RobotEnemy robot in RobotEnemy.All)   // MV-1493: registry (inactive included), not a scene-wide scan
            {
                if (robot == null || !robot.IsAlive || !robot.IsResting) continue;
                robot.SetParked(!reachable.Contains(robot.AreaIndex));
            }
        }

        /// <summary>MV-937: true if (<paramref name="px"/>, <paramref name="pz"/>) sits within
        /// <paramref name="margin"/> of <paramref name="zone"/>'s own rectangular bounds — i.e. <paramref name="zone"/>'s
        /// footprint inflated by <paramref name="margin"/> on every side, exactly what
        /// <see cref="BoundaryStickyMargin"/>'s own doc describes as "still basically standing in the
        /// doorway". False (never sticky) for a null zone — a fresh <see cref="Configure"/> or an area
        /// the map doesn't recognise has nothing to hold a crossing back against.</summary>
        private static bool StillNearZone(MapZone zone, float px, float pz, float margin) =>
            zone != null &&
            px >= zone.XMin - margin && px <= zone.XMax + margin &&
            pz >= zone.ZMin - margin && pz <= zone.ZMax + margin;

        /// <summary>The last blocked area-tracker jump this director warned about (MV-833) — logged once
        /// per distinct (from, to) pair rather than every frame the player stands in the disallowed spot.</summary>
        private (int from, int to) _lastBlockedAreaJump;

        private void LogBlockedAreaJump(int from, int to)
        {
            if (_lastBlockedAreaJump.from == from && _lastBlockedAreaJump.to == to) return;
            _lastBlockedAreaJump = (from, to);
            Debug.LogWarning($"[AreaAccumulationDirector] blocked an area-tracker jump from area{from} to " +
                              $"area{to} — no MapLink joins them, so the tracker held at area{from}.");
        }

        /// <summary>Wipe <paramref name="areaIndex"/>'s live/queued robots and re-solve a fresh
        /// instance of its authored composition. Originally MV-427's "the arena Max died in fully
        /// resets" — MV-941 dropped the death call site (see <see cref="MaxWorlds.Arena.WorldRunner.Continue"/>'s
        /// own doc comment: a death must leave a still-destroyed robot destroyed, not hand it a fresh
        /// roster). The only live caller now is <see cref="MaxWorlds.Arena.WorldRunner.ResumeCheckpoint"/>,
        /// a Home-screen RESUME landing into a freshly-built scene, where "fully resets to the authored
        /// composition" is exactly correct — there is nothing else in that area yet. Every
        /// robot currently standing inside the area's zone bounds is <see cref="RobotEnemy.Despawn"/>'d
        /// (no kill credit, no loot — it was never defeated) rather than left to keep fighting a
        /// player who is no longer there; anything still queued but not yet released for this area is
        /// dropped too (<see cref="AreaSpawnQueue.RemoveQueued"/>), so the restored roster is never
        /// topped up on top of a stale backlog. Composition solving is a pure function of the area
        /// index (<see cref="WorldConfig.SolveComposition"/>/<see cref="AreaPopulation.ComposeForArea"/>),
        /// so re-running <see cref="FillArea"/> gives back the identical authored roster — only the
        /// "already filled" guard and this area's own spawn/concealment counters reset. A no-op for
        /// the entry stub or an unrecognised area (nothing to restore).
        ///
        /// Scans <see cref="Object.FindObjectsByType{T}(FindObjectsSortMode)"/> rather than
        /// <see cref="RobotEnemy.Active"/> (MV-417) — the latter is populated from <c>OnEnable</c>,
        /// which Unity does not invoke on a plain MonoBehaviour outside Play mode, so it stays empty for
        /// every EditMode test and this despawn pass would silently do nothing, leaving a restored
        /// area's old roster alive and its queue slots stuck occupied. Both enumerate the same live set
        /// at runtime, since every robot's <c>OnEnable</c> does run there.</summary>
        public void RestoreArea(int areaIndex)
        {
            if (areaIndex <= 0 || _map == null || _queue == null) return;

            MapZone zone = _map.Zone($"area{areaIndex}");
            if (zone == null) return;

            foreach (RobotEnemy robot in SceneScan.Find<RobotEnemy>(false))
            {
                if (robot == null || !robot.IsAlive) continue;
                Vector3 p = robot.transform.position;
                MapZone at = _map.ZoneAt(p.x, p.z);
                if (at != null && at.id == zone.id) robot.Despawn();
            }

            _queue.RemoveQueued(areaIndex);
            _filledAreas.Remove(areaIndex);
            FillArea(areaIndex);
        }

        /// <summary>MV-1096: the gate-identified RESUME's own population restore for
        /// <paramref name="areaIndex"/> — unlike <see cref="RestoreArea"/>, which always re-solves an
        /// area's WHOLE authored composition (every level at once), this restores ONLY
        /// <paramref name="level"/>'s own authored garrison (<see cref="WorldArea.GarrisonForVisit"/>)
        /// for an in-place-deck area (World 2's a10/a11/a12, <see cref="IsInPlaceDeckArea"/>) — the
        /// other level is left exactly as a fresh cold boot leaves it: either already cleared (behind
        /// Max, nothing to restore) or not yet reached (ahead of him, restored for real once its own
        /// gate breaks). An ordinary (non-in-place-deck) area ignores <paramref name="level"/> entirely
        /// and behaves exactly like <see cref="RestoreArea"/> — the distinction only exists for the
        /// shape this ticket fixes.</summary>
        public void RestoreAreaAtLevel(int areaIndex, int level)
        {
            if (areaIndex <= 0 || _map == null || _queue == null) return;
            if (!IsInPlaceDeckArea(areaIndex)) { RestoreArea(areaIndex); return; }

            WorldArea area = _worldCfg?.AreaByIndex(areaIndex);
            if (area == null) return;

            MapZone zone = _map.Zone($"area{areaIndex}");
            if (zone == null) return;

            foreach (RobotEnemy robot in SceneScan.Find<RobotEnemy>(false))
            {
                if (robot == null || !robot.IsAlive) continue;
                Vector3 p = robot.transform.position;
                MapZone at = _map.ZoneAt(p.x, p.z);
                if (at != null && at.id == zone.id) robot.Despawn();
            }

            _queue.RemoveQueued(areaIndex);
            _pendingGarrisonByArea.Remove(areaIndex);
            // Both guards set, same as an ordinary FillArea/PlacePendingGarrison completion — nothing
            // past this point ever re-seeds areaIndex again this session, the other level included: it
            // is either already cleared (behind Max) or still ahead of him, restored for real once he
            // actually reaches it.
            _filledAreas.Add(areaIndex);
            _garrisonPlacedAreas.Add(areaIndex);

            WorldGarrisonEntry[] entries = area.GarrisonForVisit(level);
            if (entries.Length == 0) return;

            _queue.FillExact(ComposeFromEntries(entries), areaIndex);

            Garrison.Seed[] slots = Garrison.SeedSlots(area, entries.Length, _worldCfg, level);
            for (int i = 0; i < slots.Length; i++)
            {
                if (!_queue.TryTakeForGarrison(areaIndex, slots[i].Kind, out EnemyKind kind)) break;

                EnemyArchetype archetype = EnemyArchetype.For(kind, _worldCfg)
                    .WithHealthMultiplier(DevTuning.Or(DevTuning.RobotHealthMultiplier, EnemySpawner.DefaultRobotHealthMultiplier));
                // MV-1661: Area Threat of the area this robot belongs to (replaces the Invasion Level toughening)
                archetype = AreaThreat.Apply(archetype, _worldCfg, ActiveWorldIndex, areaIndex);
                // MV-1321: the KEY elite always spawns elite, bypassing the chance roll AND the per-area
                // cap entirely — never falls through to the ordinary EliteRoll.TryRoll below.
                if (slots[i].CarriesKey)
                    archetype = archetype.WithElite(EliteRoll.RollAffixForced(_worldCfg?.dials, kind, areaIndex)).WithCarriesKey();
                else if (slots[i].ForceElite && EliteRoll.IsEligibleKind(kind))
                    archetype = archetype.WithElite(EliteRoll.RollAffixForced(_worldCfg?.dials, kind, areaIndex));
                else if (EliteRoll.TryRoll(_worldCfg?.dials, kind, areaIndex, out EliteAffix rolledAffix))
                    archetype = archetype.WithElite(rolledAffix);

                RobotEnemy e = Take(kind, archetype);
                Vector3 pos = slots[i].Position;
                // MV-697: pos.y already carries the deck height for a level-1 slot (0 for a floor one).
                pos.y += archetype.SpawnHeight;
                e.transform.position = pos;
                e.transform.rotation = Quaternion.identity;

                var cc = e.GetComponent<CharacterController>();
                if (!CharacterControllerSafety.CanCreate(e.transform, cc, out string reason))
                {
                    CharacterControllerSafety.LogRefusal("AreaAccumulationDirector.RestoreAreaAtLevel",
                        e.gameObject.name, reason, pos, e.transform.lossyScale);
                    PushToPool(kind, e);
                    continue;
                }

                e.gameObject.SetActive(true);
                e.SetLevel(slots[i].Level);
                e.SetSquad(slots[i].Squad, slots[i].Post, _worldCfg?.dials != null && _worldCfg.dials.squadTactics);
                e.SetBrightShots(_worldCfg?.dials != null && _worldCfg.dials.brightHostileProjectiles);   // MV-1428
                e.SetRangedDamageMultiplier(_worldCfg?.dials != null ? _worldCfg.dials.rangedDamageMultiplier : 1f);   // MV-1430
                if (slots[i].Level > 0) e.SetDeckFootprint(Garrison.DeckFootprints(area, _worldCfg));
                if (kind == EnemyKind.Lurker) e.SetGrates(pos, GrateWorldPositions(area, pos.y));
                _areaByRobot[e] = areaIndex;
                e.SetAreaIndex(areaIndex);

                // Same ordering requirement as SeedGarrison/PlacePendingGarrison: BeginDormant() after
                // SetActive(true), since OnEnable() runs ResetState() and would otherwise wipe it.
                e.BeginDormant(authoredSlot: true);

                LetThePlayerThrough(e.gameObject);
            }
        }

        /// <summary>The <see cref="DifficultyEngine.Composition"/> <paramref name="entries"/>' own
        /// authored kinds resolve to (MV-1096) — what <see cref="RestoreAreaAtLevel"/> fills the queue
        /// with before withdrawing each one back out via <see cref="AreaSpawnQueue.TryTakeForGarrison"/>,
        /// so this restore's live-cap bookkeeping stays correct even though nothing here goes through
        /// the ordinary ambient <see cref="FillArea"/> solve.</summary>
        private static DifficultyEngine.Composition ComposeFromEntries(WorldGarrisonEntry[] entries)
        {
            var c = new WorldComposition();
            foreach (WorldGarrisonEntry g in entries)
            {
                if (g == null || !EnemyKindNames.TryParse(g.kind, out EnemyKind kind)) continue;
                c.Add(kind);
            }
            return c.ToEngineComposition();
        }

        /// <summary>MV-951: strips every robot already standing in an area BEFORE
        /// <paramref name="checkpointAreaIndex"/> — both spawned (<see cref="FillArea"/>'s own instant
        /// release) and pre-placed dormant garrison (<see cref="PlacePendingGarrison"/>) — so a
        /// cold-boot RESUME into a later area never leaves those earlier, already-cleared areas
        /// populated behind the player. <see cref="Configure"/> always fills area 1 (and pre-places
        /// area 2's garrison) synchronously at scene Awake, before the Home screen even knows which
        /// slot — if any — is about to RESUME, so this runs as a separate cleanup pass once the
        /// checkpoint area is actually known, right before <see cref="RestoreArea"/> re-solves it.
        /// Every affected area is also marked filled (<see cref="_filledAreas"/>) so nothing ever
        /// re-populates it — Lee's rule: an area Max has already cleared never comes back, cold-boot
        /// RESUME included, the same guarantee <see cref="RestoreArea"/> itself already gives the
        /// checkpoint area. Call once, from <see cref="MaxWorlds.Arena.WorldRunner.ResumeCheckpoint"/>,
        /// before <see cref="RestoreArea"/>. A no-op below area 2 (nothing precedes area 1).</summary>
        public void ClearAreasBeforeCheckpoint(int checkpointAreaIndex)
        {
            if (checkpointAreaIndex <= 1 || _queue == null) return;

            var stale = new List<RobotEnemy>();
            foreach (KeyValuePair<RobotEnemy, int> kv in _areaByRobot)
                if (kv.Value < checkpointAreaIndex && !IsInPlaceDeckArea(kv.Value)) stale.Add(kv.Key);

            foreach (RobotEnemy robot in stale)
                if (robot != null) robot.Despawn();

            for (int area = 1; area < checkpointAreaIndex; area++)
            {
                // MV-1049: an in-place-deck area (a10/a11/a12 — ONE zone covers floor and deck alike,
                // MapData.IsOnDeck's own doc) is never actually "behind" Max just because its own INDEX
                // sits below the checkpoint's. World 2's own walkway (gates g32-g37) revisits a10/a11/
                // a12's deck AFTER a14/a15 — numerically lower indices, visited LATER. Wiping/pinning
                // them here (as every other, genuinely-monotonic area correctly is) despawned an
                // already-standing deck garrison the player hadn't reached yet and permanently starved
                // it (_filledAreas), end to end "no robots on the decks" for a cold-boot RESUME captured
                // anywhere at or past a14.
                if (IsInPlaceDeckArea(area)) continue;

                _queue.RemoveQueued(area);
                _pendingGarrisonByArea.Remove(area);
                _filledAreas.Add(area);
            }
        }

        /// <summary>True when <paramref name="areaIndex"/>'s own authored garrison mixes floor (level 0)
        /// and deck (level&gt;0) entries (MV-1049) — World 2's a10/a11/a12 shape, where a single area
        /// index is visited twice, at two different elevations, far apart in actual play order even
        /// though close together in index order. <see cref="ClearAreasBeforeCheckpoint"/>'s own
        /// index-ordered "already behind Max" assumption never holds for this shape.</summary>
        private bool IsInPlaceDeckArea(int areaIndex)
        {
            WorldArea area = _worldCfg?.AreaByIndex(areaIndex);
            if (area?.garrison == null) return false;

            bool sawFloor = false, sawDeck = false;
            foreach (WorldGarrisonEntry g in area.garrison)
            {
                if (g == null) continue;
                if (g.level > 0) sawDeck = true; else sawFloor = true;
                if (sawFloor && sawDeck) return true;
            }
            return false;
        }

        /// <summary>Establishes both <see cref="CurrentArea"/> and the physical-position tracker AT
        /// <paramref name="areaIndex"/> — called once, right after a death respawn places Max back in an
        /// earlier arena (MV-427), and once from a cold-boot RESUME landing mid-world
        /// (<see cref="MaxWorlds.Arena.WorldRunner.ResumeCheckpoint"/>, MV-909). Both callers are saying
        /// "this is where Max actually is now", unlike <see cref="EnterArea"/> and <see cref="Update"/>'s
        /// own position check, which own ORDINARY forward advancement and validate every step against
        /// <see cref="IsLinkedArea"/> — this is an authoritative reset, not a live per-frame crossing, so
        /// it is never refused.
        ///
        /// MV-909: previously this "only ever rewound" — correct for a death respawn, where both
        /// trackers are already at or past the death area, so the target is always lower. But a fresh
        /// <see cref="Configure"/> leaves both trackers at 1, and a RESUME straight into a mid-world
        /// checkpoint needs to RAISE them — the old rewind-only guard (<c>if (areaIndex &lt; tracker)</c>)
        /// made that a silent no-op, latching <see cref="_physicalArea"/> at 1 forever: the very next
        /// <see cref="Update"/> then read Max's real position as an unlinked jump from area1 and refused
        /// to advance, permanently pinning the render gate's active set at the entry room's neighbours —
        /// exactly the reported "whole area is blanked" regression.
        ///
        /// Clears any latched <see cref="_lastBlockedAreaJump"/> and re-fires
        /// <see cref="PlayerCrossedIntoArea"/> whenever the physical tracker actually changes (raise or
        /// rewind alike), so the render gate re-applies for wherever this landed, exactly as a live
        /// crossing would.</summary>
        public void SetCurrentArea(int areaIndex)
        {
            if (areaIndex <= 0) return;
            CurrentArea = areaIndex;

            if (areaIndex == _physicalArea) return;
            _physicalArea = areaIndex;
            _physicalAreaHistory.Add(areaIndex);
            _lastBlockedAreaJump = default;
            ParkByReach(areaIndex);
            PlayerCrossedIntoArea?.Invoke(areaIndex);
        }

        private void Update()
        {
            if (_map == null || _queue == null) return;
            if (_waveWakes.Count > 0) TickWaves(Time.deltaTime);   // MV-1658

            if (_target == null)
            {
                var p = GameObject.FindGameObjectWithTag("Player");
                if (p != null) _target = p.transform;
                if (_target == null) return;
            }

            // MV-697: level-aware — a same-footprint deck overlay resolves separately from the floor
            // it sits over once Max's feet actually read as "on the deck".
            MapZone zone = _map.ZoneAt(_target.position.x, _target.position.y, _target.position.z);
            int area = zone == null ? 0 : AreaIndexOf(zone.id);

            // The real, physical area-crossing signal (MV-396) — advances only off Max's own position,
            // never off a gate merely breaking. Sentinel.DestroyAllActive hangs off this, not EnterArea
            // below, so a deployed sentinel survives an open-but-uncrossed gate. MV-833: also refuses to
            // advance to an area that isn't actually linked (by a gate or deck gate) to the one Max is
            // physically in — the guard against a stray zone-resolution jump (or an as-yet-unbuilt map)
            // silently skipping the areas in between.
            //
            // MV-920: "advance" used to mean "area number went up" (`area > _physicalArea`), which
            // silently no-opped a live crossing into a LOWER-numbered but still-linked area — exactly
            // World 2's own a15->a12->a11->a10->a16 deck gantry (measured, MV-920 Jira comment), whose
            // authored area numbers count DOWN before going back up. The tracker latched at whichever
            // area it last raised to, so ApplyAreaGate never re-ran for the rest of the gantry and every
            // area past the freeze point kept whatever enabled/disabled state its renderers already had —
            // the reported "walking on an invisible deck". A live crossing is any change of area, raised
            // or lowered alike, same as the authoritative <see cref="SetCurrentArea"/> reset already
            // treats it (MV-909) — still refused if the two areas aren't actually linked, so a stray
            // zone-resolution jump is caught exactly as before.
            // MV-937: a raw crossing is suppressed while Max is still within BoundaryStickyMargin of the
            // zone he's CURRENTLY tracked as standing in — see StillNearZone's own doc for why. A genuine
            // walk into a new room is never delayed by this (its own centre-authored spawn/probe points
            // sit far outside any zone's own edge+margin), only a jitter astride a shared doorway is.
            if (area > 0 && area != _physicalArea && !StillNearZone(_map.Zone($"area{_physicalArea}"), _target.position.x, _target.position.z, BoundaryStickyMargin))
            {
                if (IsLinkedArea(_physicalArea, area))
                {
                    _physicalArea = area;
                    _physicalAreaHistory.Add(area);
                    ParkByReach(area);
                    PlayerCrossedIntoArea?.Invoke(area);
                }
                else
                {
                    LogBlockedAreaJump(_physicalArea, area);
                }
            }

            // Fallback only — the real trigger is EnterArea, fired off the gate that guards this zone.
            // Kept for area 1 (nothing gates it) and as a safety net should a gate event ever be missed.
            if (area > CurrentArea)
            {
                if (IsLinkedArea(CurrentArea, area))
                {
                    CurrentArea = area;
                    FillArea(area);
                }
                else
                {
                    LogBlockedAreaJump(CurrentArea, area);
                }
            }
            else if (area > 0 && area == _physicalArea && !_filledAreas.Contains(area))
            {
                // MV-1659: Max is physically standing in an area that never filled (CurrentArea had
                // already jumped past it). Fill it now, whatever order the gates opened in.
                FillArea(area);
            }

            // Overflow only, by now — FillArea already released everything a fresh room could fit
            // under its own area's cap. This is what lets the rest in as that area's live count drops,
            // spaced out rather than dumped all at once. Gated on the queue's own per-area cap AND its
            // GlobalBudget (MV-417, MV-612) — never on RobotEnemy.ActiveCount < EnemySpawner.GlobalMaxLiveEnemies,
            // a field-wide count that let a robot alive three rooms back starve the room the player is
            // standing in AND that OnEnable never populates outside Play mode, making it untestable here.
            _timer += Time.deltaTime;
            if (_timer < ReleaseInterval) return;
            _timer = 0f;

            if (_queue.TryRelease(out int releaseArea, out EnemyKind kind))
                Spawn(releaseArea, kind);
        }

        private void FillArea(int areaIndex)
        {
            if (areaIndex <= 0 || !_filledAreas.Add(areaIndex)) return;
            _spawnIndexByArea[areaIndex] = 0;
            _consecutivePlacementFailuresByArea[areaIndex] = 0;

            // The lead-in/entry room (area1's "Patio & Back Door") is where Max spawns — it must stay
            // empty so a fresh run has a safe beat to orient before meeting a robot (MV-256). Marked
            // filled above so nothing re-queues it later; just never queues anything into it now.
            MapZone zone = _map.Zone($"area{areaIndex}");
            if (zone != null && zone.Kind == ZoneKind.Entry)
            {
                // MV-514: even the empty entry stub gives the NEXT area's garrison its head start —
                // otherwise the very first gated room (area 2 in world1) would still pop its garrison
                // in only once its own gate broke, exactly the bug this ticket exists to fix.
                PlacePendingGarrison(areaIndex + 1);
                return;
            }

            int totalForArea;
            if (_worldCfg != null)
            {
                // MV-442 (Lee, 2026-08-19): an authored composition (MV-365) is queued exactly as
                // designed, all seven kinds, never trimmed — RusherCap only ever applies to a
                // dial-derived solve. _rushersQueuedThisLevel still advances by an authored area's
                // Rusher count either way, so a later dial-derived area is still capped correctly.
                // MV-1235: a blendWithDial composition's Rusher count IS a dial-derived solve (see
                // WorldComposition.IsAuthoredExclusive), so it must still take the ClampRusherCap
                // branch below, not this one.
                DifficultyEngine.Composition solved = _worldCfg.SolveComposition(areaIndex);
                bool authored = _worldCfg.AreaByIndex(areaIndex)?.composition?.IsAuthoredExclusive == true;
                DifficultyEngine.Composition composition = authored ? CountRushers(solved) : ClampRusherCap(solved);
                _largeCountByArea[areaIndex] = composition.LargeCount;
                _bruiserCountByArea[areaIndex] = composition.Bruiser;
                _queue.FillExact(composition, areaIndex);
                totalForArea = composition.TotalCount;
            }
            else
            {
                var (large, small) = AreaPopulation.ComposeForArea(areaIndex,
                    DevTuning.Or(DevTuning.StartLargeCount, RobotCompositionTuning.DefaultStartLargeCount),
                    DevTuning.Or(DevTuning.StartSmallCount, RobotCompositionTuning.DefaultStartSmallCount),
                    DevTuning.Or(DevTuning.AreaGrowthPct, RobotCompositionTuning.DefaultAreaGrowthPct),
                    DevTuning.Or(DevTuning.LargeToSmallRatio, RobotCompositionTuning.DefaultLargeToSmallRatio),
                    DevTuning.Or(DevTuning.LargeShareDriftPerArea, RobotCompositionTuning.DefaultLargeShareDriftPerArea));

                float heavyIntroArea = DevTuning.Or(DevTuning.HeavyIntroArea, RobotCompositionTuning.DefaultHeavyIntroArea);
                float bruteIntroArea = DevTuning.Or(DevTuning.BruteIntroArea, RobotCompositionTuning.DefaultBruteIntroArea);
                float toughSubstitutionPct = DevTuning.Or(DevTuning.ToughSubstitutionPct, RobotCompositionTuning.DefaultToughSubstitutionPct);

                _largeCountByArea[areaIndex] = large;
                var (bruiserCount, _, _) = AreaPopulation.ToughSplitForArea(
                    areaIndex, large, heavyIntroArea, bruteIntroArea, toughSubstitutionPct);
                _bruiserCountByArea[areaIndex] = bruiserCount;
                _queue.FillForArea(areaIndex, large, small, heavyIntroArea, bruteIntroArea, toughSubstitutionPct);
                totalForArea = large + small;
            }

            // MV-417: a garrison is placed synchronously, before and independent of the queue's own
            // cap — the only thing that can guarantee this room is populated the instant the player
            // walks into it, rather than depending on the queue/interval/cap timing lining up. Seeded
            // from THIS area's own just-queued composition (deducted from what's queued, not added on
            // top of it), so RestoreArea (which re-runs this same method) gets exactly the same
            // guarantee on a re-entry (MV-941: a Home-screen RESUME into a freshly-built scene, no
            // longer a death — a death leaves an area's robots untouched) that first entry does.
            //
            // MV-514: usually this garrison already exists — placed dormant back when the PREVIOUS
            // area was filled (see PlacePendingGarrison) — so ActivateGarrisonFor just wakes and
            // toughens it instead of creating it fresh. Falls back to the original immediate
            // SeedGarrison when nothing was pre-placed (area 1, or a RestoreArea re-fill).
            ActivateGarrisonFor(areaIndex, _worldCfg?.AreaByIndex(areaIndex));

            // MV-363: a big enough room spares a small knot of robots to start concealed behind
            // cover instead of joining the fight the instant it fills — see Spawn() and
            // ConcealedSpawnPointInArea(). One knot per room, not a blanket policy. MV-603: each
            // member wakes purely off its own AmbushWake tick now — there is no group wiring left to
            // wake the rest of the knot early.
            _concealedRemainingThisArea = totalForArea >= MinCompositionForConcealment ? ConcealedGroupSize : 0;

            // Instantly, not paced — this room's population must already be standing by the time the
            // player can see it (MV-245). Targeted at this area specifically (MV-417) rather than plain
            // FIFO release, so a stale backlog left over from an area the player has already passed
            // can't sit ahead of the room just filled. Only what does not fit under this area's own cap
            // stays queued; a placement that can't find a legal spot this tick requeues itself and stops
            // the loop rather than spinning on the same entry (see Spawn/TryFindSpawnPoint).
            while (_queue.TryReleaseArea(areaIndex, out EnemyKind kind))
            {
                if (!Spawn(areaIndex, kind)) break;
            }

            // MV-514: NOW that this area's own composition is solved and queued (and, for a dial-derived
            // area, this area's own Rusher-cap running total has already advanced) — give the NEXT area's
            // garrison its head start. Deliberately last, not first: PlacePendingGarrison must never
            // solve a later area's composition before this one's own has been counted, or the cumulative
            // Rusher cap would clamp areas out of their true chronological order.
            PlacePendingGarrison(areaIndex + 1);
        }

        /// <summary>Gives <paramref name="areaIndex"/>'s garrison a head start the moment the area
        /// BEFORE it is filled (MV-514): placed and visible right away, at the exact same
        /// <see cref="Garrison.SeedPositions"/> spots <see cref="ActivateGarrisonFor"/> always used, but
        /// held <see cref="RobotEnemy.BeginDormant"/> — no movement, no aggro, no firing — and, because
        /// nothing here touches <see cref="_queue"/>, no contribution to the live-enemy cap either. This
        /// is the fix: previously a garrison was placed (and toughened) only once THIS area's own gate
        /// broke, so it visibly popped into existence in a room the player could already see through the
        /// still-closed gate (Lee, 2026-08-21, reproduced in area 2).
        ///
        /// Deliberately does not solve or queue this area's ambient composition (that stays exactly
        /// where it always was, in <see cref="FillArea"/>, at gate-break time) — only which KINDS the
        /// garrison's own <see cref="Garrison.SeedCount"/> slots will be, previewed on a throwaway
        /// <see cref="AreaSpawnQueue"/> using this area's own composition solved read-only (never
        /// mutating <see cref="_rushersQueuedThisLevel"/>: that must only ever advance once per area,
        /// which <see cref="FillArea"/> still does, later, for real). Toughness is deliberately NOT
        /// applied yet — <see cref="ActivateGarrisonFor"/> re-applies it with whatever
        /// <see cref="DifficultyDirector.ToughnessMultiplier"/> is live at the moment this area's own
        /// gate actually breaks, not the one in effect back when this merely ran (MV-514's trap: freezing
        /// it here would silently ease every area after the first as the run escalates).</summary>
        private void PlacePendingGarrison(int areaIndex)
        {
            if (areaIndex <= 0 || !_garrisonPlacedAreas.Add(areaIndex)) return;
            if (_worldCfg == null) return;   // legacy (no world config) path never garrisons ahead of time

            WorldArea area = _worldCfg.AreaByIndex(areaIndex);
            if (area == null) return;   // past the world's own end (e.g. the area after the boss room)

            MapZone zone = _map.Zone($"area{areaIndex}");
            if (zone != null && zone.Kind == ZoneKind.Entry) return;   // the empty lead-in room never garrisons

            int seedCount = Garrison.SeedCount(areaIndex, _worldCfg);
            if (seedCount <= 0) return;

            DifficultyEngine.Composition solved = _worldCfg.SolveComposition(areaIndex);
            // MV-1235: a blendWithDial composition's Rusher count IS a dial-derived solve, so it must
            // still take the RusherCap.Apply preview branch below, not the unclamped one.
            bool authored = area.composition?.IsAuthoredExclusive == true;
            // Read-only preview of the same clamp FillArea will apply for real later — Apply() itself
            // mutates nothing (see RusherCap's own doc comment), so calling it here is safe; only
            // ClampRusherCap/CountRushers (which advance _rushersQueuedThisLevel) are ever allowed to
            // run for a given area more than the one time FillArea does it.
            DifficultyEngine.Composition preview = authored ? solved : RusherCap.Apply(solved, _rushersQueuedThisLevel);

            var previewQueue = new AreaSpawnQueue(1);
            previewQueue.FillExact(preview, areaIndex);

            Garrison.Seed[] slots = Garrison.SeedSlots(area, seedCount, _worldCfg);
            var pending = new List<RobotEnemy>(slots.Length);

            // MV-966, Change 2: this garrison's own area is usually still several rooms ahead of
            // wherever Max is actually standing right now (that's the whole point of the MV-514 head
            // start) — computed once, outside the loop, since every slot below shares the same
            // areaIndex.
            bool reachableNow = ReachableAreas(_physicalArea).Contains(areaIndex);

            // MV-1658: resolve every slot's kind first, then deal robots to positions gate-side-first.
            var takenKinds = new EnemyKind[slots.Length];
            int takenCount = 0;
            while (takenCount < slots.Length &&
                   previewQueue.TryTakeForGarrison(areaIndex, slots[takenCount].Kind, out takenKinds[takenCount]))
                takenCount++;
            int[] posOf = Garrison.GateSideAssignment(slots, takenKinds, takenCount, GarrisonEntryPoint(areaIndex));

            for (int i = 0; i < takenCount; i++)
            {
                EnemyKind kind = takenKinds[i];
                Garrison.Seed posSlot = slots[posOf[i]];

                EnemyArchetype archetype = EnemyArchetype.For(kind, _worldCfg)
                    .WithHealthMultiplier(DevTuning.Or(DevTuning.RobotHealthMultiplier, EnemySpawner.DefaultRobotHealthMultiplier));
                // MV-1661: a pre-placed next-area garrison robot takes ITS OWN area's Area Threat, not the area Max stands in.
                archetype = AreaThreat.Apply(archetype, _worldCfg, ActiveWorldIndex, areaIndex);
                // MV-1321: see RestoreAreaAtLevel's own identical comment above.
                if (slots[i].CarriesKey)
                    archetype = archetype.WithElite(EliteRoll.RollAffixForced(_worldCfg?.dials, kind, areaIndex)).WithCarriesKey();
                else if (slots[i].ForceElite && EliteRoll.IsEligibleKind(kind))
                    archetype = archetype.WithElite(EliteRoll.RollAffixForced(_worldCfg?.dials, kind, areaIndex));
                else if (EliteRoll.TryRoll(_worldCfg?.dials, kind, areaIndex, out EliteAffix rolledAffix))
                    archetype = archetype.WithElite(rolledAffix);

                RobotEnemy e = Take(kind, archetype);
                Vector3 pos = posSlot.Position;
                // MV-697: pos.y already carries the deck height for a level-1 slot (0 for a floor one),
                // so this ADDS the archetype's own ground clearance rather than replacing the Y outright.
                pos.y += archetype.SpawnHeight;
                e.transform.position = pos;
                e.transform.rotation = Quaternion.identity;

                // MV-1021: SetActive(true) re-creates the native PhysX controller for this robot's
                // already-enabled CharacterController. Refused: not activated at all — back to its own
                // pool, and this garrison slot is skipped rather than crashing the app.
                var placeCc = e.GetComponent<CharacterController>();
                if (!CharacterControllerSafety.CanCreate(e.transform, placeCc, out string placeReason))
                {
                    CharacterControllerSafety.LogRefusal("AreaAccumulationDirector.PlacePendingGarrison",
                        e.gameObject.name, placeReason, pos, e.transform.lossyScale);
                    PushToPool(kind, e);
                    continue;
                }

                e.gameObject.SetActive(true);
                e.SetLevel(posSlot.Level);
                e.SetSquad(slots[i].Squad, slots[i].Post, _worldCfg?.dials != null && _worldCfg.dials.squadTactics);
                e.SetBrightShots(_worldCfg?.dials != null && _worldCfg.dials.brightHostileProjectiles);   // MV-1428
                e.SetRangedDamageMultiplier(_worldCfg?.dials != null ? _worldCfg.dials.rangedDamageMultiplier : 1f);   // MV-1430
                if (posSlot.Level > 0) e.SetDeckFootprint(Garrison.DeckFootprints(area, _worldCfg));
                // MV-688: wired BEFORE BeginDormant() (which routes a Lurker into BeginSubmerged) — it
                // needs its home/area grates to already be set for the initial hidden state to be correct.
                if (kind == EnemyKind.Lurker) e.SetGrates(pos, GrateWorldPositions(area, pos.y));
                _areaByRobot[e] = areaIndex;
                e.SetAreaIndex(areaIndex); // MV-820: Replicator queueing's own eligibility filter

                // BeginDormant() must run AFTER SetActive(true): OnEnable() calls ResetState(), which
                // would otherwise stamp this robot back to a fresh Chase state.
                // MV-1027: authoredSlot true — this is Lee's own Garrison.SeedPositions slot, so the
                // MV-998 exit-zone rule must never re-route it off the spot he drew.
                e.BeginDormant(authoredSlot: true);

                // MV-966, Change 2: parked immediately rather than left active-and-ticking until the
                // next zone crossing sweeps it — a whole area's garrison (up to 102 robots, World 2's
                // a16) otherwise sits fully awake-priced for however long it takes Max to walk close
                // enough for a crossing to ever re-evaluate it.
                if (!reachableNow) e.SetParked(true);

                pending.Add(e);

                LetThePlayerThrough(e.gameObject);
            }

            if (pending.Count > 0) _pendingGarrisonByArea[areaIndex] = pending;
        }

        /// <summary>Retoughens <paramref name="areaIndex"/>'s pre-placed garrison (see
        /// <see cref="PlacePendingGarrison"/>) the moment this area's own gate breaks, using whatever
        /// <see cref="DifficultyDirector.ToughnessMultiplier"/> is live RIGHT NOW — never the one that
        /// was live back when the garrison was merely placed (MV-514). Wakes it in three waves (MV-1658, reversing MV-656): fast
        /// now, medium after <see cref="MediumWaveDelay"/>, slow after <see cref="SlowWaveDelay"/>. Still drains
        /// <see cref="AreaSpawnQueue.TryTakeForGarrison"/> once per pre-placed member, exactly as the
        /// immediate-placement path always did, so this area's live-cap accounting stays correct even
        /// though the robot itself already existed. Falls back to the original <see cref="SeedGarrison"/>
        /// (solve, place and toughen immediately) when nothing was pre-placed for this area — area 1
        /// (nothing precedes it) or a <see cref="RestoreArea"/> re-fill (MV-941: a Home-screen RESUME
        /// re-entry now, not a death — a death no longer re-fills anything).</summary>
        private void ActivateGarrisonFor(int areaIndex, WorldArea area)
        {
            if (!_pendingGarrisonByArea.TryGetValue(areaIndex, out List<RobotEnemy> pending))
            {
                SeedGarrison(areaIndex, area);
                return;
            }
            _pendingGarrisonByArea.Remove(areaIndex);

            foreach (RobotEnemy e in pending)
            {
                if (!_queue.TryTakeForGarrison(areaIndex, out _)) break;

                if (e == null || !e.IsAlive)
                {
                    // Splash/AoE reached a dormant member before this area's gate ever broke - the
                    // queue slot just drained above must not leak as a permanently phantom "active" one.
                    _queue.ReportDestroyed(areaIndex);
                    continue;
                }

                EnemyArchetype archetype = EnemyArchetype.For(e.Kind, _worldCfg)
                    .WithHealthMultiplier(DevTuning.Or(DevTuning.RobotHealthMultiplier, EnemySpawner.DefaultRobotHealthMultiplier));
                // MV-1661: Area Threat of the area this robot belongs to (replaces the Invasion Level toughening)
                archetype = AreaThreat.Apply(archetype, _worldCfg, ActiveWorldIndex, areaIndex);
                e.Retoughen(archetype);
                // MV-1658 (reverses MV-656, Lee-approved): a gate break now wakes the pre-placed garrison in
                // three waves - fast tier now, medium after MediumWaveDelay, slow after SlowWaveDelay. A robot
                // its own AmbushWake check already woke stays awake (Activate is idempotent). SeedGarrison's
                // members (area 1 / RestoreArea) still wake only through their own check.
                switch (Garrison.TierOf(e.Kind))
                {
                    case Garrison.Tier.Fast: WakeForWave(e); break;
                    case Garrison.Tier.Medium: _waveWakes.Add((e, MediumWaveDelay)); break;
                    case Garrison.Tier.Slow: _waveWakes.Add((e, SlowWaveDelay)); break;
                }
            }
        }

        /// <summary>MV-1658: seconds after a gate breaks before the area's medium / slow tier wake.</summary>
        public const float MediumWaveDelay = 2.0f;
        public const float SlowWaveDelay = 4.0f;

        private readonly List<(RobotEnemy robot, float remaining)> _waveWakes = new List<(RobotEnemy, float)>();

        private static void WakeForWave(RobotEnemy e)
        {
            if (e == null || !e.IsAlive) return;
            e.SetParked(false);   // a parked (inactive) garrison member must be brought back before it can wake
            e.Activate(wakeSquad: false);
        }

        /// <summary>MV-1658: advances the pending medium/slow wave wakes by <paramref name="dt"/> seconds.
        /// Called from Update; public so EditMode can drive the clock deterministically.</summary>
        public void TickWaves(float dt)
        {
            for (int i = _waveWakes.Count - 1; i >= 0; i--)
            {
                (RobotEnemy robot, float remaining) = _waveWakes[i];
                remaining -= dt;
                if (remaining > 0f) { _waveWakes[i] = (robot, remaining); continue; }
                _waveWakes.RemoveAt(i);
                WakeForWave(robot);
            }
        }

        /// <summary>MV-1658: where Max enters <paramref name="areaIndex"/> - the entering gate's position, or for
        /// area 1 (no entry gate) Max's spawn point. Straight-line distance from here orders the garrison.</summary>
        private Vector3 GarrisonEntryPoint(int areaIndex)
        {
            if (_map == null) return Vector3.zero;
            string zoneId = $"area{areaIndex}";
            if (_map.links != null)
            {
                foreach (MapLink link in _map.links)
                {
                    if (link == null || link.to != zoneId) continue;
                    MapZone from = _map.Zone(link.from);
                    if (from != null && from.AreaIndex >= areaIndex) continue;   // an exit gate, not the way in
                    MapEntity gate = _map.Entity(link.gate);
                    if (gate != null) return new Vector3(gate.x, 0f, gate.z);
                }
            }
            MapEntity spawn = _map.Entity("spawn");
            return spawn != null ? new Vector3(spawn.x, 0f, spawn.z) : Vector3.zero;
        }

        /// <summary>Places <see cref="Garrison.SeedCount"/> robots from <paramref name="areaIndex"/>'s
        /// just-queued composition at <see cref="Garrison.SeedPositions"/> — authored, deterministic
        /// positions, standing there already rather than popping in (MV-269/MV-417). Bypasses the
        /// queue's concurrent cap entirely via <see cref="AreaSpawnQueue.TryTakeForGarrison"/>: a
        /// garrison must be guaranteed present regardless of whatever cap/timing state the ambient
        /// top-up queue happens to be in. A no-op without a live world config (no <see cref="WorldArea"/>
        /// to read <c>garrisonDensity</c>/positions from) or when <paramref name="area"/> is null (area
        /// never filled / unrecognised).
        ///
        /// MV-478: every robot this places starts <see cref="RobotEnemy.BeginDormant"/> — each one
        /// wakes purely off its own <c>AmbushWake</c> tick (MV-603 retired the shared-group chain-wake
        /// that used to pop the whole ring the instant one member was seen).</summary>
        private void SeedGarrison(int areaIndex, WorldArea area)
        {
            if (_worldCfg == null || area == null) return;

            int seedCount = Garrison.SeedCount(areaIndex, _worldCfg);
            if (seedCount <= 0) return;

            Garrison.Seed[] slots = Garrison.SeedSlots(area, seedCount, _worldCfg);
            // MV-1658: same gate-side dealing as PlacePendingGarrison (area 1: from Max's spawn point).
            var takenKinds = new EnemyKind[slots.Length];
            int takenCount = 0;
            while (takenCount < slots.Length &&
                   _queue.TryTakeForGarrison(areaIndex, slots[takenCount].Kind, out takenKinds[takenCount]))
                takenCount++;
            int[] posOf = Garrison.GateSideAssignment(slots, takenKinds, takenCount, GarrisonEntryPoint(areaIndex));

            for (int i = 0; i < takenCount; i++)
            {
                EnemyKind kind = takenKinds[i];
                Garrison.Seed posSlot = slots[posOf[i]];

                EnemyArchetype archetype = EnemyArchetype.For(kind, _worldCfg)
                    .WithHealthMultiplier(DevTuning.Or(DevTuning.RobotHealthMultiplier, EnemySpawner.DefaultRobotHealthMultiplier));
                // MV-1661: Area Threat of the area this robot belongs to (replaces the Invasion Level toughening)
                archetype = AreaThreat.Apply(archetype, _worldCfg, ActiveWorldIndex, areaIndex);
                // MV-1321: see RestoreAreaAtLevel's own identical comment above.
                if (slots[i].CarriesKey)
                    archetype = archetype.WithElite(EliteRoll.RollAffixForced(_worldCfg?.dials, kind, areaIndex)).WithCarriesKey();
                else if (slots[i].ForceElite && EliteRoll.IsEligibleKind(kind))
                    archetype = archetype.WithElite(EliteRoll.RollAffixForced(_worldCfg?.dials, kind, areaIndex));
                else if (EliteRoll.TryRoll(_worldCfg?.dials, kind, areaIndex, out EliteAffix rolledAffix))
                    archetype = archetype.WithElite(rolledAffix);

                RobotEnemy e = Take(kind, archetype);
                Vector3 pos = posSlot.Position;
                // MV-697: pos.y already carries the deck height for a level-1 slot (0 for a floor one),
                // so this ADDS the archetype's own ground clearance rather than replacing the Y outright.
                pos.y += archetype.SpawnHeight;
                e.transform.position = pos;
                e.transform.rotation = Quaternion.identity;

                // MV-1021: same guard as PlacePendingGarrison — see its own comment.
                var seedCc = e.GetComponent<CharacterController>();
                if (!CharacterControllerSafety.CanCreate(e.transform, seedCc, out string seedReason))
                {
                    CharacterControllerSafety.LogRefusal("AreaAccumulationDirector.SeedGarrison",
                        e.gameObject.name, seedReason, pos, e.transform.lossyScale);
                    PushToPool(kind, e);
                    continue;
                }

                e.gameObject.SetActive(true);
                e.SetLevel(posSlot.Level);
                e.SetSquad(slots[i].Squad, slots[i].Post, _worldCfg?.dials != null && _worldCfg.dials.squadTactics);
                e.SetBrightShots(_worldCfg?.dials != null && _worldCfg.dials.brightHostileProjectiles);   // MV-1428
                e.SetRangedDamageMultiplier(_worldCfg?.dials != null ? _worldCfg.dials.rangedDamageMultiplier : 1f);   // MV-1430
                if (posSlot.Level > 0) e.SetDeckFootprint(Garrison.DeckFootprints(area, _worldCfg));
                // MV-688: see PlacePendingGarrison's own comment on this same line.
                if (kind == EnemyKind.Lurker) e.SetGrates(pos, GrateWorldPositions(area, pos.y));
                _areaByRobot[e] = areaIndex;
                e.SetAreaIndex(areaIndex); // MV-820: Replicator queueing's own eligibility filter

                // BeginDormant() must run AFTER SetActive(true): OnEnable() calls ResetState(), which
                // would otherwise stamp this robot back to a fresh Chase state and wipe the call below.
                // MV-1027: authoredSlot true — same authored Garrison.SeedPositions slot as
                // PlacePendingGarrison places, just via this method's own immediate-placement fallback.
                e.BeginDormant(authoredSlot: true);

                LetThePlayerThrough(e.gameObject);
            }
        }

        /// <summary>Every grate in <paramref name="area"/>, resolved to world positions at
        /// <paramref name="spawnY"/> (MV-688) — the same Y a Lurker's own garrison entry spawned at, so
        /// <see cref="LurkerCycle.PickReappearGrate"/>'s distance check and the actual reappear warp both
        /// sit at ground height rather than floor level regardless of a deck's elevation.</summary>
        private static IReadOnlyList<Vector3> GrateWorldPositions(WorldArea area, float spawnY)
        {
            WorldGrate[] grates = area.grates;
            if (grates == null || grates.Length == 0) return System.Array.Empty<Vector3>();

            var positions = new List<Vector3>(grates.Length);
            foreach (WorldGrate g in grates)
                if (g != null) positions.Add(new Vector3(g.x, spawnY, g.z));
            return positions;
        }

        /// <summary>Applies <see cref="RusherCap.Apply"/> against this director's running total, then
        /// advances that total by however many Rushers actually made it through. Only ever called for
        /// a dial-derived composition (MV-442) — an authored one goes through <see cref="CountRushers"/>
        /// instead, which advances the same running total without trimming.</summary>
        private DifficultyEngine.Composition ClampRusherCap(DifficultyEngine.Composition composition)
        {
            DifficultyEngine.Composition clamped = RusherCap.Apply(composition, _rushersQueuedThisLevel);
            _rushersQueuedThisLevel += clamped.Rusher;
            return clamped;
        }

        /// <summary>Advances the running Rusher total by an authored (MV-365) area's exact count,
        /// untouched — so a later dial-derived area is still capped correctly by
        /// <see cref="ClampRusherCap"/>, without this area's own count ever being trimmed (MV-442).</summary>
        private DifficultyEngine.Composition CountRushers(DifficultyEngine.Composition composition)
        {
            _rushersQueuedThisLevel += composition.Rusher;
            return composition;
        }

        /// <summary>True if <paramref name="areaIndex"/>'s authored scenario tag (MV-365,
        /// <see cref="WorldArea.scenario"/>) is <c>"centerDenial"</c> — false (ordinary placement) if
        /// there is no live world config, no matching area, or no scenario authored.</summary>
        private bool IsCenterDenialScenario(int areaIndex) =>
            _worldCfg?.AreaByIndex(areaIndex)?.scenario == "centerDenial";

        /// <summary>Spawns one robot into <paramref name="areaIndex"/> — the area it was actually
        /// queued for (MV-417), which the caller must pass through from <see cref="AreaSpawnQueue.TryRelease(out int, out EnemyKind)"/>
        /// rather than assuming <see cref="CurrentArea"/>. An overflow robot released after the player
        /// has moved on to a later area no longer materialises wherever the field happens to be right
        /// now — it lands back in the room it was meant for, even if that is behind the player.
        ///
        /// Returns false, WITHOUT placing anything, if a non-concealed placement couldn't find a legal
        /// spot this tick and the starvation guard hasn't tripped yet (MV-417) — the caller's queue
        /// entry has already been put back via <see cref="AreaSpawnQueue.Requeue"/> and will be retried
        /// on the next release interval. A pooled instance is never taken for a spawn that isn't going
        /// to be placed.</summary>
        private bool Spawn(int areaIndex, EnemyKind kind)
        {
            EnemyArchetype archetype = EnemyArchetype.For(kind, _worldCfg)
                .WithHealthMultiplier(DevTuning.Or(DevTuning.RobotHealthMultiplier, EnemySpawner.DefaultRobotHealthMultiplier));
            // MV-1661: Area Threat of the area this robot belongs to (replaces the Invasion Level toughening)
            archetype = AreaThreat.Apply(archetype, _worldCfg, ActiveWorldIndex, areaIndex);
            if (EliteRoll.TryRoll(_worldCfg?.dials, kind, areaIndex, out EliteAffix rolledAffix))
                archetype = archetype.WithElite(rolledAffix);

            // MV-363: never the centreDenial Launcher barrage — that cluster is meant to read as
            // visible, denied ground, not a hidden knot.
            bool concealed = _concealedRemainingThisArea > 0 && kind != EnemyKind.Launcher;
            Vector3 position;

            if (concealed)
            {
                position = ConcealedSpawnPointInArea(areaIndex, archetype.SpawnHeight);
            }
            else if (TryFindSpawnPoint(areaIndex, kind, archetype.SpawnHeight, NextSpawnIndex(areaIndex), out position))
            {
                _consecutivePlacementFailuresByArea[areaIndex] = 0;
            }
            else if (IncrementPlacementFailure(areaIndex) >= MaxConsecutivePlacementFailures)
            {
                // MV-417 starvation guard: every candidate this pass read as on-screen (e.g. the player
                // standing in the far-side band the whole time). Rather than keep deferring forever,
                // arrive through the door — reads as intentional, unlike popping into open lawn.
                position = DoorPoint(areaIndex, archetype.SpawnHeight);
                _consecutivePlacementFailuresByArea[areaIndex] = 0;
            }
            else
            {
                _queue.Requeue(areaIndex, kind);
                return false;
            }

            RobotEnemy e = Take(kind, archetype);
            e.transform.position = position;
            e.transform.rotation = Quaternion.identity;

            // MV-1021: same guard as PlacePendingGarrison/SeedGarrison — see PlacePendingGarrison's own
            // comment. Refused: requeue this kind the same way an unresolved spawn point already does
            // a few lines above, rather than crash.
            var spawnCc = e.GetComponent<CharacterController>();
            if (!CharacterControllerSafety.CanCreate(e.transform, spawnCc, out string spawnReason2))
            {
                CharacterControllerSafety.LogRefusal("AreaAccumulationDirector.Spawn",
                    e.gameObject.name, spawnReason2, position, e.transform.lossyScale);
                PushToPool(kind, e);
                _queue.Requeue(areaIndex, kind);
                return false;
            }

            e.gameObject.SetActive(true);
            _areaByRobot[e] = areaIndex;
            e.SetAreaIndex(areaIndex); // MV-820: Replicator queueing's own eligibility filter

            // BeginDormant() must run AFTER SetActive(true): OnEnable() calls ResetState(), which
            // would otherwise stamp this robot back to a fresh Chase state and wipe the call below.
            if (concealed)
            {
                _concealedRemainingThisArea--;
                e.BeginDormant();
            }

            // Re-applied on every spawn, not just on creation — Unity drops an ignored collider pair
            // when the collider is disabled, and pooling disables it on every death.
            LetThePlayerThrough(e.gameObject);
            return true;
        }

        private int IncrementPlacementFailure(int areaIndex)
        {
            _consecutivePlacementFailuresByArea.TryGetValue(areaIndex, out int count);
            count++;
            _consecutivePlacementFailuresByArea[areaIndex] = count;
            return count;
        }

        /// <summary>Approximates where <paramref name="areaIndex"/>'s door is: the midpoint of the wall
        /// on the near side from <see cref="MapRuntime.EntryDirection"/> (MV-417's starvation-guard
        /// fallback). Not the gate's exact geometry — this class only has the zone's own bounds to work
        /// with — but close enough that a robot arriving here reads as coming through the doorway rather
        /// than materialising in open lawn. Falls back to the room's centre when no entry direction is
        /// known (e.g. area 1, entered from outside the map rather than through an authored gate).</summary>
        private Vector3 DoorPoint(int areaIndex, float height)
        {
            MapZone zone = _map.Zone($"area{areaIndex}");
            if (zone == null) return _target != null ? _target.position : Vector3.zero;

            float xMin = zone.XMin + EdgeMargin, xMax = zone.XMax - EdgeMargin;
            float zMin = zone.ZMin + EdgeMargin, zMax = zone.ZMax - EdgeMargin;
            float cx = (xMin + xMax) * 0.5f, cz = (zMin + zMax) * 0.5f;

            Vector3 awayFromDoor = MapRuntime.EntryDirection(_map, zone.id);
            if (awayFromDoor.sqrMagnitude < 1e-6f) return new Vector3(cx, height, cz);

            return Mathf.Abs(awayFromDoor.x) >= Mathf.Abs(awayFromDoor.z)
                ? new Vector3(awayFromDoor.x >= 0f ? xMin : xMax, height, cz)
                : new Vector3(cx, height, awayFromDoor.z >= 0f ? zMin : zMax);
        }

        /// <summary>The next stagger-band ordinal for a placement into <paramref name="areaIndex"/>
        /// (MV-324, MV-417) — tracked per area so an overflow robot released well after its own area
        /// last filled still continues that area's own sequence instead of whichever area is
        /// currently being filled.</summary>
        private int NextSpawnIndex(int areaIndex)
        {
            _spawnIndexByArea.TryGetValue(areaIndex, out int index);
            _spawnIndexByArea[areaIndex] = index + 1;
            return index;
        }

        /// <summary>Picks a point inside the room, clear of walls, cover and other active robots, and —
        /// when a camera exists to ask — outside its view: a robot must never be seen popping into
        /// existence, whether it's part of a room's instant fill or an overflow robot let in once the
        /// player has already been fighting there for a while (MV-245, MV-273). Never being seen matters
        /// more than a clean gap from cover or another robot, so a second, wider pass ignores overlap
        /// once the ideal search comes up empty (see <see cref="MaxOffScreenAttempts"/>) rather than
        /// falling straight back to an on-screen spawn.
        ///
        /// Returns false (not a candidate) only when a camera exists AND every candidate across both
        /// passes read as on-screen (MV-417) — e.g. the player standing in the middle of the far-side
        /// band, where the visible footprint covers most of the room. The old behaviour silently placed
        /// the last candidate anyway, which is exactly the "robots just appearing out of nowhere" defect
        /// this exists to fix; the caller (<see cref="Spawn"/>) now defers or falls back to the door
        /// instead. Without a camera to ask (e.g. EditMode), placement still always succeeds.</summary>
        private bool TryFindSpawnPoint(int areaIndex, EnemyKind kind, float height, int spawnIndex, out Vector3 point)
        {
            MapZone zone = _map.Zone($"area{areaIndex}");
            if (zone == null || zone.width <= EdgeMargin * 2f || zone.depth <= EdgeMargin * 2f)
            {
                point = _target != null ? _target.position : Vector3.zero;
                return true;
            }

            // MV-365: a centreDenial scenario's Launcher-kind spawns bias toward the room's middle
            // instead of the usual far-side-from-door band — "a barrage of missiles in the middle,
            // surrounded by robots" is a placement fact, not just a count.
            if (kind == EnemyKind.Launcher && IsCenterDenialScenario(areaIndex))
            {
                point = RandomPointIn(SpawnBias.CenterBand(zone, EdgeMargin), height);
                return true;
            }

            // MV-323: bias candidates to the side of the room opposite the door robots/Max just came
            // through, so the ambient fight tends to stay off the entrance rather than piling up on it.
            Vector3 awayFromDoor = MapRuntime.EntryDirection(_map, zone.id);
            Rect farSide = SpawnBias.FarSideBounds(zone, awayFromDoor, EdgeMargin);

            // MV-324: within that far side, cycle each spawn through its own distance-from-gate tier so
            // the room's robots don't all close the gap on Max at once.
            Rect bounds = SpawnBias.StaggerBand(farSide, awayFromDoor, spawnIndex, StaggerBandCount);

            Camera cam = Camera.main;
            Vector3 candidate = default;

            for (int attempt = 0; attempt < MaxPlacementAttempts; attempt++)
            {
                candidate = RandomPointIn(bounds, height);
                if (OverlapsCoverOrRobot(candidate)) continue;
                if (cam != null && IsOnScreen(cam, candidate)) continue;

                point = candidate;
                return true;
            }

            if (cam == null)
            {
                // No camera to ask (EditMode/tests) — on-screen can't be evaluated, so the un-biased
                // last candidate is as good as any; this path never fails.
                point = candidate;
                return true;
            }

            for (int attempt = 0; attempt < MaxOffScreenAttempts; attempt++)
            {
                candidate = RandomPointIn(bounds, height);
                if (!IsOnScreen(cam, candidate))
                {
                    point = candidate;
                    return true;
                }
            }

            point = default;
            return false;
        }

        /// <summary>Where a concealed robot lands (MV-363): behind the room's own deepest authored
        /// cover piece — the one farthest from the door — so a dormant knot is genuinely hidden, not
        /// merely placed on the ordinary far-side band everything else uses. Falls back to that far
        /// band's own deepest stagger tier when the room carries no cover of its own, so "real
        /// distance from the gate" still holds even without a prop to hide behind.</summary>
        private Vector3 ConcealedSpawnPointInArea(int areaIndex, float height)
        {
            MapZone zone = _map.Zone($"area{areaIndex}");
            if (zone == null || zone.width <= EdgeMargin * 2f || zone.depth <= EdgeMargin * 2f)
                return _target != null ? _target.position : Vector3.zero;

            Vector3 awayFromDoor = MapRuntime.EntryDirection(_map, zone.id);
            Camera cam = Camera.main;

            var coverInZone = new List<ArenaCover>();
            foreach (CoverPiece piece in _cover)
                if (ConcealmentBias.InsideZone(zone, piece.Cover.CenterXz))
                    coverInZone.Add(piece.Cover);

            if (ConcealmentBias.TryBehindDeepestCover(coverInZone, zone, awayFromDoor, EdgeMargin, out Vector2 anchor))
            {
                for (int attempt = 0; attempt < MaxPlacementAttempts; attempt++)
                {
                    Vector2 jitter = anchor + Random.insideUnitCircle * ConcealmentBias.JitterRadius;
                    var candidate = new Vector3(jitter.x, height, jitter.y);
                    if (OverlapsCoverOrRobot(candidate)) continue;
                    if (cam != null && IsOnScreen(cam, candidate)) continue;
                    return candidate;
                }
            }

            Rect farSide = SpawnBias.FarSideBounds(zone, awayFromDoor, EdgeMargin);
            Rect deepest = SpawnBias.StaggerBand(farSide, awayFromDoor, StaggerBandCount - 1, StaggerBandCount);

            for (int attempt = 0; attempt < MaxPlacementAttempts; attempt++)
            {
                Vector3 candidate = RandomPointIn(deepest, height);
                if (OverlapsCoverOrRobot(candidate)) continue;
                if (cam != null && IsOnScreen(cam, candidate)) continue;
                return candidate;
            }

            return RandomPointIn(deepest, height);
        }

        private static Vector3 RandomPointIn(Rect bounds, float height)
        {
            float x = Random.Range(bounds.xMin, bounds.xMax);
            float z = Random.Range(bounds.yMin, bounds.yMax);
            return new Vector3(x, height, z);
        }

        private bool OverlapsCoverOrRobot(Vector3 point)
        {
            var flat = new Vector2(point.x, point.z);

            foreach (CoverPiece piece in _cover)
                if (piece.Cover.DistanceTo(flat) < MapValidation.SpawnClearance)
                    return true;

            foreach (RobotEnemy robot in RobotEnemy.Active)
            {
                if (robot == null) continue;
                Vector3 p = robot.transform.position;
                if ((new Vector2(p.x, p.z) - flat).sqrMagnitude < PlacementSpacing * PlacementSpacing)
                    return true;
            }

            return false;
        }

        // MV-527: reused every call instead of the allocating GeometryUtility.CalculateFrustumPlanes(Camera)
        // overload's fresh Plane[6] — this runs up to MaxPlacementAttempts times per spawn placement.
        private static readonly Plane[] s_frustumPlanes = new Plane[6];

        private static bool IsOnScreen(Camera cam, Vector3 point)
        {
            GeometryUtility.CalculateFrustumPlanes(cam, s_frustumPlanes);
            return GeometryUtility.TestPlanesAABB(s_frustumPlanes, new Bounds(point, Vector3.one));
        }

        private RobotEnemy Take(EnemyKind kind, in EnemyArchetype archetype)
        {
            if (_pools.TryGetValue(kind, out var pool) && pool.Count > 0)
            {
                RobotEnemy pooled = pool.Pop();
                pooled.Apply(archetype);
                return pooled;
            }
            return CreateInstance(archetype);
        }

        /// <summary>MV-966, Change 4: exposes this director's own pool (<see cref="Take"/>) to a
        /// Sludger's on-death split (<see cref="RobotEnemy.SpawnSludgerSplit"/>) so a split robot is
        /// pooled/returned on death exactly like a garrison robot — via the same <c>Died</c>
        /// subscription <see cref="CreateInstance"/> wires up on every instance this pool ever hands
        /// out — instead of its own separate, never-pooled, never-destroyed
        /// <c>GameObject.CreatePrimitive</c> build.</summary>
        public RobotEnemy TakeForSplit(EnemyKind kind, in EnemyArchetype archetype) => Take(kind, archetype);

        private RobotEnemy CreateInstance(in EnemyArchetype a)
        {
            RobotEnemy e;
            if (prefab != null)
            {
                e = Instantiate(prefab, Bodies());
            }
            else
            {
                var go = GameObject.CreatePrimitive(
                    a.Shape == EnemyShape.Box ? PrimitiveType.Cube : PrimitiveType.Capsule);
                go.name = $"RobotEnemy {a.Kind} (area spawn)";
                go.transform.SetParent(Bodies(), false);
                go.transform.localScale = a.BodyScale;

                // MV-966: CreatePrimitive auto-attaches a BoxCollider/CapsuleCollider that nothing ever
                // removed — same idiom as MapRuntime.BuildFactory's own mobile-shed strip. The
                // CharacterController below is meant to be the only collider a robot carries; leaving
                // the stray one in place meant every moving robot re-synced a second, Rigidbody-less
                // collider in PhysX every tick, across a population that runs into the hundreds by
                // World 2's midgame.
                var stray = go.GetComponent<Collider>();
                if (stray != null) Object.DestroyImmediate(stray);

                // MV-1021: go is active at this point (CreatePrimitive makes it so) — same trap as
                // EnemySpawner.CreateInstance. Deactivate first so this call can never be the one that
                // hands PhysX a bad desc; Spawn/SeedGarrison/PlacePendingGarrison's own guards cover
                // reactivation.
                go.SetActive(false);
                if (!CharacterControllerSafety.CanCreate(go.transform, null, out string createReason))
                {
                    CharacterControllerSafety.LogRefusal("AreaAccumulationDirector.CreateInstance", go.name,
                        createReason, go.transform.position, go.transform.lossyScale);
                }

                var cc = go.AddComponent<CharacterController>();
                float lateral = Mathf.Max(a.BodyScale.x, a.BodyScale.z);
                cc.height = a.ColliderHeight / Mathf.Max(a.BodyScale.y, 1e-4f);
                cc.radius = a.ColliderRadius / Mathf.Max(lateral, 1e-4f);
                cc.center = Vector3.zero;

                e = go.AddComponent<RobotEnemy>();
            }

            // MV-350 diagnostic tag — see RobotSpawnSource. Stamped once, here, regardless of which
            // branch above built the instance.
            e.gameObject.AddComponent<RobotSpawnSource>().Mark("AreaAccumulationDirector");

            e.Apply(a);                 // stats/Kind — MUST land before RobotRig attaches (MV-535):
                                         // RobotRig.Awake() reads _enemy.Kind synchronously to build its
                                         // body, so attaching it before Apply() builds every robot as
                                         // the default Kind (Rusher).

            // MV-527: dressing moved here from RobotRigDirector's per-frame FindObjectsByType<RobotEnemy>
            // sweep — attached once, here, at the one place a NEW instance is actually built (a pooled
            // Take() reuses the same GameObject and skips CreateInstance entirely, so this never runs
            // twice for one robot). See EnemySpawner.CreateInstance's identical comment.
            e.gameObject.AddComponent<RobotRig>();
            e.gameObject.AddComponent<RobotSkinDiagnostics>();
            e.Died += OnEnemyDied;
            e.gameObject.SetActive(false);
            return e;
        }

        private void OnEnemyDied(RobotEnemy e)
        {
            int area = _areaByRobot.TryGetValue(e, out int a) ? a : 0;
            _areaByRobot.Remove(e);
            _queue?.ReportDestroyed(area);
            PushToPool(e.Kind, e);
        }

        /// <summary>Shared with <see cref="OnEnemyDied"/> — MV-1021's placement guards (Spawn/
        /// SeedGarrison/PlacePendingGarrison) reuse this same "back to its OWN pool" idiom for a robot
        /// whose reactivation was refused, so it's picked up on the next Take() of this kind instead of
        /// sitting alive-but-unpooled.</summary>
        private void PushToPool(EnemyKind kind, RobotEnemy e)
        {
            if (!_pools.TryGetValue(kind, out var pool))
            {
                pool = new Stack<RobotEnemy>();
                _pools[kind] = pool;
            }
            pool.Push(e);
        }

        private Transform Bodies()
        {
            if (_bodies == null)
                _bodies = new GameObject("Area Robots").transform;
            return _bodies;
        }

        private void LetThePlayerThrough(GameObject enemy)
        {
            if (_playerColliders == null || _playerColliders.Length == 0)
            {
                var p = GameObject.FindGameObjectWithTag("Player");
                if (p == null) return;
                _playerColliders = p.GetComponents<Collider>();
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
    }
}
