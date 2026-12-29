using System;
using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Feel;
using MaxWorlds.Rendering;
using MaxWorlds.UI;
using MaxWorlds.VFX;

namespace MaxWorlds.Factories
{
    /// <summary>
    /// Replicator — the World 2 factory (MV-706): a 2x2x1.5 m armoured box with a hatch that never
    /// spawns on its own. Any robot that gets INTO it comes out as two. Pressure comes from what you
    /// let reach it; the counter is to kill the box.
    ///
    /// Unlike <see cref="MowerHutch"/> this is deliberately NOT a subclass of it — the hutch's own
    /// cadence/surge/post-destruction machinery does not apply here (this ticket's own "do not
    /// re-raise" list). It still reuses everything that actually is shared: <see cref="DestructibleHealth"/>
    /// for HP, the attached <see cref="EnemySpawner"/> (immediately <see cref="EnemySpawner.Stop"/>'d —
    /// this factory never ticks its own cadence, only ever emits on demand via
    /// <see cref="EnemySpawner.SpawnExact"/>), and <see cref="HudSignals.EmitFactoryDestroyed"/> for
    /// the exact-shed drop (<see cref="MaxWorlds.Pickups.PickupDirector"/> listens for that signal, not
    /// a Replicator-specific one).
    ///
    /// Lee's exact-count rule: the authored composition is the base and this box's authored
    /// <see cref="capacity"/> is the maximum number of doublings it can ever perform — never a live dial.
    /// </summary>
    [RequireComponent(typeof(EnemySpawner))]
    [MaxWorlds.Core.PerfSection("replicator")]
    public sealed class Replicator : MonoBehaviour, IDamageable, IFactoryBody, IZoneGatedActor, IExitZoneSource, IFactoryDoorFacing, IHealthReadout, IFittingHost
    {
        /// <summary>Same authored HP as <see cref="MowerHutch.factoryHealth"/> (MV-706 change 2) — a
        /// Replicator takes exactly as much focused fire to kill as a shed does.</summary>
        private const float ReplicatorHealth = 474.75f;

        /// <summary>How close a lured robot's surface must get to the hatch it's walking to before the
        /// Intake beat takes over (MV-756 original fix, MV-775 scoped to the hatch face specifically —
        /// see <see cref="DistanceToHatchFace"/>): the seeking robot's own
        /// <see cref="EnemyArchetype.ColliderRadius"/> subtracted from its distance to
        /// <see cref="HatchPosition"/>, never a flat centre-to-centre radius. A fixed centre-to-centre
        /// test (the box's old ArriveRadius 1.2f) could never be reached: half-extent 1.0 m plus a
        /// robot's own 0.3-0.6 m controller radius put the closest possible centre-to-centre distance
        /// at 1.3-1.6 m, always outside a 1.2 m gate. MV-812: widened 0.35 -> 0.9 m — a robot nudged off
        /// its slot, or stopped short by MV-808's own ramp geometry, could never close the last 35 cm and
        /// was never taken in; the Intake beat already draws an arrived robot the rest of the way, so a
        /// tight gate bought nothing and cost the whole interaction.</summary>
        public const float ArriveTolerance = 0.9f;

        /// <summary>MV-807: the queue a lured robot actually walks into. Robots pressed against the
        /// same hatch point could never all close on it (see <see cref="QueueSlotPosition"/>'s own
        /// doc), so at most this many are ever steered at once — every other eligible robot goes back
        /// to chasing Max until a slot frees. MV-872: 2 -> 6, so a real line forms at the IN face
        /// instead of the two-robot cap that made a drawn-up crowd read as broken. The queue is also
        /// never allowed past the box's own remaining <see cref="capacity"/> — see <see cref="TickLure"/>
        /// — so this is a ceiling, not a guarantee.</summary>
        public const int MaxQueueSlots = 6;

        /// <summary>MV-807: metres between consecutive queue slots along <see cref="HatchOutwardNormal"/>,
        /// and between the hatch itself and slot 0. Lee's own "queue 2 deep" is a line, not a pile —
        /// this is what keeps two queued robots from ever being steered at the same point.</summary>
        public const float QueueSlotSpacing = 1.8f;   // MV-1442: 1.2 -> 1.8, the robot separation distance

        /// <summary>MV-775 Intake beat: superseded by MV-823's own walk-speed-derived duration (see
        /// <see cref="TickIntake"/> — the walk step is now distance / max(the robot's own MoveSpeed,
        /// <see cref="MinIntakeWalkSpeed"/>), not a flat constant), kept only as the safety margin the
        /// existing tests add into their own total-tick sum so a single big synthetic dt still resolves
        /// the whole walk-in + Cycle + Output beat in one call.</summary>
        public const float IntakeSeconds = 0.35f;

        /// <summary>MV-823 change 1: "the robot walks up the RampIn at its own seeking speed" — floored
        /// at this so a slow archetype's walk-in never reads as a crawl.</summary>
        public const float MinIntakeWalkSpeed = 1.5f;

        /// <summary>MV-828 D2: entry (<see cref="OnAreaEntered"/>) and slot-close (<see cref="TickConsumption"/>'s
        /// own queueClosedUp/Intake branches) are not the only assignment triggers — a robot released
        /// into this box's own area after Max already crossed in (nobody eligible at entry) must still
        /// get taken. While Max is standing in this box's area, it has capacity, and a slot is empty,
        /// assignment is re-tried on this cadence.</summary>
        public const float LureRetryIntervalSeconds = 0.5f;

        /// <summary>MV-1066 Step 2.4: how often this box writes a <c>REPL</c> row to the session events
        /// CSV (<see cref="PerfSessionRecorder.RecordEvent"/>) while Max is standing in its area — so a
        /// live device session can prove this box's own in/cap/queue/eligible/taken state over time
        /// without a dev build attached, the same reasoning <see cref="MaxWorlds.Arena.FallEventLog"/>
        /// already applies to falls.</summary>
        public const float ReplTelemetryIntervalSeconds = 5f;

        /// <summary>MV-823 change 1: seconds the hatch takes to swing fully open, authored as its own
        /// <see cref="AnimSequence"/> step (OutQuad) rather than the pre-Intake MoveTowards creep
        /// <see cref="LateUpdate"/> still uses while a robot is merely queued.</summary>
        public const float HatchOpenSeconds = 0.25f;

        /// <summary>MV-823 change 1: how far beyond the hatch plane, into the hull, a consumed robot
        /// continues before it despawns — the walk no longer stops dead at the hatch face.</summary>
        public const float PassThroughDistance = 0.6f;

        /// <summary>MV-823 change 1: seconds the pass-through-and-shrink-to-0% step (InQuad) takes.</summary>
        public const float PassThroughSeconds = 0.4f;

        /// <summary>MV-823 change 1: the gap between the robot fully passing through and the hatch
        /// beginning to swing shut.</summary>
        public const float HatchCloseDelaySeconds = 0.2f;

        /// <summary>MV-823 change 1: seconds the hatch takes to swing shut (OutQuad, same as open).</summary>
        public const float HatchCloseSeconds = 0.25f;

        /// <summary>MV-823 change 1: the swing angle about the hatch's own top/hinge edge — widened
        /// from MV-775's 70 to Lee's own 80.</summary>
        public const float HatchOpenAngleDeg = 80f;

        /// <summary>MV-823 change 2: how long the replication light lingers after the second twin has
        /// emitted — Lee's own "the whole time it is replicating", read generously rather than cutting
        /// the light the instant the second twin appears.</summary>
        public const float ReplicationLightLingerSeconds = 0.4f;

        /// <summary>MV-823 change 2: the beacon's strobe rate and its emissive range (60%-100%).</summary>
        public const float BeaconStrobeHz = 3f;
        public const float BeaconStrobeMin = 0.6f;
        public const float BeaconStrobeMax = 1.0f;

        /// <summary>MV-834: Lee's own "a big green light on the replicator" — green, shared by the
        /// beacon, the hatch glow, and the status ring while a replication is running. Replaces MV-823's
        /// warm-white (1.00, 0.85, 0.45), which Lee rejected as "illogical" together with the floor pool
        /// it lit.</summary>
        public static readonly Color ReplicationLightColor = new Color(0.20f, 1.00f, 0.35f);

        /// <summary>MV-775 Cycle beat: seconds from a robot being despawned into the box to the FIRST
        /// of its doubled pair emerging. MV-812: cut 3.0 -> 0.9 — one robot's total occupancy (Intake +
        /// Cycle + Output) drops from 4.4 s to 1.45 s. MV-823: 0.9 -> 2.0 — Lee's own "a clear bright
        /// light switch on" tell (see <see cref="ReplicationLightColor"/>) needs long enough on-screen
        /// to actually read; total busy is now roughly 3 s.</summary>
        public const float CycleSeconds = 2.0f;

        /// <summary>MV-775 Output beat: the gap between the first and second emitted robot — the
        /// ticket's own "walk out one after the other, not simultaneously". MV-812: cut 0.4 -> 0.2,
        /// scaled down with the rest of the cycle.</summary>
        public const float EmitStaggerSeconds = 0.2f;

        /// <summary>Seconds a freshly doubled pair refuses the lure (MV-706's "can't immediately walk
        /// back in" rule).</summary>
        public const float TwinNoReplicateSeconds = 8f;

        /// <summary>How long the emit-flash tell stays lit (MV-693 Reads: "a 0.6 s white 'twin'
        /// flash on each emitted robot"), seeded the instant <see cref="TickConsumption"/> spawns
        /// a doubled pair.</summary>
        public const float TwinFlashSeconds = 0.6f;

        /// <summary>MV-813: the status ring's pulse rate while busy — 2 Hz, so a red ring reads as
        /// "working right now" rather than merely "a red thing". Idle and spent never pulse (see
        /// LateUpdate); motion is what a 0.9 m disc needs to actually catch the eye at play scale.</summary>
        public const float StatusRingPulseHz = 2f;

        /// <summary>MV-813: the busy pulse's emissive multiplier range — the ring's own resolved base
        /// colour (1.0x) up to 2.2x.</summary>
        public const float StatusRingPulseMin = 1.0f;
        public const float StatusRingPulseMax = 2.2f;

        /// <summary>MV-1120: metres above this box's own centre the health bar floats — clear of the
        /// roof beacon's own top (half-height 0.75 + the beacon's centre offset 0.24 + its own 0.6 m
        /// radius = 1.59 m above centre, see <see cref="FactoryBodies.BuildReplicator"/>'s
        /// <c>replicationBeacon</c>), same "above its roof clear of the hatch and beacon" ask this
        /// ticket's own Change makes.</summary>
        private const float ReplicatorBarHeightAboveCentre = 2.0f;

        /// <summary>MV-1120: bar width in metres — the same ~60% of body-width ratio
        /// <see cref="MowerHutch"/>'s own hand-built bar (1.8 m / 3 m body) uses, scaled to this box's
        /// 2 m footprint.</summary>
        private const float ReplicatorBarWorldWidth = 1.2f;

        [SerializeField] private int capacity;

        // MV-808: the LED now signals BUSY (a robot mid-Intake or mid-Cycle/Output), not just capacity
        // remaining — see LateUpdate. ledSpentColor is unchanged and still wins once capacity hits 0.
        // MV-834: idle was green (0.30, 0.95, 0.35) — Lee's own "green only ever means replicating" now
        // that the replication beacon/status-ring/hatch-glow are green, so idle drops to a dim amber.
        [SerializeField] private Color ledIdleColor = new Color(0.60f, 0.45f, 0.15f);    // amber: idle, can take a robot
        [SerializeField] private Color ledBusyColor = new Color(1.00f, 0.18f, 0.14f);    // red: consuming/cycling a robot
        [SerializeField] private Color ledSpentColor = new Color(0.12f, 0.12f, 0.12f);   // MV-1683: dark - every doubling used

        private DestructibleHealth _health;
        private EnemySpawner _spawner;
        private Renderer _led;
        private MaterialPropertyBlock _ledMpb;
        /// <summary>MV-813: the top-face beacon — big enough to read at the play camera, taking the
        /// same resolved colour <see cref="_led"/> does and pulsing while busy. See LateUpdate.</summary>
        private Renderer _statusRing;
        private MaterialPropertyBlock _statusRingMpb;
        /// <summary>MV-813: free-running clock for <see cref="_statusRing"/>'s busy pulse, advanced by
        /// <see cref="TickConsumption"/>'s own dt — never <see cref="Time.time"/>, so a test can drive
        /// the pulse deterministically the same way it already drives every other beat in this file.</summary>
        private float _statusRingPulseTime;
        private Renderer _hatchGlow;
        private MaterialPropertyBlock _hatchGlowMpb;
        private Renderer _emitFlash;
        private MaterialPropertyBlock _emitFlashMpb;
        private float _emitFlashTimer;
        /// <summary>MV-834: the roof beacon dome — Lee's own "a big green light on the replicator",
        /// driven directly by <see cref="TickConsumption"/> (never <see cref="LateUpdate"/>) so an
        /// EditMode test can read its resolved active state back off a synthetic dt. MV-823's floor
        /// pool is gone; this is the only replication tell mounted on the box itself.</summary>
        private Renderer _replicationBeacon;
        private MaterialPropertyBlock _replicationBeaconMpb;
        /// <summary>MV-1067: "a green beam ... from the hatch to the robot for the whole pull" — aimed
        /// and toggled every <see cref="TickConsumption"/> tick by <see cref="UpdatePullBeam"/>, never
        /// LateUpdate, same "an EditMode test can read the resolved state back off a synthetic dt"
        /// convention as every other tell in this file.</summary>
        private LineRenderer _pullBeam;
        /// <summary>The generated Body container (MV-693) — hidden whole on death (MV-756 change 4)
        /// instead of the already-hidden root primitive.</summary>
        private Transform _bodyRoot;

        /// <summary>MV-1304: this box's own protective dome, up for as long as
        /// <see cref="Pylon.LiveFeedersOf"/> reads non-zero for <see cref="Id"/> — null until the
        /// first pylon starts feeding this relay (see <see cref="UpdateRelayDome"/>), and again once
        /// it has fully collapsed and self-destroyed.</summary>
        private RelayDome _relayDome;

        /// <summary>MV-1201: every World 2 hazard-stripe piece <see cref="BuildBody"/> built —
        /// <see cref="ApplyCityRelaySkin"/> hides these before laying the Teleport Relay dressing over
        /// the top. Empty (never null) until <see cref="BuildBody"/> runs.</summary>
        private Transform[] _hazardDressing = System.Array.Empty<Transform>();

        /// <summary>MV-1201: this box's own City re-skin root, once built — null means
        /// <see cref="ApplyCityRelaySkin"/> has not run yet, the guard that makes it idempotent (same
        /// contract <c>AreaGate.ApplyCitySkin</c>'s own <c>_cityDressingRoot</c> keeps).</summary>
        private GameObject _cityRelayRoot;

        /// <summary>MV-820: found once in <see cref="Start"/> (never by an EditMode test — see that
        /// method's own doc comment) so this box can unsubscribe from
        /// <see cref="AreaAccumulationDirector.PlayerCrossedIntoArea"/> in <see cref="OnDestroy"/>.</summary>
        private AreaAccumulationDirector _areaDirector;

        /// <summary>MV-775: the hatch this box actually draws a consumed robot into — the Lure/Intake
        /// beats' steering target and arrive gate, and the swing-open transform LateUpdate drives.</summary>
        private Transform _hatch;
        private Quaternion _hatchClosedLocalRotation;
        private float _hatchOpenAmount;

        /// <summary>MV-808: the output face's own reference point (mirrors <see cref="_hatch"/> on the
        /// opposite side) — where a doubled twin's out-ramp foot is measured from.</summary>
        private Transform _outputLip;

        /// <summary>MV-775: the roof fan — "the only moving thing in a quiet room" — spun continuously
        /// in <see cref="Update"/> while this box is alive.</summary>
        private Transform _fan;
        private const float FanIdleSpeedDegPerSec = 40f;

        /// <summary>MV-775: how long the pre-Intake "queue non-empty, hatch cracks open" creep
        /// (<see cref="LateUpdate"/>) takes — unrelated to the MV-823 Intake-beat swing, which is
        /// authored on <see cref="HatchOpenSeconds"/>/<see cref="HatchCloseSeconds"/> instead.</summary>
        private const float HatchSwingSeconds = 0.15f;

        private readonly struct PendingEmission
        {
            public readonly EnemyKind Kind;
            public readonly float Timer;
            public readonly bool FirstEmitted;
            /// <summary>MV-1396: the robot that went in was drop-less, so its first twin is too.</summary>
            public readonly bool InputNoDrops;
            public PendingEmission(EnemyKind kind, float timer, bool firstEmitted, bool inputNoDrops)
            {
                Kind = kind; Timer = timer; FirstEmitted = firstEmitted; InputNoDrops = inputNoDrops;
            }
        }

        // MV-807: robots currently walking toward this box, ordered slot 0 (nearest the hatch, the
        // only one ever eligible for Intake) to slot MaxQueueSlots-1. Index IS queue position — a
        // robot's own QueueSlotPosition is always its index here, never a separate lookup.
        private readonly List<RobotEnemy> _queue = new List<RobotEnemy>(MaxQueueSlots);
        // The one robot currently being drawn through the Intake beat (MV-775) — the hatch only ever
        // has room for one at a time, so a second arrival waits in _queue until this slot frees.
        private RobotEnemy _intakeRobot;
        private Vector3 _intakeStartPos;
        /// <summary>MV-823: the walk-in/pass-through/hatch-swing beat, authored fresh every time a
        /// robot is taken off the queue head (see <see cref="TickConsumption"/>'s "atSlot" branch) —
        /// null once the hatch has finished swinging shut again. Ticked (never null-checked against
        /// <see cref="_intakeRobot"/> alone) so the hatch-close tail keeps running for
        /// <see cref="HatchCloseDelaySeconds"/> + <see cref="HatchCloseSeconds"/> after the robot itself
        /// has already despawned — see <see cref="TickIntake"/>.</summary>
        private AnimSequence _intakeSeq;
        /// <summary>MV-823: the ramp foot the current <see cref="_intakeSeq"/> walk step lerps from —
        /// <see cref="_intakeStartPos"/> flattened to <see cref="GroundY"/>, captured once so the walk
        /// traces a straight line even though <see cref="HatchPosition"/> is read live every tick.</summary>
        private Vector3 _intakeRampFoot;
        // Robots that have been despawned into the box and are mid-Cycle, waiting on CycleSeconds (and
        // then EmitStaggerSeconds) to emit.
        private readonly List<PendingEmission> _pending = new List<PendingEmission>(4);

        /// <summary>MV-823 change 2: true from the instant a robot is fully drawn in (added to
        /// <see cref="_pending"/>) until the second twin has emitted and <see cref="ReplicationLightLingerSeconds"/>
        /// has elapsed since. Read by <see cref="LateUpdate"/> for the status ring's and hatch glow's own
        /// green override (MV-834) and set every tick in <see cref="TickConsumption"/> so it's true
        /// test-drivable with a synthetic dt, same as every other beat in this file.</summary>
        private bool _replicationLightOn;
        private float _replicationLingerTimer;
        private float _beaconStrobeTime;

        /// <summary>MV-828 D2: true from the real area-entry signal for this box's own area until Max
        /// crosses into a different one — what gates the periodic <see cref="LureRetryIntervalSeconds"/>
        /// re-check in <see cref="TickConsumption"/>.</summary>
        private bool _playerInArea;

        /// <summary>MV-828 D2: counts down to the next periodic lure retry — 0 so the very first tick
        /// after a slot opens (or Max enters) tries immediately rather than waiting a full interval.</summary>
        private float _lureRetryTimer;

        /// <summary>MV-1066 Step 2.4: counts down to the next REPL telemetry row — 0 so the very first
        /// tick Max is in this box's area writes one immediately, same "first tick fires, not a full
        /// interval late" convention as <see cref="_lureRetryTimer"/>.</summary>
        private float _replTelemetryTimer;

        /// <summary>MV-1066 Step 2.4: how many robots this box has drawn fully through its hatch over
        /// its lifetime — the REPL row's own "taken" field.</summary>
        private int _takenInTotal;

        public bool IsAlive => _health != null && _health.IsAlive;
        public Team Team => Team.Enemy; // Water Blaster (Team.Player) can damage it; robots can't
        public float Normalized => _health?.Normalized ?? 0f;

        // --- MV-1120: IHealthReadout — the same world health bar every gate/sentinel/robot/Max
        // already carries (WorldHealthBar.Attach), which this box never did until now. ---
        public float HealthNormalized => Normalized;
        public float HealthCurrent => _health?.Current ?? 0f;
        public string ReadoutName => "REPLICATOR";

        /// <summary>Authored doubling count. MV-1394: ignored — a relay never goes spent.</summary>
        public int Capacity => capacity;

        /// <summary>MV-1394: full pairs (both twins) this box has emitted. Replaces the old capacity
        /// countdown as the "a cycle completed" signal — nothing is limited by it.</summary>
        public int CompletedPairs { get; private set; }

        /// <summary>MV-869: true once <see cref="Start"/> resolved an <see cref="AreaAccumulationDirector"/>
        /// and subscribed to its <see cref="AreaAccumulationDirector.PlayerCrossedIntoArea"/> — the "sub"
        /// field of the population/Replicator probe line. False means the resolve returned null and this
        /// box can never hear a crossing, live subscription being the one link in the chain nothing else
        /// proves (see this ticket's own investigation).</summary>
        public bool IsSubscribedToAreaEvents => _areaDirector != null;

        /// <summary>This box's own <see cref="_playerInArea"/> — the probe line's "in" field.</summary>
        public bool PlayerInArea => _playerInArea;

        /// <summary>How many robots are currently queued for this box — the probe line's "q" field.</summary>
        public int QueueCount => _queue.Count;

        /// <summary>MV-820: which 1-based area (<see cref="AreaAccumulationDirector.AreaIndexOf"/>)
        /// this box was authored into — stamped once by <see cref="MaxWorlds.Arena.WorldRunner"/> right
        /// after it builds this box, the same "known before anything reads it" ordering
        /// <see cref="FactoryCensus.RegisterReplicator"/> already gets. 0 until stamped.</summary>
        public int AreaIndex { get; private set; }

        /// <summary>Public so an EditMode test can drive area membership directly, same reasoning as
        /// every other post-build configure call in this file. MV-978: also registers this box with the
        /// MV-972 gate under its own home zone — same call <c>RobotEnemy.SetAreaIndex</c> already makes —
        /// so <see cref="Update"/>/<see cref="LateUpdate"/> stop running while nothing is near this box.</summary>
        public void SetAreaIndex(int area)
        {
            AreaIndex = area;
            _all.Add(this);
            if (area > 0) MapStaticBatchRoot.Active?.RegisterGatedActor(this, $"area{area}");
        }

        /// <summary>MV-978: <see cref="IZoneGatedActor"/> — this box never moves, so its live position IS
        /// its home zone's own position; no separate live tracking needed.</summary>
        Vector3 IZoneGatedActor.ZoneGatePosition => transform.position;

        /// <summary>MV-978: this box's own zone-tick state, combined (never overwritten outright the way
        /// a renderer would be) with whatever else already gates it — there is nothing else here, so the
        /// gate's own verdict is the whole answer.</summary>
        private bool _zoneTickEnabled = true;

        void IZoneGatedActor.SetZoneGateVisible(bool visible) => _zoneTickEnabled = visible;

        /// <summary>Call counter for MV-978's own EditMode test — how many times <see cref="Update"/> has
        /// actually run its per-frame body (not counting an early-out while gated invisible).</summary>
        public int UpdateCallCount { get; private set; }

        /// <summary>MV-776: this box's stable id — the same <c>WorldReplicator.id</c> (or its
        /// synthesized <c>"{area.id}_replicatorN"</c> fallback) <see cref="MaxWorlds.Arena.WorldRunner"/>
        /// already computes to look itself up in the built scene, now also stamped onto the component so
        /// a checkpoint can persist and restore "which Replicators are destroyed" by id rather than by a
        /// C# reference that dies with the scene. Empty until <see cref="SetId"/> is called.</summary>
        public string Id { get; private set; } = string.Empty;

        /// <summary>Public so an EditMode test can drive identity directly, same reasoning as every other
        /// post-build configure call in this file.</summary>
        public void SetId(string id) => Id = id ?? string.Empty;

        /// <summary>MV-860: rotates this box in a 90° step so its IN face (the hatch, built at local
        /// -Z) sits on the given compass side ("N"|"S"|"E"|"W", default/unrecognised falls back to "S",
        /// today's unrotated behaviour) — the OUT face (built at local +Z) always lands on the opposite
        /// side. Every reader of orientation here (<see cref="HatchOutwardNormal"/>,
        /// <see cref="OutputOutwardNormal"/>, <see cref="TwinPlacement"/>) already derives its answer
        /// from <c>transform.forward</c>/<c>transform.right</c> at query time rather than baking in the
        /// unrotated default, so setting the rotation is the whole change — nothing downstream needs to
        /// know facing was ever authored. Public, called by <see cref="MaxWorlds.Arena.Map.MapRuntime"/>
        /// right after <c>Configure</c>, same "an EditMode test can drive it directly" convention as
        /// every other post-AddComponent configure call in this file.</summary>
        public void SetFacing(string facing) => transform.rotation = FacingRotation(facing);

        /// <summary>N = world +Z, E = +X, W = -X, S (and anything unrecognised) = -Z — the same compass
        /// <see cref="MaxWorlds.Arena.Map.MapRuntime"/>'s own deck-wall switches already use. The hatch
        /// (<see cref="HatchOutwardNormal"/> = <c>-transform.forward</c>) must sit on that world
        /// direction, so <c>transform.forward</c> is pointed the opposite way.</summary>
        private static Quaternion FacingRotation(string facing)
        {
            Vector3 dir = facing switch
            {
                "N" => Vector3.forward,
                "E" => Vector3.right,
                "W" => Vector3.left,
                _ => Vector3.back, // "S", the default, and any unrecognised value
            };
            return Quaternion.LookRotation(-dir, Vector3.up);
        }

        /// <summary>Stamp this box's authored doubling budget (MV-706), from
        /// <see cref="MaxWorlds.Arena.Map.WorldReplicator.capacity"/> / <see cref="MaxWorlds.Arena.Map.MapEntity.capacity"/>.
        /// Called by <see cref="MaxWorlds.Arena.Map.MapRuntime"/> right after <c>AddComponent&lt;Replicator&gt;</c>,
        /// same ordering as every other post-AddComponent configure call in this codebase
        /// (<see cref="MowerHutch.ConfigureMobility"/>). Public so an EditMode test can drive it directly.</summary>
        public void Configure(int startingCapacity) => capacity = Mathf.Max(0, startingCapacity);

        private void Awake() => Build();

        /// <summary>Same "count it in Start" reasoning as <see cref="MowerHutch.Start"/> — by the time
        /// anything's Start runs (the HUD's), every Replicator built into the level has already run its
        /// own Awake, so <see cref="MaxWorlds.UI.HudModel.RegisterFactory"/>'s count can be trusted.
        ///
        /// MV-820: also where this box wires itself to the area-entry signal — never called by an
        /// EditMode test (which drives <see cref="OnAreaEntered"/> directly, same "public so a test can
        /// call it" convention as every other Tick* method here), so the FindFirstObjectByType lookup
        /// never runs there either.</summary>
        private void Start()
        {
            HudSignals.EmitFactoryRegistered();
            _areaDirector = FindFirstObjectByType<AreaAccumulationDirector>();
            if (_areaDirector != null)
            {
                _areaDirector.PlayerCrossedIntoArea += OnAreaEntered;
                PrimeFromCurrentPhysicalArea(_areaDirector);
            }
        }

        /// <summary>MV-1047: <see cref="AreaAccumulationDirector.PlayerCrossedIntoArea"/> is a pure
        /// crossing/delta signal — it never fires for the area Max already occupies when this box's own
        /// <see cref="Start"/> runs (map build), nor does <see cref="AreaAccumulationDirector.SetCurrentArea"/>
        /// (death-Continue / cold-boot RESUME) re-fire it when the landing area is the one already
        /// tracked as <see cref="AreaAccumulationDirector.PhysicalArea"/> — its own early-return at
        /// <c>areaIndex == _physicalArea</c> skips the invoke. Without this, every box in the area Max
        /// starts or resumes into stayed permanently unlured: <see cref="_playerInArea"/> latched false
        /// forever, since nothing short of a later boundary CROSSING ever sets it. Public so an EditMode
        /// test can drive it directly, same convention as every other post-build call in this file.</summary>
        public void PrimeFromCurrentPhysicalArea(AreaAccumulationDirector director)
        {
            if (director != null) OnAreaEntered(director.PhysicalArea);
        }

        private static readonly HashSet<Replicator> _all = new HashSet<Replicator>();

        /// <summary>MV-1493: every Replicator that exists (inactive included) - the census reads this, not a scene scan.</summary>
        public static IReadOnlyCollection<Replicator> All => _all;

        private void OnDestroy()
        {
            _all.Remove(this);
            if (_areaDirector != null) _areaDirector.PlayerCrossedIntoArea -= OnAreaEntered;
            // MV-981: same "grep every IZoneGatedActor implementer" fix as CorrosionPuddle/RobotEnemy —
            // this box is never destroyed by ordinary gameplay (see MapStaticBatchRoot.MarkPermanentlyHidden's
            // own doc), but scene teardown still runs this callback.
            MapStaticBatchRoot.Active?.UnregisterGatedActor(this);
        }

        /// <summary>Construct the health model, stop the attached spawner's own cadence, and build the
        /// greybox body. Exposed publicly, same reasoning as <see cref="MowerHutch.Build"/> — Awake never
        /// runs as a side effect of AddComponent outside Play mode, so an EditMode test calls this
        /// directly.</summary>
        private float _threatHp;   // MV-1671: 0 = none (authored health)

        /// <summary>MV-1662: the area-threat health multiplier for this box's own area. Safe before or after <see cref="Build"/>.</summary>
        public void SetThreatHealth(float hp)
        {
            _threatHp = hp > 0f ? hp : 0f;
            if (_health != null) _health.ResetMax(_threatHp > 0f ? _threatHp : ReplicatorHealth);
        }

        /// <summary>MV-1662: resolved max health.</summary>
        public float MaxHealth => _health != null ? _health.Max : (_threatHp > 0f ? _threatHp : ReplicatorHealth);

        public void Build()
        {
            _health = new DestructibleHealth((_threatHp > 0f ? _threatHp : ReplicatorHealth));
            _health.Destroyed += OnDestroyed;

            _spawner = GetComponent<EnemySpawner>();
            _spawner.UseFlatLiveCap();   // MV-1683: the shed table row is not this device's cap
            // This factory never spawns on its own (MV-706 change 2) — SpawnExact bypasses the _running
            // latch entirely, so stopping it here permanently silences the ordinary cadence Update()
            // would otherwise try to run.
            _spawner.Stop();

            // MV-943: unlike MowerHutch, this box is deliberately left OFF the cover layer — same
            // "keeps its collider, stops blocking a sight-line or a shot" treatment MapRuntime.BuildCover
            // already gives a hedge row/pipe barrier/see-through cover piece (MV-400/MV-863/MV-917). A
            // robot's wake check (AmbushWake.ShouldWake) and its ordinary Chase perception both gate on
            // LineOfSight, which casts against CoverLayer.Mask — putting this box on it meant a robot
            // standing in a straight line to Max, with only a Replicator between them, could never see
            // him and sat stationary as if the box were a wall. The collider itself is untouched, so it
            // still blocks a footstep and the Water Blaster (hitMask defaults to ~0, layer-independent)
            // still hits it.

            BuildBody();
            BuildHealthBar();
        }

        /// <summary>MV-693: replaces MV-706's primitive-cube visual with a generated mesh (see
        /// <see cref="FactoryBodies"/>). The primitive cube <see cref="Replicator"/> is itself
        /// added to stays — it is still the collider the Water Blaster has to hit — but its own
        /// renderer is switched off (never destroyed: <c>Destroy</c> on a component is EditMode-
        /// illegal, the same trap MowerHutch.BuildCore's own doc comment names) rather than the
        /// body it draws.</summary>
        private void BuildBody()
        {
            var rend = GetComponent<Renderer>();
            if (rend != null)
            {
                rend.enabled = false;
                // MV-972: this can run at any point relative to MapStaticBatchRoot.Start()'s own
                // _dressedHidden snapshot — Awake ordering for a component added during MapRuntime.Build
                // is not guaranteed relative to that snapshot the way it is in a live scene boot (measured
                // directly: an EditMode build left this renderer enabled at snapshot time, only disabled
                // here afterward) — so this must protect itself live rather than trust the snapshot alone.
                // A no-op if the batch root doesn't exist yet; the snapshot covers that ordering instead.
                MapStaticBatchRoot.Active?.MarkPermanentlyHidden(rend);
            }

            Transform bodyRoot = ParentScale.MakeMetreSpace(new GameObject("Body").transform, transform);
            FactoryBodies.ReplicatorParts parts = FactoryBodies.BuildReplicator(bodyRoot, transform.lossyScale);
            _bodyRoot = bodyRoot;

            _hatchGlow = parts.HatchGlow;
            _hatchGlowMpb = new MaterialPropertyBlock();
            _emitFlash = parts.EmitFlash;
            _emitFlashMpb = new MaterialPropertyBlock();

            // MV-834: the replication beacon, built inactive — TickConsumption switches it on for
            // exactly the "robot fully inside" to "second twin emitted + linger" window.
            _replicationBeacon = parts.ReplicationBeacon;
            _replicationBeaconMpb = new MaterialPropertyBlock();

            // MV-1067: the guaranteed-arrival pull's own beam, built inactive — UpdatePullBeam aims and
            // switches it on for exactly the window a queued robot is mid-pull.
            _pullBeam = parts.PullBeam;

            // The status LED — green idle / red busy while it can still double a robot (MV-808), red
            // (spent) once capacity hits 0, off once destroyed (OnDestroyed hides it).
            _led = parts.Led;
            _ledMpb = new MaterialPropertyBlock();

            // MV-813: the big top-face beacon — same three-state colour as _led, just legible at
            // the play camera's scale.
            _statusRing = parts.StatusRing;
            _statusRingMpb = new MaterialPropertyBlock();

            // MV-775: the hatch a lured robot actually walks to and is drawn into, and the fan this
            // box spins continuously to read as powered before anything ever reaches it.
            _hatch = parts.Hatch;
            _hatchClosedLocalRotation = _hatch != null ? _hatch.localRotation : Quaternion.identity;
            _fan = parts.Fan;
            _outputLip = parts.OutputLip;
            _hazardDressing = parts.HazardDressing ?? System.Array.Empty<Transform>();
        }

        /// <summary>MV-1201: re-skins this box into a City Teleport Relay — hides World 2's hazard
        /// striping (Lee, 16 Oct: "they're not replicators in this world ... some other structure") and
        /// lays a steel mast (one gold ring, one gold eye lamp) plus a red base glow over the top. Same
        /// idempotent post-build re-skin idiom as <see cref="MowerHutch.ApplyReefSkin"/>/
        /// <see cref="MaxWorlds.Arena.AreaGate.ApplyCitySkin"/> — called once, from
        /// <see cref="MaxWorlds.Arena.BackyardPath"/>'s own City dressing branch, after this box has
        /// already built its World 2 default (see <see cref="BuildBody"/>). Touches no health, collider,
        /// hatch, ramp, queue or spawn behaviour — only dressing.</summary>
        public void ApplyCityRelaySkin()
        {
            if (_cityRelayRoot != null || _bodyRoot == null) return;

            for (int i = 0; i < _hazardDressing.Length; i++)
                if (_hazardDressing[i] != null) _hazardDressing[i].gameObject.SetActive(false);

            _cityRelayRoot = new GameObject("TeleportRelayDressing");
            _cityRelayRoot.transform.SetParent(_bodyRoot, worldPositionStays: false);
            _cityRelayRoot.AddComponent<KeepsOwnMaterial>();
            FactoryBodies.BuildTeleportRelayDressing(_cityRelayRoot.transform, transform.lossyScale);
        }

        /// <summary>MV-1120: the health bar Lee's World 2 device playthrough found missing —
        /// "Replicators have no health bar" — while a Mower Hutch carries one. Reuses
        /// <see cref="WorldHealthBar.Attach"/> exactly as gates/sentinels/robots/Max already do rather
        /// than hand-rolling a second bar implementation the way <see cref="MowerHutch"/> did: hidden
        /// at full health until this box is first damaged (the default, non-<c>alwaysShow</c> trigger
        /// rule), then visible while alive, and off the instant <see cref="IsAlive"/> goes false
        /// (<see cref="WorldHealthBar"/>'s own <c>Refresh</c> gates display on the source's own
        /// IsAlive — no separate hide-on-death wiring needed here, same as every other
        /// <see cref="IHealthReadout"/> in this codebase). No raw HP number
        /// (<c>showNumber: false</c>), matching the Mower Hutch's own hand-built plate, which never
        /// printed one either.</summary>
        private void BuildHealthBar()
        {
            WorldHealthBar.Attach(gameObject, this, ReplicatorBarHeightAboveCentre, ReplicatorBarWorldWidth,
                showNumber: false);
        }

        /// <summary>The hatch's own world position (MV-775) — where <see cref="TickLure"/> steers a
        /// lured robot, where the arrive gate in <see cref="TickConsumption"/> measures against, and
        /// where <see cref="TickIntake"/> draws a consumed robot to. Public so a test can read it back
        /// without re-deriving <see cref="FactoryBodies.BuildReplicator"/>'s own hatch-offset formula.</summary>
        public Vector3 HatchPosition => _hatch != null ? _hatch.position : transform.position;

        /// <summary>MV-807: the direction a queued robot lines up along, away from the hatch — the
        /// same -Z box-local face <see cref="FactoryBodies.BuildReplicator"/> put the hatch on
        /// (<c>hatchAt</c>'s own -Z offset), flattened to the ground plane since a queue is a walking
        /// line, not a ramp. World-space so it stays correct under whatever rotation the level authors
        /// this box at.</summary>
        private Vector3 HatchOutwardNormal
        {
            get
            {
                Vector3 n = -transform.forward;
                n.y = 0f;
                return n.sqrMagnitude > 0.0001f ? n.normalized : Vector3.back;
            }
        }

        /// <summary>MV-807: where the robot at queue index <paramref name="slot"/> steers to — a line
        /// leading away from the hatch along <see cref="HatchOutwardNormal"/>, slot 0 closest
        /// (<see cref="QueueSlotSpacing"/> out) and each further slot one more spacing beyond it. Public
        /// so a test can read a slot back without re-deriving this formula.</summary>
        public Vector3 QueueSlotPosition(int slot)
        {
            // MV-1488: every slot sits on open floor clear of cover (collider radius + 0.1 m); where the
            // straight line meets cover or a wall the line bends along open floor, spacing kept at 1.8 m.
            Vector3 dir = HatchOutwardNormal;
            Vector3 prev = HatchPosition;
            float y = prev.y;
            Vector3 pos = prev;
            for (int k = 0; k <= slot; k++)
            {
                pos = prev + dir * QueueSlotSpacing;
                if (!SlotClear(pos))
                {
                    for (int step = 1; step <= 18; step++)
                    {
                        bool found = false;
                        for (int sign = -1; sign <= 1 && !found; sign += 2)
                        {
                            Vector3 d = Quaternion.AngleAxis(sign * step * 10f, Vector3.up) * dir;
                            Vector3 c = prev + d * QueueSlotSpacing;
                            if (SlotClear(c)) { dir = d; pos = c; found = true; }
                        }
                        if (found) break;
                    }
                }
                if (!SlotClear(pos))   // MV-1494: no clear bend found - never leave the slot off the area
                    pos = AreaContainment.ClampToInterior(EnemyNavigation.Map, AreaContainment.ZoneAtFactory(EnemyNavigation.Map, transform.position), pos);
                pos.y = y;
                prev = pos;
            }
            return pos;
        }

        private const float QueueSlotCoverMargin = 0.1f;

        /// <summary>MV-1488: true when a robot standing at <paramref name="p"/> touches no cover and has
        /// walkable floor under it.</summary>
        private bool SlotClear(Vector3 p)
        {
            Vector3 c = new Vector3(p.x, GroundY + TwinSpotColliderRadius + 0.05f, p.z);
            if (Physics.CheckSphere(c, TwinSpotColliderRadius + QueueSlotCoverMargin, CoverLayer.Mask, QueryTriggerInteraction.Ignore))
                return false;
            MapData map = EnemyNavigation.Map;
            // MV-1494: a slot off the area's walkable interior is never clear - the guaranteed-arrival glide and the
            // stall nudge write position with collisions ignored, so a slot past a wall carried the robot through it.
            if (!AreaContainment.FitsInterior(map, AreaContainment.ZoneAtFactory(map, transform.position), p)) return false;
            if (map != null)
            {
                Vector3 snapped = map.SnapToWalkableSurface(transform.position, new Vector3(p.x, GroundY, p.z), MusterEdgeMargin);
                if (HorizontalDistance(snapped, p) > 0.05f) return false;
            }
            return true;
        }

        /// <summary>MV-1107: <see cref="IFactoryDoorFacing"/> — this box's own authored IN-face
        /// direction, the same one <see cref="HatchOutwardNormal"/> already resolves off
        /// <c>SetFacing</c>'s rotation. Always non-null: every Replicator carries a facing (defaulted
        /// to "S" by <see cref="MaxWorlds.Arena.WorldMapLoader"/>), unlike a shed, which carries
        /// none at all.</summary>
        Vector3? IFactoryDoorFacing.AuthoredDoorOutward => HatchOutwardNormal;

        /// <summary>MV-808: the output face's own world position — the same hatch-mirroring reasoning
        /// as <see cref="HatchPosition"/>, read off <see cref="_outputLip"/> instead of <see cref="_hatch"/>.</summary>
        public Vector3 OutputPosition => _outputLip != null ? _outputLip.position : transform.position;

        /// <summary>MV-808: the direction a twin walks away from the box on the output face — the
        /// opposite face to <see cref="HatchOutwardNormal"/> (+Z box-local, flattened), same reasoning.</summary>
        private Vector3 OutputOutwardNormal
        {
            get
            {
                Vector3 n = transform.forward;
                n.y = 0f;
                return n.sqrMagnitude > 0.0001f ? n.normalized : Vector3.forward;
            }
        }

        /// <summary>MV-808: true ground level — the box's own pivot sits at its vertical centre
        /// (<see cref="MaxWorlds.Arena.Map.MapData.GroundedCenter"/>), so this is always just the
        /// half-height below it. Used as the ramp foot's Y for both the Intake walk-up and the out-ramp
        /// foot, so the rise to <see cref="HatchPosition"/>'s elevated Y is always real, not merely
        /// however close a given robot's own resting height happens to land.</summary>
        private float GroundY => transform.position.y - transform.lossyScale.y * 0.5f;

        /// <summary>MV-808: the out-ramp's own foot, at true ground level — the single reference point
        /// both twins are placed near (each staggered slightly off it, see <see cref="TwinPlacement"/>).
        /// Public so a test can read it back without re-deriving this formula, the same reasoning
        /// <see cref="QueueSlotPosition"/> already documents for the in-ramp foot.</summary>
        public Vector3 OutRampFootPosition
        {
            get
            {
                Vector3 foot = OutputPosition + OutputOutwardNormal * QueueSlotSpacing;
                foot.y = GroundY;
                return foot;
            }
        }

        // --- Exit zone (MV-998) — no robot may come to rest on this box's own ramps. Registered/
        // unregistered off OnEnable/OnDisable, same idiom as EnemySpawner's own exit zone. ---

        private void OnEnable() => FactoryExitZones.Register(this);
        private void OnDisable() => FactoryExitZones.Unregister(this);

        /// <summary>Same margin/reasoning as <see cref="EnemySpawner"/>'s own muster-point resolution.</summary>
        private const float MusterEdgeMargin = 0.5f;

        public bool ExitZoneContains(Vector3 point) =>
            FactoryExitZone.InsideReplicatorZone(point, OutRampFootPosition, HatchPosition);

        /// <summary>MV-998 (Change 2): a twin (or anything else resting near this box) walks
        /// <see cref="FactoryMouth.MusterDistance"/> out along <see cref="OutputOutwardNormal"/> before
        /// it is allowed to rest — same "past the ramp, not still standing on it" idiom
        /// <see cref="EnemySpawner"/>'s own hutch muster point uses.</summary>
        public Vector3 MusterPointFor(Vector3 restingPoint, int slotIndex)
        {
            Vector3 raw = FactoryMouth.MusterPoint(OutRampFootPosition, OutputOutwardNormal, slotIndex);
            MapData map = EnemyNavigation.Map;
            if (map == null) return raw;
            return AreaContainment.ClampToInterior(map, AreaContainment.ZoneAtFactory(map, transform.position),
                map.SnapToWalkableSurface(transform.position, raw, MusterEdgeMargin));   // MV-1494
        }

        /// <summary>MV-808: where twin <paramref name="twinIndex"/> (0 or 1) actually lands — the
        /// out-ramp foot, staggered sideways so the pair doesn't overlap (still well within the 1.2 m
        /// the ticket's own test tolerates).</summary>
        private Vector3 TwinPlacement(int twinIndex)
        {
            Vector3 side = transform.right; side.y = 0f;
            side = side.sqrMagnitude > 0.0001f ? side.normalized : Vector3.right;
            return OutRampFootPosition + side * (twinIndex == 0 ? -0.4f : 0.4f);
        }

        /// <summary>MV-808: hands a just-spawned twin its out-ramp position and an outward facing,
        /// overriding wherever <see cref="EnemySpawner.SpawnKind"/> put it — <paramref name="spawned"/>
        /// is <see cref="EnemySpawner.SpawnExact"/>'s own return, empty when a population cap ate the
        /// spawn (nothing to place in that case).</summary>
        private void PlaceAtOutRamp(List<RobotEnemy> spawned, int twinIndex, Vector3 spot)
        {
            if (spawned.Count == 0) return;
            RobotEnemy e = spawned[0];
            e.transform.position = spot;
            Vector3 face = OutputOutwardNormal;
            if (face.sqrMagnitude > 0.0001f) e.transform.rotation = Quaternion.LookRotation(face, Vector3.up);
            // MV-828 D3: Apply() reset the twin's AreaIndex to 0 (SpawnKind -> Take -> Apply) — a twin
            // belongs to the box that made it, or it can never be re-assigned once its own
            // TwinNoReplicateSeconds window lapses.
            e.SetAreaIndex(AreaIndex);
        }

        /// <summary>MV-1442: how far from the OUT pad a twin may be placed to find a free spot.</summary>
        public const float TwinSpotSearchRadius = 3f;
        /// <summary>MV-1442: how long an emission waits before retrying when no free spot exists.</summary>
        public const float TwinSpotRetrySeconds = 0.5f;
        private const float TwinSpotCoverMargin = 0.1f;
        private const float TwinSpotColliderRadius = 0.55f;   // the largest robot collider (Bruiser)
        private float _twinHoldTimer;

        /// <summary>MV-1508: seconds the hatch stays shut after an intake finishes (City relays only).</summary>
        private float _intakeHold;

        public const float DefaultCityRatePercent = 70f;
        public const float DefaultCityTwinNoRelaySeconds = 8f;

        /// <summary>MV-1508: true once <see cref="ApplyCityRelaySkin"/> has run - the City Teleport Relay.</summary>
        public bool IsCityRelay => _cityRelayRoot != null;

        /// <summary>MV-1508: City relay production rate as a fraction of World 2's output (Settings: Relays).</summary>
        public static float CityRate => Mathf.Clamp(DevTuning.Or(DevTuning.RelayRatePercent, DefaultCityRatePercent), 25f, 150f) / 100f;

        /// <summary>MV-1508: the City relay cycle - the Settings override if set, else 2.0 s / rate.</summary>
        public static float CityCycleSeconds => Mathf.Clamp(DevTuning.Or(DevTuning.RelayCycleSeconds, CycleSeconds / CityRate), 0.2f, 30f);

        public float EffectiveCycleSeconds => IsCityRelay ? CityCycleSeconds : CycleSeconds;
        public float EffectiveStaggerSeconds => IsCityRelay ? EmitStaggerSeconds / CityRate : EmitStaggerSeconds;
        public float EffectiveTwinNoRelaySeconds => IsCityRelay
            ? Mathf.Clamp(DevTuning.Or(DevTuning.TwinNoRelaySeconds, DefaultCityTwinNoRelaySeconds), 0f, 20f)
            : TwinNoReplicateSeconds;

        /// <summary>MV-1442: the nearest spot within <see cref="TwinSpotSearchRadius"/> of the OUT pad that is
        /// at least <see cref="EnemySeparation.DefaultMinDistance"/> from every live robot and clear of cover
        /// by a robot's collider radius + 0.1 m. False when there is none — the caller delays and retries,
        /// never stacks a twin.</summary>
        public bool TryFindTwinSpot(out Vector3 spot)
        {
            Vector3 foot = OutRampFootPosition;
            IReadOnlyList<RobotEnemy> active = RobotEnemy.Active;
            const int Angles = 12;
            for (int ring = 0; ring <= 5; ring++)
            {
                float r = ring * 0.6f;
                int n = ring == 0 ? 1 : Angles;
                for (int a = 0; a < n; a++)
                {
                    float ang = a * (Mathf.PI * 2f / Angles);
                    Vector3 c = foot + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * r;
                    if (!AreaContainment.FitsInterior(EnemyNavigation.Map, AreaContainment.ZoneAtFactory(EnemyNavigation.Map, transform.position), c))
                        continue;   // MV-1494: a twin is never placed outside its area's walls
                    bool clear = true;
                    for (int i = 0; i < active.Count && clear; i++)
                    {
                        RobotEnemy o = active[i];
                        if (o == null || !o.IsAlive) continue;
                        Vector3 d = o.transform.position - c; d.y = 0f;
                        if (d.magnitude < EnemySeparation.DefaultMinDistance) clear = false;
                    }
                    if (!clear) continue;
                    if (Physics.CheckSphere(c + Vector3.up * (TwinSpotColliderRadius + 0.05f),
                            TwinSpotColliderRadius + TwinSpotCoverMargin, CoverLayer.Mask, QueryTriggerInteraction.Ignore))
                        continue;
                    spot = c;
                    return true;
                }
            }
            spot = foot;
            return false;
        }

        /// <summary>MV-1548: the fittings riding this machine (registered by <see cref="ShedFitting.Bind"/>).</summary>
        public System.Collections.Generic.List<ShedFitting> Fittings { get; } = new System.Collections.Generic.List<ShedFitting>();

        /// <summary>MV-1592: fed by at least one live pylon (MV-1304) — body and guns are both immune.</summary>
        public bool IsShielded => Pylon.LiveFeedersOf(Id) > 0;

        public void OnShieldBlocked(Vector3 point) => _relayDome?.FlashBlocked();

        private readonly DeviceDetonation _detonation = new DeviceDetonation();

        /// <summary>MV-1681: advances the pylon-detonation fuse; on completion the box dies through its ordinary
        /// destroyed path. A replicator has no death-throes surge to skip.</summary>
        public void TickDetonation(float dt)
        {
            if (_health == null) return;
            if (_detonation.Tick(dt, Id, IsAlive, transform)) _health.TakeDamage(_health.Current);
        }

        public void TakeDamage(in DamageInfo info)
        {
            if (!IsAlive) return;
            if (!DamageRules.Applies(info.Attacker, Team)) return; // robots can't wreck their own box
            // MV-1592: the pylon dome comes FIRST and covers the guns too — nothing takes damage.
            // MV-1304: a relay fed by at least one live pylon takes no damage at all (player hit and
            // Team.Neutral hit alike, both already cleared DamageRules.Applies above).
            if (IsShielded)
            {
                HudSignals.EmitDomeBlocked(info.Point);
                OnShieldBlocked(info.Point);
                return;
            }
            // MV-1548: guns first — body is shielded while any fitting lives.
            if (ShedFitting.AbsorbBodyHit(Fittings, info, transform.position)) return;
            HudSignals.EmitDamage(transform.position + Vector3.up * 1.2f, info.Amount);
            _health.TakeDamage(info.Amount);
        }

        /// <summary>MV-820 R1/R2: assigns up to <see cref="MaxQueueSlots"/> nearest eligible robots in
        /// this box's own area to its queue. Public and un-timer-gated by design, same "an EditMode
        /// test can drive it directly" reasoning as <see cref="MowerHutch.TickMobility"/> — but nothing
        /// calls this on a timer any more: R1 (area entry, see <see cref="OnAreaEntered"/>) and R2
        /// (an instant refill the moment a slot frees, see <see cref="TickConsumption"/>) are the only
        /// two callers in shipped gameplay.
        ///
        /// No radius, no state screen, no field-wide ceiling, no timeout — Lee's rules removed all four
        /// (MV-820): an eligible robot's distance and area membership are the only things that matter.</summary>
        public void TickLure()
        {
            if (!IsAlive) return;
            if (_capHeld) return;   // MV-1488: never idle in a held queue

            while (_queue.Count < EffectiveQueueCap)
            {
                RobotEnemy nearest = NearestEligible();
                if (nearest == null) break; // nobody left in this area to assign
                _queue.Add(nearest);
                nearest.SeekReplicator(QueueSlotPosition(_queue.Count - 1), _queue.Count == 1);
            }
        }

        /// <summary>MV-1488: seconds between re-checks of whether intake is held by the world's alive cap.</summary>
        public const float CapRecheckSeconds = 0.5f;
        private bool _capHeld;
        private float _capRecheckTimer;
        private const float RelureSeconds = 1f;   // MV-1501
        private float _relureTimer;

        /// <summary>MV-1488: true while this relay cannot take a robot in because the area is at the
        /// world's alive cap - it keeps no queue and does not lure while held.</summary>
        public bool IntakeHeldByAliveCap => _capHeld;

        private void RefreshCapHold()
        {
            _capRecheckTimer = CapRecheckSeconds;
            bool held = !HasRoomUnderAliveCap();
            if (held == _capHeld) return;
            _capHeld = held;
            if (_capHeld) ReleaseAllAssignees();
            else if (_playerInArea) TickLure();   // room again: resume luring
        }

        /// <summary>MV-872: the queue can never hold more than the box's own remaining
        /// <see cref="capacity"/> can honour — a robot must never be pulled out of the fight for a
        /// slot the box can no longer pay off. <see cref="MaxQueueSlots"/> is the separate physical
        /// ceiling (how many can ever fit in the line at once); this is whichever of the two is
        /// smaller.</summary>
        // MV-1683: the doubling limit is back, from the device production table (replicatorDoublings for a
        // World 2 replicator, relayDoublings for a City relay) for the area the box sits in. The authored
        // capacity stays ignored; the authored garrison is never reduced - only doubling is limited.
        private DeviceProduction _production = new DeviceProduction();
        private int _prodArea = 1;
        private int _prodAreaCount = 1;

        /// <summary>MV-1683: binds this box to its world's production table and the area it sits in.</summary>
        public void SetProduction(DeviceProduction production, int area, int areaCount)
        {
            _production = production ?? new DeviceProduction();
            _prodArea = Mathf.Max(1, area);
            _prodAreaCount = Mathf.Max(1, areaCount);
        }

        /// <summary>MV-1683: how many doublings this box may ever perform.</summary>
        public int DoublingLimit => DeviceProduction.AtInt(
            IsCityRelay ? _production.relayDoublings : _production.replicatorDoublings, _prodArea, _prodAreaCount);

        /// <summary>MV-1683: the box has emitted every doubling it is allowed - shows the spent LED, accepts nothing.</summary>
        public bool IsSpent => CompletedPairs >= DoublingLimit;

        // Pairs finished plus pairs already taken in and not yet finished: nothing more is accepted once this
        // reaches the limit, so a full queue cannot overshoot it.
        private bool DoublingsExhausted =>
            CompletedPairs + _pending.Count + (_intakeRobot != null ? 1 : 0) >= DoublingLimit;

        private int EffectiveQueueCap => DoublingsExhausted ? 0 : MaxQueueSlots;

        /// <summary>MV-820 Change 1's filter, factored out (MV-869) so the population/Replicator probe
        /// can fold an eligible-count for a given area into its own single walk of
        /// <see cref="RobotEnemy.Active"/> instead of re-implementing (and risking drifting from) this
        /// box's own rule: alive, not a Lurker/Turret (they cannot walk to a box — kept, MV-688/MV-691),
        /// not a Dreadnought (MV-1217: garrison-only by design — never lured), not tagged NoReplicate,
        /// not already assigned to this or any other box
        /// (<see cref="RobotEnemy.IsAssignedToReplicator"/>), physically in <paramref name="areaIndex"/>,
        /// AND on the same combat level (<see cref="CombatLevel.SameLevel"/>) as <paramref name="replicatorPosition"/>
        /// (MV-1086: a10/a11/a12 hold floor and deck robots under one area id — MV-944's "floor and deck
        /// fight separately" rule has a replicator-shaped hole without this, and a floor box's own
        /// guaranteed-arrival glide (MV-1066) will drag a deck robot right off its own level to close it).
        /// Distance is deliberately not part of this predicate — <see cref="NearestEligible"/> ranks by
        /// it separately; the probe only needs a count.</summary>
        public static bool IsEligibleFor(RobotEnemy r, int areaIndex, Vector3 replicatorPosition) =>
            r != null && r.IsAlive
            && r.Kind != EnemyKind.Lurker && r.Kind != EnemyKind.Turret && r.Kind != EnemyKind.Dreadnought
            && !r.NoReplicate && !r.IsAssignedToReplicator
            && !r.ReplicatorLureLockedOut   // MV-1501: gave up on a relay it could not reach; not lured again yet
            && r.AreaIndex == areaIndex
            && CombatLevel.SameLevel(EnemyNavigation.Map, replicatorPosition, r.transform.position);

        /// <summary>MV-820 Change 1: the nearest-by-straight-line-distance robot that passes
        /// <see cref="IsEligibleFor"/> for THIS box's own area (<see cref="AreaIndex"/>). Null if nobody
        /// qualifies.</summary>
        private RobotEnemy NearestEligible()
        {
            IReadOnlyList<RobotEnemy> active = RobotEnemy.Active;
            Vector3 pos = transform.position;
            RobotEnemy nearest = null;
            float nearestDist = float.MaxValue;
            for (int i = 0; i < active.Count; i++)
            {
                RobotEnemy r = active[i];
                if (!IsEligibleFor(r, AreaIndex, pos)) continue;

                float dist = Vector3.Distance(r.transform.position, pos);
                if (dist < nearestDist) { nearestDist = dist; nearest = r; }
            }
            return nearest;
        }

        /// <summary>MV-1430: robots alive in this box's own area (garrison included - they count but are never removed).</summary>
        public int AliveInArea()
        {
            IReadOnlyList<RobotEnemy> active = RobotEnemy.Active;
            int count = 0;
            for (int i = 0; i < active.Count; i++)
                if (active[i] != null && active[i].IsAlive && active[i].AreaIndex == AreaIndex) count++;
            return count;
        }

        /// <summary>MV-1430: true while fewer than the world's <c>aliveCap</c> robots are alive in this area
        /// (always true for a world that does not author one).</summary>
        public bool HasRoomUnderAliveCap()
        {
            int cap = _spawner != null ? _spawner.AliveCap : 0;
            return cap <= 0 || AliveInArea() < cap;
        }

        /// <summary>MV-1066 Step 2.4: the REPL telemetry row's own "elig" field — how many of
        /// <see cref="RobotEnemy.Active"/> currently pass <see cref="IsEligibleFor"/> for this box's
        /// own area. Same walk <see cref="NearestEligible"/> does, just counting instead of ranking.</summary>
        private int CountEligible()
        {
            IReadOnlyList<RobotEnemy> active = RobotEnemy.Active;
            Vector3 pos = transform.position;
            int count = 0;
            for (int i = 0; i < active.Count; i++)
                if (IsEligibleFor(active[i], AreaIndex, pos)) count++;
            return count;
        }

        /// <summary>MV-820 R1/R3: the area-entry signal (<see cref="AreaAccumulationDirector.PlayerCrossedIntoArea"/>,
        /// wired in <see cref="Start"/>; public so an EditMode test can drive it directly). Fills this
        /// box's queue the instant Max physically crosses into its own area; releases every current
        /// assignee back to ordinary attack AI the instant he crosses into any OTHER area — the tracker
        /// only ever advances, so "any other" always means "moved on".</summary>
        public void OnAreaEntered(int enteredArea)
        {
            if (!IsAlive) return;
            _playerInArea = enteredArea == AreaIndex;
            if (_playerInArea) { RefreshCapHold(); TickLure(); }
            else ReleaseAllAssignees();
        }

        /// <summary>MV-820 Change 2/3: every currently queued assignee resumes ordinary Chase/attack AI
        /// — capacity just hit 0, the box died, or Max moved on to another area. A robot mid-Intake is
        /// handled separately by <see cref="OnDestroyed"/>'s own comment on that case.</summary>
        private void ReleaseAllAssignees()
        {
            for (int i = 0; i < _queue.Count; i++)
            {
                RobotEnemy r = _queue[i];
                if (r != null && r.IsAlive) r.CancelReplicatorSeeking();
            }
            _queue.Clear();
        }

        /// <summary>Watches every robot this box has lured, draws the one at the hatch through the
        /// Intake beat, then ticks the Cycle/Output timers on whatever's already inside (MV-775).
        /// Public and explicitly dt-parameterized, same <see cref="MowerHutch.TickMobility"/> reasoning
        /// as <see cref="TickLure"/> above — a test drives this directly with a synthetic dt.</summary>
        public void TickConsumption(float dt)
        {
            if (!IsAlive) return;

            // MV-1066 Step 2.1: resolve "is Max physically in this box's area" fresh off the area
            // director's own live-position tracker every tick — never solely off the
            // PlayerCrossedIntoArea crossing event, which a resume/checkpoint edge case can land Max
            // past without ever firing (the same class of bug MV-1047 already fixed once for Start,
            // but for any OTHER way _playerInArea could go stale). Gated on an actual change so this
            // costs one int compare per tick, not a NearestEligible rescan — OnAreaEntered's own
            // TickLure/ReleaseAllAssignees transition already handles the real work and must stay off
            // the hot path when nothing has changed.
            if (_areaDirector != null)
            {
                bool reallyInArea = _areaDirector.PhysicalArea == AreaIndex;
                if (reallyInArea != _playerInArea)
                {
                    _playerInArea = reallyInArea;
                    if (_playerInArea) { RefreshCapHold(); TickLure(); }
                    else ReleaseAllAssignees();
                }
            }

            // MV-813: free-running, independent of every other beat here — the status ring pulses off
            // this alone, whether or not anything is actually happening.
            _statusRingPulseTime += dt;

            // MV-1488: re-check the alive cap every CapRecheckSeconds so robots never flip-flop.
            _capRecheckTimer -= dt;
            if (_capRecheckTimer <= 0f) RefreshCapHold();

            // MV-1501: a robot that gave up on this relay (no progress for 3 s) is locked out for a while and
            // is then lured again - so a free queue slot is re-offered once a second, not only on events.
            _relureTimer -= dt;
            if (_relureTimer <= 0f)
            {
                _relureTimer = RelureSeconds;
                if (_playerInArea && !_capHeld && _queue.Count < EffectiveQueueCap) TickLure();
            }

            // MV-807: a queued robot that died, got converted, or is otherwise no longer eligible is
            // dropped and every remaining slot behind it closes up — re-targeted onto its new slot.
            // MV-828 D1: IsAssignedToReplicator (not a bare Current check) is what "still belongs to
            // this queue" means — a robot tagged mid-Telegraph/Lunge (SeekReplicator's own pending
            // hand-off) hasn't reached ReplicatorSeeking yet but is still this box's, and the OLD
            // Current-only check dropped it here on the very next tick, refilling its slot out from
            // under it and leaving it to seek a slot it no longer owned once Recover finally ran.
            // MV-1086: re-checked every tick, not just at assignment time — a robot already queued or
            // gliding that is no longer on this box's own combat level (see IsEligibleFor) is released
            // back to its own behaviour the same as one that died or got reassigned.
            bool queueClosedUp = false;
            Vector3 boxPos = transform.position;
            for (int i = _queue.Count - 1; i >= 0; i--)
            {
                RobotEnemy r = _queue[i];
                if (r == null || !r.IsAlive || !r.IsAssignedToReplicator
                    || !CombatLevel.SameLevel(EnemyNavigation.Map, boxPos, r.transform.position))
                {
                    if (r != null && r.IsAlive && r.IsAssignedToReplicator) r.CancelReplicatorSeeking();
                    _queue.RemoveAt(i);
                    queueClosedUp = true;
                }
            }
            if (queueClosedUp)
            {
                RetargetQueue();
                // MV-820 R2: a slot just closed up (a queued robot died or dropped out) — refill it
                // immediately rather than waiting for the next area-entry event. A no-op if capacity is
                // spent or nobody eligible remains in this box's area.
                TickLure();
            }

            // MV-807: only the robot at slot 0 — nearest the hatch — is ever eligible for Intake. The
            // rest of the queue is still walking toward its own slot further back.
            // MV-1683: out of doublings - nothing queued is taken in; release whoever was lured.
            if (DoublingsExhausted && _queue.Count > 0) ReleaseAllAssignees();

            if (_intakeRobot == null && _intakeSeq == null && _intakeHold <= 0f && _queue.Count > 0 && !DoublingsExhausted)   // MV-1508: hold between intakes
            {
                RobotEnemy head = _queue[0];
                // MV-808: horizontal-only — QueueSlotPosition's own Y sits at the hatch's elevation
                // (see HatchPosition), while a robot arriving to walk the ramp is at true ground level
                // (GroundY) until TickIntake lifts it. A 3D distance here would gate arrival on a
                // vertical gap ArriveTolerance was never sized to cover; TickReplicatorSeeking's own
                // steering already ignores Y for the same reason.
                bool atSlot = HorizontalDistance(head.transform.position, QueueSlotPosition(0)) <= ArriveTolerance;
                // MV-820 Change 6: intake is never gated on room any more — consuming this robot and
                // owing back at least the guaranteed first twin (which now ignores the global budget
                // too, see below) is net zero.
                // MV-1430: a world's aliveCap bounds it - no intake (so nothing emitted) while the area is full.
                if (atSlot && HasRoomUnderAliveCap())
                {
                    // At its slot: hand its position over to the Intake beat rather than despawning it
                    // here outright — TickIntake is what actually draws it in and despawns it. Slot 1
                    // (if occupied) is promoted to slot 0 and re-targeted immediately, same tick.
                    _queue.RemoveAt(0);
                    RetargetQueue();
                    _intakeRobot = head;
                    _intakeStartPos = head.transform.position;
                    _takenInTotal++; // MV-1066 Step 2.4: the REPL row's own "taken" field

                    // MV-823: the walk-in is authored fresh per robot — distance / the robot's own
                    // MoveSpeed (floored at MinIntakeWalkSpeed), so a Brute's walk genuinely takes longer
                    // than a Rusher's rather than both sharing one flat duration.
                    _intakeRampFoot = _intakeStartPos; _intakeRampFoot.y = GroundY;
                    float walkDistance = Vector3.Distance(_intakeRampFoot, HatchPosition);
                    // MV-828 change 5: the robot's own LIVE speed (world overrides included, e.g. the
                    // World 2 Rusher's 2.4) — EnemyArchetype.Of(head.Kind) is the base table, which
                    // never reflects a per-world restat and made every intake walk read at the wrong pace.
                    float walkSpeed = Mathf.Max(head.EffectiveMoveSpeed, MinIntakeWalkSpeed);
                    float walkSeconds = walkDistance / walkSpeed;
                    _intakeSeq = new AnimSequence(new[]
                    {
                        new AnimStep(0f, HatchOpenSeconds, AnimEase.OutQuad),                 // 0: hatch open
                        new AnimStep(0f, walkSeconds, AnimEase.Linear),                        // 1: walk to hatch
                        new AnimStep(walkSeconds, PassThroughSeconds, AnimEase.InQuad),        // 2: pass-through + shrink
                        new AnimStep(walkSeconds + PassThroughSeconds + HatchCloseDelaySeconds,
                            HatchCloseSeconds, AnimEase.OutQuad),                              // 3: hatch close
                    });

                    // MV-1508: a City relay at rate r stays shut for (1/r - 1) x one intake's duration, so a full
                    // queue yields r x today's output (the intake cadence is what bounds a relay's throughput).
                    _intakeHold = IsCityRelay
                        ? Mathf.Max(0f, (1f / CityRate - 1f) * (walkSeconds + PassThroughSeconds + HatchCloseDelaySeconds + HatchCloseSeconds))
                        : 0f;

                    head.BeginReplicatorIntake();
                    // MV-820 R2: the instant Intake takes the head, the next nearest eligible robot is
                    // assigned to the slot that just freed, same tick.
                    TickLure();
                }
            }

            // MV-823: keeps ticking through the hatch-close tail even after the robot itself has
            // despawned (see TickIntake) — _intakeRobot goes null the instant the robot passes fully
            // through, but the hatch still has HatchCloseDelaySeconds + HatchCloseSeconds left to run.
            if (_intakeRobot != null || _intakeSeq != null) TickIntake(dt);

            if (_twinHoldTimer > 0f) _twinHoldTimer -= dt;
            if (_intakeHold > 0f && _intakeSeq == null) _intakeHold -= dt;   // MV-1508
            float cycleS = EffectiveCycleSeconds, staggerS = EffectiveStaggerSeconds, twinNoRelayS = EffectiveTwinNoRelaySeconds;
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                PendingEmission p = _pending[i];
                float timer = p.Timer + dt;
                bool firstEmitted = p.FirstEmitted;

                // MV-1442: a twin is never placed on top of another robot — with no free spot near the OUT pad
                // the emission waits TwinSpotRetrySeconds and tries again.
                Vector3 twinSpot = default;
                bool emissionDue = (!firstEmitted && timer >= cycleS)
                                   || (firstEmitted && timer >= cycleS + staggerS);
                if (emissionDue && (_twinHoldTimer > 0f || !TryFindTwinSpot(out twinSpot)))
                {
                    if (_twinHoldTimer <= 0f) _twinHoldTimer = TwinSpotRetrySeconds;
                    _pending[i] = new PendingEmission(p.Kind, timer, firstEmitted, p.InputNoDrops);
                    continue;
                }

                // MV-1430: the cycle holds (never drops) while the area is at the world's aliveCap.
                if (timer >= cycleS && !firstEmitted && !HasRoomUnderAliveCap())
                {
                    _pending[i] = new PendingEmission(p.Kind, cycleS, false, p.InputNoDrops);
                    continue;
                }
                if (firstEmitted && timer >= cycleS + staggerS && !HasRoomUnderAliveCap())
                {
                    _pending[i] = new PendingEmission(p.Kind, cycleS + staggerS, true, p.InputNoDrops);
                    continue;
                }

                if (!firstEmitted && timer >= cycleS)
                {
                    // MV-809: release the held reservation — bookkeeping only now (MV-820 Change 6
                    // means this spawn no longer needs the freed slot to look free to itself; it's
                    // guaranteed regardless). MV-817: ignorePerFactoryCap true — a Replicator's own
                    // EnemySpawner authors maxLiveEnemies/startingRobots defaults meant for an ordinary
                    // factory stream, and EffectiveMaxLiveEnemies ramps from 0 early in a run. MV-820:
                    // ignoreGlobalRoom true — consuming the robot that produced this twin already freed
                    // the field-wide budget by exactly one, so this call can never come back short.
                    EnemySpawner.ReleaseReplicatorReservation();
                    List<RobotEnemy> firstSpawn = _spawner.SpawnExact(p.Kind, 1, twinNoRelayS,
                        ignorePerFactoryCap: true, ignoreGlobalRoom: true);
                    // MV-808: place the twin at the out-ramp foot itself — the spawner's own door/mouth
                    // placement is for the ordinary emergence walk, not this box's own theatre.
                    PlaceAtOutRamp(firstSpawn, twinIndex: 0, twinSpot);
                    if (p.InputNoDrops && firstSpawn.Count > 0) firstSpawn[0].TagNoDrops(); // MV-1396
                    firstEmitted = true;
                }

                if (firstEmitted && timer >= cycleS + staggerS)
                {
                    if (!p.FirstEmitted && !TryFindTwinSpot(out twinSpot))   // MV-1442: the first twin took the spot above
                    {
                        _twinHoldTimer = TwinSpotRetrySeconds;
                        _pending[i] = new PendingEmission(p.Kind, timer, true, p.InputNoDrops);
                        continue;
                    }
                    // MV-809: the second twin is opportunistic, never guaranteed — only spawns if
                    // genuine room exists beyond what's already reserved elsewhere. Measured via
                    // Emitted (monotonic, this spawner only) rather than assuming success, since
                    // SpawnExact silently emits 0 when GlobalHasRoom is false. MV-817: ignorePerFactoryCap
                    // true, same reasoning as the first twin above.
                    // MV-1394: the second twin re-queues (no NoReplicate tag) while Max is in this area
                    // and the line has a free slot; otherwise it chases Max with the usual tag.
                    bool requeue = _playerInArea && !_capHeld && !DoublingsExhausted && _queue.Count < MaxQueueSlots;
                    int emittedBefore = _spawner.Emitted;
                    List<RobotEnemy> spawned = _spawner.SpawnExact(p.Kind, 1,
                        requeue ? 0f : twinNoRelayS, ignorePerFactoryCap: true);
                    if (_spawner.Emitted > emittedBefore)
                    {
                        PlaceAtOutRamp(spawned, twinIndex: 1, twinSpot); // MV-808
                        if (spawned.Count > 0) spawned[0].TagNoDrops(); // MV-1396: the added robot never drops
                        _emitFlashTimer = TwinFlashSeconds; // MV-693 Reads: the twin flash, seeded here
                        CompletedPairs++;
                        if (requeue && spawned.Count > 0)
                        {
                            _queue.Add(spawned[0]);
                            spawned[0].SeekReplicator(QueueSlotPosition(_queue.Count - 1), _queue.Count == 1);
                        }
                    }
                    _pending.RemoveAt(i);
                    continue;
                }

                _pending[i] = new PendingEmission(p.Kind, timer, firstEmitted, p.InputNoDrops);
            }

            // MV-823 change 2: "from the moment the robot is fully inside" (i.e. it's landed in
            // _pending — not merely walking through the hatch) "until the second twin has emitted" (the
            // pending loop above just removed it) "(plus 0.4 s linger)". Driven here, not LateUpdate, so
            // a synthetic-dt test can read the resolved renderer state straight back.
            bool pendingActive = _pending.Count > 0;
            if (pendingActive) _replicationLingerTimer = ReplicationLightLingerSeconds;
            else if (_replicationLingerTimer > 0f) _replicationLingerTimer = Mathf.Max(0f, _replicationLingerTimer - dt);
            _replicationLightOn = pendingActive || _replicationLingerTimer > 0f;

            // MV-828 D2: entry and slot-close are not the only assignment triggers — while Max is
            // standing in this box's own area, has capacity, and a slot sits empty, re-run assignment
            // on LureRetryIntervalSeconds regardless of what triggered the last one. Reset (not merely
            // left to drift) the instant the condition stops holding, so it always fires promptly again
            // the next time a slot actually opens rather than however much of a stale interval happens
            // to be left over.
            if (_playerInArea && _queue.Count < EffectiveQueueCap)
            {
                _lureRetryTimer -= dt;
                if (_lureRetryTimer <= 0f)
                {
                    TickLure();
                    _lureRetryTimer = LureRetryIntervalSeconds;
                }
            }
            else
            {
                _lureRetryTimer = 0f;
            }

            // MV-1066 Step 2.4: a REPL row to the session events CSV every ReplTelemetryIntervalSeconds
            // while Max is in this box's own area — area, box id, in, cap, queue count, eligible count,
            // taken-in total. Reset the instant he leaves, same "always fires promptly next time" reason
            // as the lure retry timer just above, not merely left to drift.
            if (_playerInArea)
            {
                _replTelemetryTimer -= dt;
                if (_replTelemetryTimer <= 0f)
                {
                    Bootstrap.ActiveSessionRecorder?.RecordEvent(DateTime.UtcNow, "REPL",
                        $"area={AreaIndex} box={Id} in=1 cap={capacity} q={_queue.Count}/{EffectiveQueueCap}" +
                        $" elig={CountEligible()} taken={_takenInTotal}");
                    _replTelemetryTimer = ReplTelemetryIntervalSeconds;
                }
            }
            else
            {
                _replTelemetryTimer = 0f;
            }

            _beaconStrobeTime += dt;
            UpdateReplicationLight();
            UpdatePullBeam();
        }

        /// <summary>MV-1067: "a green beam ... from the hatch to the robot for the whole pull" — scans
        /// the queue in slot order (nearest first) for the first robot currently mid-pull
        /// (<see cref="RobotEnemy.IsInGuaranteedArrivalGlide"/>) and aims the beam at it; off the
        /// instant nothing in the queue is being pulled (never left pointing at a stale position). Does
        /// not need to consider <see cref="_intakeRobot"/> — once a robot reaches Intake,
        /// IsInGuaranteedArrivalGlide reads false for it, which is exactly the point: the pull is over
        /// and the normal Intake beat has taken over instead.</summary>
        private void UpdatePullBeam()
        {
            if (_pullBeam == null) return;

            RobotEnemy pulled = null;
            for (int i = 0; i < _queue.Count; i++)
            {
                if (_queue[i] != null && _queue[i].IsInGuaranteedArrivalGlide) { pulled = _queue[i]; break; }
            }

            if (pulled != null)
            {
                _pullBeam.SetPosition(0, HatchPosition);
                _pullBeam.SetPosition(1, pulled.transform.position);
                _pullBeam.startColor = ReplicationLightColor;
                _pullBeam.endColor = ReplicationLightColor;
                _pullBeam.gameObject.SetActive(true);
            }
            else
            {
                _pullBeam.gameObject.SetActive(false);
            }
        }

        /// <summary>MV-1067: true while the pull beam is live — read back by an EditMode test the same
        /// way every other resolved-value probe in this file is (see <see cref="QueueCount"/>'s own doc
        /// comment).</summary>
        public bool PullBeamActive => _pullBeam != null && _pullBeam.gameObject.activeSelf;

        /// <summary>MV-834: paints/toggles <see cref="_replicationBeacon"/> off <see cref="_replicationLightOn"/>
        /// — fully inactive when off ("the difference must be unmistakable", MV-823's own words, still
        /// true here), strobing 60%-100% at <see cref="BeaconStrobeHz"/> when on.</summary>
        private void UpdateReplicationLight()
        {
            if (_replicationBeacon != null)
            {
                _replicationBeacon.gameObject.SetActive(_replicationLightOn);
                if (_replicationLightOn)
                {
                    float phase = Mathf.Sin(_beaconStrobeTime * BeaconStrobeHz * Mathf.PI * 2f) * 0.5f + 0.5f;
                    float mult = Mathf.Lerp(BeaconStrobeMin, BeaconStrobeMax, phase);
                    Color c = ReplicationLightColor * mult;
                    _replicationBeacon.GetPropertyBlock(_replicationBeaconMpb);
                    _replicationBeaconMpb.SetColor("_BaseColor", c);
                    _replicationBeaconMpb.SetColor("_EmissionColor", c * 2f);
                    _replicationBeacon.SetPropertyBlock(_replicationBeaconMpb);
                }
            }
        }

        /// <summary>MV-775 Intake beat, rebuilt on MV-823's own <see cref="AnimSequence"/> (hatch open ->
        /// walk -> pass-through+shrink -> hatch close — see where <see cref="_intakeSeq"/> is authored in
        /// <see cref="TickConsumption"/>). Driving the robot's position directly (rather than its own
        /// SafeMove) is what pins its resolved position to the hatch/hull rather than wherever
        /// <see cref="ArriveTolerance"/> first let it through — see <see cref="RobotEnemy.IsBeingDrawnIn"/>.
        /// Keeps running after the robot itself has despawned (<see cref="_intakeRobot"/> null but
        /// <see cref="_intakeSeq"/> not) purely to finish swinging the hatch shut.</summary>
        private void TickIntake(float dt)
        {
            if (_intakeSeq == null)
            {
                _intakeRobot = null;
                return;
            }

            RobotEnemy r = _intakeRobot;
            if (r != null && !r.IsAlive)
            {
                // MV-775: a robot that died mid-walk (e.g. the Water Blaster caught it through the
                // opening) — abandon the sequence outright rather than continuing to animate a corpse;
                // LateUpdate's own pre-Intake creep takes the hatch back to whatever the queue wants.
                _intakeRobot = null;
                _intakeSeq = null;
                return;
            }

            _intakeSeq.Tick(dt);

            // Hatch: fully open by the time step 0 finishes, fully shut by the time step 3 finishes —
            // the two windows never overlap (step 3's own Delay is well past step 0's end), so reading
            // "closing wins once it has started" is unambiguous.
            float closeProgress = _intakeSeq.Progress(3);
            _hatchOpenAmount = closeProgress > 0f ? 1f - closeProgress : _intakeSeq.Progress(0);
            if (_hatch != null)
                _hatch.localRotation = _hatchClosedLocalRotation * Quaternion.AngleAxis(_hatchOpenAmount * HatchOpenAngleDeg, Vector3.right);

            if (r != null)
            {
                Vector3 hatchPos = HatchPosition;
                Vector3 pos = Vector3.Lerp(_intakeRampFoot, hatchPos, _intakeSeq.Progress(1));

                float passProgress = _intakeSeq.Progress(2);
                if (passProgress > 0f)
                {
                    Vector3 dir = hatchPos - _intakeRampFoot; dir.y = 0f;
                    dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.forward;
                    pos = hatchPos + dir * (PassThroughDistance * passProgress);
                    r.transform.localScale = Vector3.one * (1f - passProgress);
                }
                r.transform.position = pos;

                Vector3 face = hatchPos - _intakeRampFoot; face.y = 0f;
                if (face.sqrMagnitude > 0.0001f) r.transform.rotation = Quaternion.LookRotation(face.normalized, Vector3.up);

                if (passProgress >= 1f)
                {
                    // Fully passed through: gone, and the pair it becomes starts its Cycle beat now.
                    EnemyKind kind = r.Kind;
                    bool inputNoDrops = r.NoDrops; // MV-1396: read before Despawn
                    r.Despawn();
                    r.transform.localScale = Vector3.one; // MV-823: reset before the pool hands it back out
                    // MV-809: hold the slot this robot just vacated until the Cycle beat's first
                    // emission spends it — otherwise an ordinary spawn (or another Replicator) could
                    // fill it during the Cycle beat, and this box's own "always return at least what it
                    // consumed" guarantee would have nothing left to spend.
                    EnemySpawner.ReserveReplicatorSlot();
                    _pending.Add(new PendingEmission(kind, 0f, firstEmitted: false, inputNoDrops));
                    _intakeRobot = null; // the hatch-close tail keeps _intakeSeq running without it
                }
            }

            if (_intakeSeq.IsComplete) _intakeSeq = null;
        }

        /// <summary>MV-807: re-stamps every queued robot's steering target onto its CURRENT index —
        /// called whenever the queue's membership changes (a slot vacates, an entry drops out), so a
        /// robot promoted from slot 1 to slot 0 is re-targeted the same tick, never left walking toward
        /// a slot that's no longer its own.</summary>
        private void RetargetQueue()
        {
            for (int i = 0; i < _queue.Count; i++)
                _queue[i].SeekReplicator(QueueSlotPosition(i), i == 0);
        }

        /// <summary>MV-808: distance ignoring Y — see the "atSlot" arrival check's own doc comment for
        /// why a queued robot's arrival must never be gated on the vertical gap to a target elevation.</summary>
        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            Vector3 d = a - b; d.y = 0f;
            return d.magnitude;
        }

        private void Update()
        {
            // MV-978: ticked only while this box's own zone is in the MV-972 gate's active set (or Max
            // is within its 22 m chase range) — the fan spin/consumption tick otherwise ran for every
            // Replicator in the world regardless of area, ~41 of them on World 2.
            if (!_zoneTickEnabled) return;

            UpdateCallCount++;
            FrameCost.Begin(FrameCost.Bucket.Repl);

            if (!IsAlive) { FrameCost.End(FrameCost.Bucket.Repl); return; }

            // MV-775: "the only moving thing in a quiet room" — spins whether or not anything has
            // ever reached this box, so it reads as powered before the player touches it.
            if (_fan != null) _fan.Rotate(Vector3.up, FanIdleSpeedDegPerSec * Time.deltaTime, Space.Self);

            // MV-820: no periodic lure tick any more — R1 (area entry) and R2 (instant refill) are the
            // only two triggers, both already reached from OnAreaEntered/TickConsumption.
            TickConsumption(Time.deltaTime);

            UpdateRelayDome();
            TickDetonation(Time.deltaTime);

            FrameCost.End(FrameCost.Bucket.Repl);
        }

        /// <summary>MV-1304: keeps this box's own <see cref="RelayDome"/> in sync with
        /// <see cref="Pylon.LiveFeedersOf"/> every frame — spawns it the instant a pylon starts
        /// feeding this relay (point 4: never for a relay with none), updates its ring count as
        /// pylons die, and otherwise leaves it to collapse/self-destroy on its own once the last one
        /// falls (see <see cref="RelayDome.SetLiveFeederCount"/>).</summary>
        private void UpdateRelayDome() => RelayDome.Sync(ref _relayDome, transform, Id, Fittings, legacySizing: IsCityRelay);

        private void OnDestroyed()
        {
            ApplyDestructionEffects();

            // Exactly the shed drop (MV-706 change 5): PickupDirector.OnFactoryDestroyed is subscribed
            // to this same signal, and drops one Device if any RIG category is locked, otherwise one
            // Supercell + ShedCellCacheAmount PowerCells — never both, never anything else. This is the
            // one call MowerHutch.OnDestroyed itself makes to get that exact drop.
            HudSignals.EmitFactoryDestroyed(transform.position, transform);
        }

        /// <summary>MV-776: everything a death does to this box EXCEPT the pickup drop/HUD signal
        /// (<see cref="OnDestroyed"/>'s own last line) — pulled out so
        /// <see cref="ApplyCheckpointDestroyed"/> can silently re-apply a checkpoint's already-recorded
        /// destruction (a resume rebuilding the level from scratch) without re-granting loot the player
        /// already banked on the run that actually earned it.</summary>
        private void ApplyDestructionEffects()
        {
            // MV-948: report to the census HERE, synchronously with the kill, instead of waiting for
            // WorldRunner.RefreshConditionGates's next poll — a caller reacting to this same
            // OnDestroyed/ApplyCheckpointDestroyed call (PickupDirector.OnFactoryDestroyed's shed-count
            // parity) needs THIS Replicator already counted, not one poll tick later. Idempotent
            // (FactoryCensus.ReportReplicatorDestroyed no-ops on a second report), so WorldRunner's own
            // later poll-time call stays harmless.
            FactoryCensus.ReportReplicatorDestroyed(this);

            // A robot mid-consume when the box dies is destroyed WITH it — no emission (MV-706 change 5).
            // MV-809: any not-yet-first-emitted entry is still holding its reservation — release it
            // here or that slot leaks out of the global budget forever, since nothing else ever spends
            // a reservation whose owning box no longer exists to reach the Cycle beat's emission.
            for (int i = 0; i < _pending.Count; i++)
                if (!_pending[i].FirstEmitted) EnemySpawner.ReleaseReplicatorReservation();
            _pending.Clear();

            // A robot still walking toward a box that no longer exists resumes chasing Max instead of
            // beelining for a dead wreck's position forever (MV-820 Change 2/3).
            ReleaseAllAssignees();

            // MV-775: a robot mid-Intake (already through the arrive gate, not yet despawned) resumes
            // chasing Max too, same as one still walking in from further out — the box dying mid-draw-in
            // must not leave it permanently handed over to a machine that no longer exists.
            if (_intakeRobot != null)
            {
                if (_intakeRobot.IsAlive) _intakeRobot.CancelReplicatorSeeking();
                _intakeRobot = null;
            }
            _intakeSeq = null;

            var col = GetComponent<Collider>();
            if (col != null) col.enabled = false;

            // MV-1304: the box itself is gone — its dome (if any was ever up, i.e. this relay still
            // had a live feeder right up until the lethal hit that reached it after its last one
            // died) has nothing left to protect, regardless of whatever fade it was mid-way through.
            if (_relayDome != null)
            {
                _relayDome.Discard();
                _relayDome = null;
            }

            // MV-756 change 4: hide the GENERATED Body child (hull/band/hatch/LED/valve wheel), not
            // the root's own renderer — that one was already switched off in BuildBody, the instant
            // FactoryBodies replaced it, so re-hiding it here was a no-op and the real geometry stayed
            // standing forever. FactoryHusk (generalised off MowerHutch's own, MV-756) now stands a
            // proper shudder/collapse/sink wreck in this exact spot, so the live body has to disappear
            // completely for that to read — the same "hide it, let the husk take over" contract
            // MowerHutch already gives FactoryHusk.
            if (_bodyRoot != null) _bodyRoot.gameObject.SetActive(false);
        }

        /// <summary>MV-776: silently applies a checkpoint's already-recorded destruction — called once,
        /// on RESUME, by <see cref="FactoryCensus.ApplyCheckpointDestroyedIds"/> against whichever of the
        /// freshly-rebuilt level's Replicators carry an id the checkpoint already marked destroyed. Skips
        /// the live-combat <see cref="OnDestroyed"/> path's pickup drop/HUD signal entirely (via
        /// <see cref="DestructibleHealth.SilentlyDestroy"/> instead of <see cref="TakeDamage"/>) — a
        /// resume is restoring history, not scoring a new kill, and the player already banked whatever
        /// this box dropped on the run that actually destroyed it. <see cref="ApplyDestructionEffects"/>
        /// itself reports to <see cref="FactoryCensus"/> (MV-948) since nothing else will now that no
        /// event fired.</summary>
        public void ApplyCheckpointDestroyed()
        {
            if (_health == null || !_health.IsAlive) return;
            _health.SilentlyDestroy();
            ApplyDestructionEffects();
        }

        private void LateUpdate()
        {
            // MV-978: same zone-tick gate as Update — the LED/status-ring property-block repaint costs
            // the same whether or not anything is close enough to see it.
            if (!_zoneTickEnabled) return;

            FrameCost.Begin(FrameCost.Bucket.Repl);

            if (!IsAlive) { FrameCost.End(FrameCost.Bucket.Repl); return; }

            // MV-808: busy — a robot is mid-Intake or a doubled pair is mid-Cycle/Output — from the
            // instant Intake begins until the second twin emits (removing the pending entry below).
            // A merely-queued robot (still walking to slot 0) does NOT count; only Intake onward.
            bool busy = _intakeRobot != null || _pending.Count > 0;
            // MV-1683: spent again once every allowed doubling has been emitted (reverses MV-1394).
            Color c = IsSpent ? ledSpentColor : busy ? ledBusyColor : ledIdleColor;

            if (_led != null)
            {
                _led.GetPropertyBlock(_ledMpb);
                _ledMpb.SetColor("_BaseColor", c);
                _ledMpb.SetColor("_EmissionColor", c * 2f);
                _led.SetPropertyBlock(_ledMpb);
            }

            // MV-813: the top-face beacon takes the exact same resolved colour as _led — Change 3's
            // own "never disagree" rule — and additionally pulses its emissive strength 1.0x-2.2x at
            // StatusRingPulseHz while busy; steady (1x) idle or spent, per the ticket's own Change 4.
            // MV-834 change 3: overridden to steady green at full strength while a replication is
            // actually running (_replicationLightOn, set by TickConsumption) — Lee's own "the roof
            // status ring is the same green" bullet (was warm white under MV-823).
            if (_statusRing != null)
            {
                Color ringColor;
                if (_replicationLightOn)
                {
                    ringColor = ReplicationLightColor;
                }
                else
                {
                    float multiplier = 1f;
                    if (busy)
                    {
                        float phase = Mathf.Sin(_statusRingPulseTime * StatusRingPulseHz * Mathf.PI * 2f) * 0.5f + 0.5f;
                        multiplier = Mathf.Lerp(StatusRingPulseMin, StatusRingPulseMax, phase);
                    }
                    ringColor = c * multiplier;
                }
                _statusRing.GetPropertyBlock(_statusRingMpb);
                _statusRingMpb.SetColor("_BaseColor", ringColor);
                _statusRing.SetPropertyBlock(_statusRingMpb);
            }

            // Hatch-open glow (MV-693 Reads, MV-756 change 2): lit for as long as something is
            // mid-consume, AND pulsed the instant a robot is still walking toward the hatch — a robot
            // seeking the box must read as a thing about to happen, from the box itself, before
            // anything is actually consumed. Every other tell here was downstream of a consume that
            // could never happen (MV-756 Cause 2); this is the one that isn't. MV-775 adds
            // _intakeRobot: a robot mid-Intake has already left _queue but the hatch is still open
            // on it. MV-813 change 3: tinted from the same resolved colour the ring/LED take, rather
            // than a fixed amber, so the box can never show a green ring over a differently-lit hatch.
            // MV-834 change 3: overridden to the same green as the status ring while a replication is
            // actually running — Lee's own "the whole box reads as lit green".
            bool hatchWanted = _pending.Count > 0 || _queue.Count > 0 || _intakeRobot != null;
            if (_hatchGlow != null)
            {
                Color glow = _replicationLightOn ? ReplicationLightColor : (hatchWanted ? c : Color.clear);
                _hatchGlow.GetPropertyBlock(_hatchGlowMpb);
                _hatchGlowMpb.SetColor("_BaseColor", glow);
                _hatchGlow.SetPropertyBlock(_hatchGlowMpb);
            }

            // MV-775: the hatch cracks open while a robot is merely queued, as a "something's coming"
            // tell — but only when MV-823's own Intake-beat AnimSequence isn't already driving the swing
            // (TickIntake fully owns _hatchOpenAmount from the instant a robot leaves the queue until the
            // hatch has finished swinging shut again). MV-823: axis fixed from Vector3.up (which, after
            // the panel's own Euler(90,0,0) build rotation, resolved to the face NORMAL — the door spun
            // in its own plane instead of opening, MV-706's original bug) to Vector3.right — an axis
            // parallel to the hull face, the same hinge-edge swing the Intake beat now uses.
            if (_hatch != null && _intakeSeq == null)
            {
                bool hatchSwingWanted = _queue.Count > 0;
                float target = hatchSwingWanted ? 1f : 0f;
                _hatchOpenAmount = Mathf.MoveTowards(_hatchOpenAmount, target, Time.deltaTime / HatchSwingSeconds);
                _hatch.localRotation = _hatchClosedLocalRotation * Quaternion.AngleAxis(_hatchOpenAmount * HatchOpenAngleDeg, Vector3.right);
            }

            // The 0.6 s white "twin" flash (MV-693 Reads), decaying from the timer TickConsumption
            // seeds the instant a doubled pair emerges.
            if (_emitFlash != null)
            {
                _emitFlashTimer = Mathf.Max(0f, _emitFlashTimer - Time.deltaTime);
                Color flash = _emitFlashTimer > 0f
                    ? Color.white * (_emitFlashTimer / TwinFlashSeconds) * 2.5f
                    : Color.clear;
                _emitFlash.GetPropertyBlock(_emitFlashMpb);
                _emitFlashMpb.SetColor("_BaseColor", flash);
                _emitFlash.SetPropertyBlock(_emitFlashMpb);
            }

            FrameCost.End(FrameCost.Bucket.Repl);
        }
    }
}
