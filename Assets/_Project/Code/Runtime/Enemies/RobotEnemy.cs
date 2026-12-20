using System;
using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.CameraRig;
using MaxWorlds.Core;
using MaxWorlds.Factories;
using MaxWorlds.Player;
using MaxWorlds.Rendering;
using MaxWorlds.UI;
using MaxWorlds.VFX;
using MaxWorlds.Weapons;

namespace MaxWorlds.Enemies
{
    /// <summary>
    /// Domestic-robot enemy v0 (YT-36), "pure machine" tier. State machine:
    /// Chase (steering toward where it last SAW Max — YT-83) → Search (it has lost him and casts
    /// about; regains Chase the moment the sight-line comes back) → Telegraph (wind-up tell) → Lunge
    /// (committed burst that deals contact damage) → Recover → back to Chase.
    /// Implements <see cref="IDamageable"/> (dies to the Water Blaster). Death pop +
    /// hit reaction are code-driven.
    ///
    /// It steers on two scales, and the split is the point (YT-93). WALLS are routed around: the level
    /// is a graph of rooms and doorways and <see cref="EnemyNavigation"/> reads the way through it, so
    /// a robot leaving the shed walks out of the shed door rather than into the side of the shed —
    /// which is what a beeline did, and which had them piling up against fences while the player walked
    /// away. COVER is not routed around: it is sparse, it sits inside a room, and
    /// <see cref="ObstacleSteering"/> already rounds it by walking along whatever it bumps into. Still
    /// no NavMesh, and now for a better reason than cost: the map already knows the way, and a baked
    /// mesh would be a second, drifting copy of an answer we author.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    [MaxWorlds.Core.PerfSection("robot")]
    public sealed class RobotEnemy : MonoBehaviour, IDamageable, IKnockbackable, IHaltable, IDormant, IHealthReadout, IZoneGatedActor
    {
        // Emerging is appended, not inserted: these are serialized as ints, and renumbering the
        // existing members would silently re-label every one of them.
        // Teleport (MV-293) follows the same rule — it's the Blinker's flank-blink, appended after
        // Emerging rather than inserted anywhere earlier.
        // Dormant/Alert (MV-363) follow it too — a concealed robot that hasn't yet seen Max, and
        // the short "waking up" beat between spotting him and actually joining the chase.
        // ReplicatorSeeking (MV-706) follows the same rule — lured off Max toward a World 2 Replicator's
        // hatch instead of walking the ordinary Chase route.
        // Submerged (MV-688) follows it too — a Grate Lurker's whole RATTLE/EMERGED/SUBMERGING cycle
        // shares this one value; TickLurkerSubmerged/_lurkerPhase (LurkerCycle.Phase) track which beat.
        // Mustering (MV-998) follows it too — the walk-out beat between clearing a factory's exit zone
        // (a hutch mouth, a Replicator ramp) and actually resting; see BeginDormant/TryMusterAwayFromExitZone.
        public enum State { Chase, Telegraph, Lunge, Recover, Dead, Search, Emerging, Teleport, Dormant, Alert, ReplicatorSeeking, Submerged, Mustering }

        [Header("Target")]
        [Tooltip("Max. If null, located by tag 'Player' on enable.")]
        [SerializeField] private Transform target;

        /// <summary>MV-1015: read-only window onto <see cref="target"/> — what the MV-362 retargeting
        /// rule (and, since this ticket, a converted robot's own <see cref="RetargetToNearestEnemyRobot"/>
        /// pass) currently believes this robot should be fighting, for a test to assert against without
        /// reflection.</summary>
        public Transform CurrentTarget => target;

        /// <summary>MV-1283: how many live <see cref="MoltenPatch"/>es this robot's own trail currently
        /// owns — a test seam, same "public read-only window" idiom as <see cref="CurrentTarget"/>.</summary>
        public int MoltenPatchCount => _moltenPatches.Count;

        [Header("Movement")]
        // Fallback only — Apply() stamps the real number from EnemyArchetype, which is where you
        // tune it. Kept in step with Rusher (60% of Max's 6 m/s) so a robot built without an
        // archetype isn't a different animal (YT-80).
        [SerializeField] private float moveSpeed = 3.6f;

        /// <summary>MV-1653: robot origins are their capsule centre (<see cref="EnemyArchetype.SpawnHeight"/>), so
        /// the sludge feet-height gates need this offset. Set by <see cref="Apply"/>.</summary>
        private float _pivotAboveFeet;

        /// <summary>
        /// Chase speed after any dev override (YT-105). Read at the point of movement rather than
        /// stamped in <see cref="Apply"/>, so dragging the slider retimes the robots already on the
        /// field — the ones you're watching — instead of only the next wave. Public so
        /// <see cref="MaxWorlds.Factories.Replicator"/>'s Intake walk (MV-828) can read this robot's own
        /// live speed (world overrides included) instead of the base archetype table.
        /// </summary>
        public float EffectiveMoveSpeed =>
            moveSpeed * DevTuning.Or(DevTuning.RobotMoveSpeedMultiplier, 1f) *
            (IsHitHeld ? 0f : 1f) *   // MV-1480: a weapon hit stops walking/chasing dead
            // MV-705: a Sludge Drone is immune to sludge slow — its own map-authored puddles AND its
            // own death puddle (SludgePuddle) both flow through MapSlowZones, so exempting it here
            // covers both at once rather than needing a separate check per source.
            (Kind == EnemyKind.Sludger ? 1f : MapSlowZones.Instance.SpeedMultiplierAtMover(transform.position, _pivotAboveFeet)) *
            HastedMoveSpeedMultiplier;

        /// <summary>MV-1282 point 2: a Hasted elite's walking/chase speed is x1.4 — folded into
        /// <see cref="EffectiveMoveSpeed"/>, the one read point every walk/chase site already uses
        /// (<see cref="TickChase"/>'s own Charger exception reads <see cref="lungeSpeed"/> directly
        /// instead, so a lunge/charge is never touched by this, per the ticket's own "NOT to
        /// lunge/charge speed"). Same Team.Enemy suppression footing as
        /// <see cref="ShieldedFrontArcMultiplier"/> — a captured Hasted elite loses the speed bonus
        /// along with every other affix behaviour.</summary>
        private const float HastedSpeedMultiplier = 1.4f;
        private float HastedMoveSpeedMultiplier =>
            (IsElite && Affix == EliteAffix.Hasted && Team == Team.Enemy) ? HastedSpeedMultiplier : 1f;
        [SerializeField] private float gravity = 20f;

        /// <summary>MV-1283 point 2: a Molten elite drops a trailing patch every this many seconds, but
        /// only while it has actually moved <see cref="MoltenMinMoveDistance"/> since the last one — a
        /// robot stalled on an obstacle or mid-Telegraph/Lunge leaves no trail.</summary>
        private const float MoltenPatchInterval = 0.6f;
        private const float MoltenMinMoveDistance = 0.3f;

        /// <summary>MV-1283 point 2: "cap 6 live patches per robot (oldest recycled first)" — in
        /// practice a defensive upper bound rather than a routine one, since a patch's own 3 s
        /// <see cref="MoltenPatch.Lifetime"/> self-expires the oldest just before a steady 0.6 s drip
        /// would ever drop a 7th.</summary>
        private const int MoltenPatchCap = 6;

        private readonly List<MoltenPatch> _moltenPatches = new List<MoltenPatch>(MoltenPatchCap);
        private float _moltenPatchTimer;
        private Vector3 _moltenLastPatchPos;

        /// <summary>Minimum spacing this robot keeps from other active robots while chasing (MV-321),
        /// after any dev override — same live-read idiom as <see cref="EffectiveMoveSpeed"/>.</summary>
        private float EffectiveMinSeparation =>
            DevTuning.Or(DevTuning.RobotMinSeparation, EnemySeparation.DefaultMinDistance);

        /// <summary>Contact-damage cooldown for a non-lunging kind (MV-428), after any dev override —
        /// same live-read idiom as <see cref="EffectiveMoveSpeed"/>.</summary>
        private float EffectiveContactCooldown =>
            DevTuning.Or(DevTuning.ContactDamageCooldown, RobotCompositionTuning.DefaultContactCooldown);

        /// <summary>How many Rusher/Blinker-kind robots may hold an attack token at once (MV-428),
        /// after any dev override. Rounded — the panel's slider is continuous but a token count is
        /// not.</summary>
        private static int EffectiveLungeTokenCap => Mathf.Max(0, Mathf.RoundToInt(
            DevTuning.Or(DevTuning.LungeTokenCap, RobotCompositionTuning.DefaultLungeTokenCap)));

        /// <summary>How close this robot's centre may sit to Max's, XZ-plane only (MV-434) — the
        /// body-separation floor <see cref="EnemyBodySeparation"/> enforces every Chase/Lunge tick.
        /// Archetype-specific: a Heavy needs more clearance than a Rusher.</summary>
        private float MinBodyDistance => EnemyBodySeparation.MinDistance(
            EnemyArchetype.Of(Kind).ColliderRadius, EnemyArchetype.PlayerRadius);

        [Header("Lunge")]
        [SerializeField] private float lungeRange = 2.2f;     // start telegraph within this
        [SerializeField] private float telegraphTime = 0.55f; // wind-up (dodge window)
        [SerializeField] private float lungeSpeed = 11f;
        [SerializeField] private float lungeTime = 0.22f;
        [SerializeField] private float recoverTime = 0.7f;
        [SerializeField] private float contactDamage = 12f;
        [SerializeField] private float contactRadius = 1.0f;

        /// <summary>MV-428: Bruiser/Heavy/Brute's replacement for the lunge — damage per
        /// contact-cooldown tick while standing in <see cref="contactRadius"/> of Max. 0 for every
        /// kind that still lunges, which never reads it (see <see cref="TickContactTouch"/>).</summary>
        [SerializeField] private float touchDamage = 0f;

        [Header("Ranged / teleport (MV-293) — Gunner/Launcher/Blinker only, 0 for every melee kind")]
        [Tooltip("A ranged kind backs off inside this instead of closing — see EnemyArchetype.StandoffRange.")]
        [SerializeField] private float standoffRange = 0f;
        [Tooltip("How often a Blinker may flank-teleport while still out of melee range.")]
        [SerializeField] private float teleportCooldown = 0f;

        [Header("Health")]
        [SerializeField] private float maxHealth = 24f;

        [Header("Sight (YT-83)")]
        [Tooltip("Seconds of GETTING NOWHERE before it accepts it has lost Max. This is the price of " +
                 "hiding: too short and stepping behind cover and straight back out is a free reset, " +
                 "too long and cover isn't an escape at all. Measured from the last time it got closer " +
                 "to the spot it is hunting — not from the last time it saw him (YT-93).")]
        [SerializeField] private float searchTime = 2.5f;

        [Tooltip("How close it has to get to the last place it saw Max before it starts casting about.")]
        [SerializeField] private float arriveRadius = 1.2f;
        [Tooltip("Speed while hunting a spot it can't see Max at. Slower than a chase — it has lost " +
                 "him, and a robot that searches at full sprint reads as one that hasn't.")]
        [SerializeField] private float searchSpeedScale = 0.55f;

        /// <summary>Floor on how long a lost-sight hunt must run before it is allowed to end (MV-387).
        /// Without this, a robot that is already within <see cref="arriveRadius"/> of Max's last-seen
        /// spot the instant sight breaks — the common case, since that spot is exactly where the
        /// chase was standing a frame ago — reads "arrived" immediately and spins into Search with no
        /// visible pursuit at all. See <see cref="PursuitStall"/>.</summary>
        [Tooltip("Minimum time a lost-sight hunt must run before it's allowed to end, even if it's " +
                 "already within arriveRadius of the last-seen spot. Keeps close-range cover breaks " +
                 "(MV-387) from reading as an instant give-up.")]
        [SerializeField] private float minHuntTime = 0.6f;

        [Header("Tells (gold-ring / lens)")]
        [SerializeField] private Renderer tellRenderer; // optional; the gold-ring/eye
        [SerializeField] private Color idleTell = new Color(0.85f, 0.7f, 0.2f);
        [SerializeField] private Color windupTell = new Color(1f, 0.2f, 0.1f);

        /// <summary>The Grate Lurker's own single cyan orb eye (MV-688) — stamped over the shared
        /// idle/windup tell pair in <see cref="Apply"/>, since <see cref="MaxWorlds.VFX.RobotRig"/>'s
        /// eye-lens tell otherwise reads the same amber/red pair for every kind.</summary>
        private static readonly Color LurkerEyeColor = new Color(0.15f, 0.85f, 0.9f);

        /// <summary>The Pipe Turret's own cyan status light (MV-691, the ticket's own colour call) —
        /// same "stamped over the shared idle/windup tell pair" idiom as <see cref="LurkerEyeColor"/>.</summary>
        private static readonly Color TurretEyeColor = new Color(0.2f, 0.85f, 0.95f);

        /// <summary>The Skitter's own bright gold eye (MV-1224, the ticket's own "a bright gold eye") —
        /// same "stamped over the shared idle/windup tell pair" idiom as <see cref="LurkerEyeColor"/>,
        /// more saturated than the shared default amber tell so it still reads at ~19px.</summary>
        private static readonly Color SkitterEyeColor = new Color(1f, 0.85f, 0.25f);

        /// <summary>The Tractor's own dish glow (MV-1238, the ticket's own "the dish glows ... green") —
        /// same "stamped over the shared idle/windup tell pair" idiom as <see cref="LurkerEyeColor"/>.</summary>
        private static readonly Color TractorDishColor = new Color(0.2f, 0.9f, 0.35f);

        // --- Field-wide registry (YT-186) ---------------------------------------------------------
        // Tracked directly off OnEnable/OnDisable rather than tallied by hand, so it can never drift
        // from what is actually switched on: a normal death, being pooled back out, and a test's
        // blunt Object.Destroy all fire OnDisable the same way. This is what EnemySpawner's global
        // spawn budget and TelegraphVfx's windup scan both read instead of a FindObjectsByType<>()
        // sweep — a full-scene scan+allocation that used to run every single frame regardless of
        // enemy count, and got more expensive exactly as YT-185 grew the population it was scanning.
        private static readonly List<RobotEnemy> _active = new List<RobotEnemy>(32);

        // MV-1493: every robot that EXISTS (pooled/parked/dead included), so a per-area census reads a registry
        // instead of a scene-wide FindObjectsByType(Include). Registered from Awake, OnEnable and SetAreaIndex
        // (EditMode never runs Awake/OnEnable, SetAreaIndex is how a test robot is placed); removed in OnDestroy.
        private static readonly HashSet<RobotEnemy> _all = new HashSet<RobotEnemy>();

        /// <summary>MV-1493: every robot that exists, active or not (pooled, parked, dead).</summary>
        public static IReadOnlyCollection<RobotEnemy> All => _all;

        /// <summary>Every robot switched on right now, across every factory.</summary>
        public static IReadOnlyList<RobotEnemy> Active => _active;

        /// <summary>How many robots are switched on right now, field-wide (not per-factory).</summary>
        public static int ActiveCount => _active.Count;

        /// <summary>How many robots are a real, present threat right now, field-wide (MV-1093) — every
        /// <see cref="_active"/> entry whose <see cref="IsAwake"/> is true. Unlike <see cref="ActiveCount"/>,
        /// this excludes a sleeping pre-placed garrison sitting Dormant-but-enabled within Max's reach
        /// (<see cref="AreaAccumulationDirector.ParkByReach"/> only parks/disables what's OUTSIDE reach;
        /// within it, a large authored garrison stayed enabled and counted against the field-wide budget
        /// before this ticket) — what <see cref="EnemySpawner.GlobalHasRoom"/> now reads instead.</summary>
        public static int AwakeCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _active.Count; i++)
                    if (_active[i] != null && _active[i].IsAwake) n++;
                return n;
            }
        }

        /// <summary>Empties the registry. Called when a level starts building, alongside
        /// <see cref="MaxWorlds.Factories.FactoryCensus.Reset"/> — belt-and-braces against a robot
        /// whose OnDisable hasn't run yet when the next level (or test) starts counting.</summary>
        public static void ResetRegistry()
        {
            _active.Clear();
            _all.Clear();
            _nextDeterministicId = 0;   // MV-1466
            _separationGrid.Clear();   // MV-611: test/level-reset hygiene — see SeparationGrid's own doc comment
            _converted.Clear();        // MV-716: same test/level-reset hygiene for the conversion cap
        }

        /// <summary>Scratch buffer for <see cref="EnemySeparation"/>'s neighbour lookup (MV-321) — one
        /// shared list, cleared and refilled per robot per tick, instead of a fresh allocation every
        /// frame for every chaser in a ~20-30 robot swarm. MV-611: now filled by
        /// <see cref="_separationGrid"/>'s <see cref="SeparationGrid.CollectNearby"/>, so it only ever
        /// holds this robot's own local neighbours, not the whole field-wide roster.</summary>
        private static readonly List<Vector3> _separationScratch = new List<Vector3>(32);

        /// <summary>Buckets the field-wide roster by position so a chasing robot's own neighbour lookup
        /// costs only as much as its own neighbourhood, not the whole accumulated population (MV-611) —
        /// see <see cref="SeparationGrid"/>'s own doc comment for why this is maintained incrementally
        /// (every active robot's own <see cref="Update"/> keeps its entry current) rather than rebuilt
        /// from scratch once a frame. Cell size is <see cref="EnemySeparation.DefaultMinDistance"/>, not
        /// the live dev-tuned <see cref="EffectiveMinSeparation"/>: a debug slider pushed well past the
        /// default could in principle widen a robot's search past one cell, but that's a dev-only
        /// steering nicety, not a shipped-gameplay correctness concern.</summary>
        private static readonly SeparationGrid _separationGrid = new SeparationGrid(EnemySeparation.DefaultMinDistance);

        public State Current { get; private set; } = State.Chase;
        public bool IsAlive => Current != State.Dead && _health > 0f;

        /// <summary>Concealed and unaware (MV-363) — placed behind cover, world-present from area
        /// load, but not yet chasing, firing or telegraphing. Ends the moment IT sees Max (MV-603:
        /// individually, never off another robot waking).</summary>
        public bool IsDormant => Current == State.Dormant;

        /// <summary>MV-966: true for either of this robot's two long-lived "not chasing anyone" states
        /// — <see cref="State.Dormant"/> (every kind but a Grate Lurker) or <see cref="State.Submerged"/>
        /// (a Grate Lurker's own resting phase, MV-688). The set <see cref="AreaAccumulationDirector"/>
        /// is allowed to park/unpark by area reach (Change 1) — every other state means this robot has
        /// already noticed something and is mid-engagement, and Change 1's own "awake robots chasing
        /// Max are never parked" leaves those alone regardless of area.</summary>
        public bool IsResting => Current == State.Dormant || Current == State.Submerged;

        /// <summary>MV-1093: true for a robot that counts as a real, present threat for the field-wide
        /// "room for one more" budget (<see cref="EnemySpawner.GlobalHasRoom"/>) — alive, not
        /// <see cref="State.Dormant"/>, and not a Grate Lurker sitting in its asleep-underground beat
        /// (<see cref="State.Submerged"/> with <see cref="_lurkerPhase"/> still
        /// <see cref="LurkerCycle.Phase.Submerged"/>). A Lurker's Rattle/Emerged/Submerging beats share
        /// the same <see cref="Current"/> value but are visible, active danger, not sleep, so they count.
        /// Parked robots (<see cref="SetParked"/>) are already excluded — <see cref="OnDisable"/> drops
        /// them out of <see cref="_active"/> entirely, the same registry this reads.</summary>
        public bool IsAwake => IsAlive && Current != State.Dormant &&
            !(Current == State.Submerged && _lurkerPhase == LurkerCycle.Phase.Submerged);

        /// <summary>True only when this robot is alive, awake, AND physically present to be hit
        /// (MV-733) — every future "can I engage this robot" caller belongs on this one property
        /// rather than re-testing <see cref="Current"/> itself, which is what let
        /// <c>WaterBalloonJoystickControl</c>'s auto-fire throw at a <see cref="State.Dormant"/> or
        /// <see cref="State.Submerged"/> robot it could never actually hit.</summary>
        public bool IsEngageable => IsAlive &&
            Current != State.Dormant && Current != State.Submerged &&
            Current != State.Emerging && Current != State.Teleport &&
            Current != State.Mustering && !_trapHeld;

        /// <summary>Whether this robot can currently take damage (MV-688) — true for every kind in
        /// every state except a Grate Lurker outside its <see cref="LurkerCycle.Phase.Emerged"/> beat:
        /// SUBMERGED/RATTLE/SUBMERGING are all invulnerable, matching the ticket's "killing it while
        /// emerged is the only way to kill it". Every other kind never sets <see cref="_lurkerPhase"/>
        /// away from its default, so this is always true for them.</summary>
        public bool IsDamageable => (Kind != EnemyKind.Lurker || LurkerCycle.IsDamageable(_lurkerPhase)) && !_trapHeld;

        /// <summary>Which robot this is (YT-66). Set by <see cref="Apply"/>; the spawner pools by it,
        /// so a dead bruiser is never recycled as a rusher wearing the wrong body.</summary>
        public EnemyKind Kind { get; private set; } = EnemyKind.Rusher;

        /// <summary>This robot's nameplate (MV-701) — the archetype's own <see cref="EnemyArchetype.DisplayName"/>,
        /// stamped by <see cref="Apply"/>. A world's <see cref="MaxWorlds.Arena.WorldEnemyOverride.displayName"/>
        /// (Scrap Rat) reads here exactly like the base "RUSHER"/"BRUISER"/... names always have.</summary>
        public string DisplayName { get; private set; } = "RUSHER";

        /// <summary>The look a world's override painted this robot with (MV-701), e.g. <c>"stormdrain"</c>
        /// — empty for the base table. <see cref="MaxWorlds.VFX.CharacterSkin"/> resolves this (and
        /// <see cref="ColourRole"/>) into an actual body colour; colour roles live there, not here.</summary>
        public string Skin { get; private set; } = string.Empty;

        /// <summary>An override's optional direct <see cref="MaxWorlds.VFX.CharacterRole"/> name
        /// (MV-701) — empty for the base table. See <see cref="Skin"/>.</summary>
        public string ColourRole { get; private set; } = string.Empty;

        /// <summary>Stamp this robot with an archetype's stats and reset it to fresh. Must be called
        /// after the component exists (Awake has already run and seeded the old defaults), so it
        /// re-runs <see cref="ResetState"/> to pick the new health up.</summary>
        public void Apply(in EnemyArchetype a)
        {
            _pivotAboveFeet = a.ColliderHeight * 0.5f; // MV-1653
            Kind = a.Kind;
            DisplayName = a.DisplayName;
            Skin = a.Skin;
            ColourRole = a.ColourRole;
            // MV-473: Awake() attached the bar against the Rusher default (Apply hasn't run yet — see
            // that method's own doc comment), so a Heavy/Brute spawned with a Rusher-height anchor
            // would clip its own head for one frame and then jump. Re-anchor now that the real
            // archetype (and its real ColliderHeight) is known.
            _bar?.SetHeightAboveCentre(BarHeightFor(a));
            moveSpeed = a.MoveSpeed;
            maxHealth = a.MaxHealth;
            contactDamage = a.ContactDamage;
            contactRadius = a.ContactRadius;
            touchDamage = a.TouchDamage;
            lungeRange = a.LungeRange;
            telegraphTime = a.TelegraphTime;
            lungeSpeed = a.LungeSpeed;
            lungeTime = a.LungeTime;
            recoverTime = a.RecoverTime;
            knockbackDecay = a.KnockbackDecay;
            standoffRange = a.StandoffRange;
            teleportCooldown = a.TeleportCooldown;
            // MV-688: the Lurker's own single cyan orb eye — idleTell/windupTell are otherwise the
            // same shared amber/red pair every kind's eye lens renders (RobotRig reads them straight,
            // with no per-kind hue of its own), so this is the one place a kind can own its eye colour
            // without reworking that shared tell system for every archetype.
            if (Kind == EnemyKind.Lurker)
            {
                idleTell = LurkerEyeColor;
                windupTell = LurkerEyeColor;
            }
            else if (Kind == EnemyKind.Turret)
            {
                idleTell = TurretEyeColor;
                windupTell = TurretEyeColor;
            }
            else if (Kind == EnemyKind.Skitter)
            {
                idleTell = SkitterEyeColor;
                windupTell = SkitterEyeColor;
            }
            else if (Kind == EnemyKind.Tractor)
            {
                idleTell = TractorDishColor;
                windupTell = TractorDishColor;
            }
            // MV-697: a pooled instance must never carry a previous spawn's deck leash into its next
            // life — the common case (Level 0, no footprint) is the correct default until whoever
            // places this robot next calls SetLevel/SetDeckFootprint again.
            Level = 0;
            SetSquad(null, false, false);   // MV-1427: nor a previous life's squad/post
            _deckRects = null;
            AreaIndex = 0; // MV-820: a pooled robot must not carry the last life's area forward either
            WelderRepairTarget = null; // MV-1244: nor a previous Welder life's cradle reference
            WelderCutTarget = null; // MV-1312: nor a previous Welder life's airlock-cut target
            _welderCutElapsed = 0f;
            WelderRebuildTarget = null; // MV-1311: nor a previous Welder life's pylon-rebuild target
            _welderPylonRebuildElapsed = 0f;
            _projectorRetargetTimer = 0f; // MV-1279: nor a previous Projector life's stale retarget countdown
            DropDomeVisualImmediate(); // MV-1284: nor a previous Projector life's stale dome state/visual
            _jammerRetargetTimer = 0f; // MV-1280: nor a previous Jammer life's stale retarget countdown
            // MV-1217: a pooled instance must not carry a previous Dreadnought life's turret cycle
            // phase/aim into this one — re-seeded by TickDreadnoughtTurrets on its first tick either way.
            _dreadnoughtTurretA = default;
            _dreadnoughtTurretB = default;
            _dreadnoughtTurretsInitialised = false;
            // MV-1344: nor a previous ORBITAL life's missiles/cycle — and its HP slider scaling restarts.
            _orbital?.Reset();
            _orbitalHpApplied = OrbitalTuning.DefaultRobotHp;
            BrightShots = false;   // MV-1428: the spawner re-stamps the world's dial after this
            RangedDamageMultiplier = 1f;   // MV-1430: ... and this one
            _salvoSecondFired = false;
            // MV-1426: nor a previous ARC STRIKER life's mark, hold anchor or retreat.
            _arcStriker?.Cancel();
            _rifle?.Cancel();   // MV-1429
            _arcHomeSet = false;
            // MV-1228: a pooled instance must not carry a previous Breaker life's attack choice or
            // ram hit-list into this one either.
            _breakerIsRam = false;
            _breakerRamSentinelsHit.Clear();
            // MV-1278: stamped unconditionally (not just when true) so a pooled robot's last life's
            // elite status never leaks into a roll that said "not elite" this time — same reasoning as
            // AreaIndex = 0 above. Doubling maxHealth HERE, before ResetState() below sets
            // _health = maxHealth, is what makes an elite spawn full health rather than needing a
            // separate heal-up call.
            IsElite = a.Elite;
            Affix = a.Affix;
            // MV-1321: same "stamped unconditionally" reasoning as IsElite above — a pooled robot's last
            // life's KEY status must never leak into a spawn that isn't one this time.
            CarriesKey = a.CarriesKey;
            // MV-1282 point 3: a Hasted elite does NOT get the x2.0 health bonus — its max health
            // stays its kind's normal resolved value, the speed is the whole trade-off.
            if (IsElite && Affix != EliteAffix.Hasted) maxHealth *= EliteRoll.MaxHealthMultiplier;
            // MV-1457: a Shielded elite's front plate has its own HP, 50% of the resolved max.
            PlateHealthCurrent = (IsElite && Affix == EliteAffix.Shielded) ? maxHealth * 0.5f : 0f;
            // MV-1283: a pooled instance must not carry a previous life's molten patches/trail timer
            // into this one — same "pooled robot, last life leaks forward" footing as AreaIndex/the
            // Breaker ram hit-list above.
            ClearMoltenPatches();
            _moltenPatchTimer = 0f;
            _moltenLastPatchPos = transform.position;
            // MV-1285: a pooled instance must not carry a previous life's Linked pairing/revenge
            // countdown forward either — same "pooled robot, last life leaks forward" footing as the
            // Molten trail immediately above.
            BreakLink();
            _linkPairingAttempted = false;
            _linkReviveTimer = -1f;
            ResetState();   // clears IsSplicer (a pooled robot's last life) before the stamp below
            // MV-1016: the shared spawn path's own Splicer stamp — a.Splicer comes from World 3's
            // gunner override (see EnemyArchetype.WithOverride), never a hardcoded world check.
            if (a.Splicer) MarkAsSplicer();
            IsMarksman = a.Marksman && a.Kind == EnemyKind.Bolter;   // MV-1429: City bolter role flag
        }

        /// <summary>Elevation tier (MV-697), set at spawn from the authored garrison entry's
        /// <see cref="WorldGarrisonEntry.level"/> (0 for every ambient/queue-released robot, which never
        /// calls this). A level-1 robot's steering is leashed to <see cref="SetDeckFootprint"/>'s union
        /// of deck rects; a level-0 robot ignores ramps and decks entirely — it is not clamped to
        /// anything and walks straight under them.</summary>
        public int Level { get; private set; }

        public void SetLevel(int level) => Level = level;

        // --- MV-1427: squads and posts (only live when the world's squadTactics dial is on) ---------

        /// <summary>This robot's authored squad id (null/empty = a squad of one).</summary>
        public string SquadId { get; private set; }

        /// <summary>True when the world's squadTactics dial is on for this robot.</summary>
        public bool SquadOn { get; private set; }

        /// <summary>True once any ranged squad-mate has fired at Max since the squad woke (or 6 s passed).</summary>
        public bool SquadVolleyFired { get; set; }

        private bool _hasPost, _postSet;
        /// <summary>MV-1658: true for an authored squad post robot (stays put on gate-side placement).</summary>
        public bool HasPost => _hasPost;
        private Vector3 _postPos;
        private float _squadHoldTimer;
        private RobotEnemy _bodyguardOf;

        /// <summary>Where this post robot holds (its spawn point), valid once awake.</summary>
        public Vector3 PostPosition => _postPos;

        /// <summary>MV-1428: the world's brightHostileProjectiles dial — this robot's shots (missile,
        /// glob, beam, orbital missile) use the bright hostile look, and a Launcher in area 10+ salvos.</summary>
        public bool BrightShots { get; private set; }

        private bool _salvoSecondFired;

        public void SetBrightShots(bool on) => BrightShots = on;

        /// <summary>MV-1430: the world's rangedDamageMultiplier - scales this robot's Gunner beam, Launcher
        /// missile, Turret glob and Orbital missile damage. 1 for every world that does not author it.</summary>
        public float RangedDamageMultiplier { get; private set; } = 1f;

        public void SetRangedDamageMultiplier(float m) => RangedDamageMultiplier = m > 0f ? m : 1f;

        public void SetSquad(string squad, bool post, bool tactics)
        {
            SquadOn = tactics;
            SquadId = tactics ? squad : null;
            _hasPost = tactics && post;
            _postSet = false;
            SquadVolleyFired = false;
            _squadHoldTimer = 0f;
            _bodyguardOf = null;
        }

        private List<Rect> _deckRects;

        /// <summary>Gives a level-1 robot its deck leash (MV-697) — the same
        /// <see cref="MaxWorlds.Factories.MowerHutch.SetAreaFootprint"/> idiom MV-683 gave a mobile
        /// shed, extended to a union of rects rather than one, since a deck's own footprint need not be
        /// convex or singular. A robot never given one (every level-0 robot) is never clamped.</summary>
        public void SetDeckFootprint(List<Rect> deckRects) => _deckRects = deckRects;

        /// <summary>MV-697's leash: holds this robot's X/Z to the nearest point inside the union of its
        /// deck rects — the one thing ordinary wall collision does not stop it walking off (a deck has
        /// no railing on the edge a ramp climbs into). A no-op with no footprint set.</summary>
        /// <summary>MV-1466: tie-break id for every id-keyed steering/separation choice. The Unity instance id
        /// outside tests; under <see cref="DeterministicIds"/> a per-robot creation counter, so an EditMode
        /// sweep can reproduce every id ordering instead of whichever one earlier tests happened to leave.</summary>
        private int _uid;
        private int Uid => _uid != 0 ? _uid : (_uid = DeterministicIds ? DeterministicIdBase + (++_nextDeterministicId) : GetInstanceID());   // lazy: Awake does not run for AddComponent in EditMode
        public static bool DeterministicIds;
        public static int DeterministicIdBase;
        private static int _nextDeterministicId;

        /// <summary>MV-1466: hard floor on centre spacing. Below this a robot is slid clear directly,
        /// independent of walk speed (the steering push alone could not outrun a heap for slow kinds).</summary>
        private const float HardSpacing = 1.55f;
        private const float HardSpacingMaxSpeed = 3f;

        private void HardDeOverlap(float dt)
        {
            if (_cc == null || !_cc.enabled) return;
            // Only free-walking states: a lured/queued/emerging/submerged/teleporting/dormant robot's position
            // is owned by its own mechanic, and a lunge by its own dash.
            if (Current == State.Dead || Current == State.Dormant || Current == State.ReplicatorSeeking
                || Current == State.Submerged || Current == State.Emerging || Current == State.Teleport
                || Current == State.Lunge) return;
            _separationGrid.CollectNearby(Uid, transform.position, HardSpacing, _separationScratch);
            Vector3 shove = Vector3.zero;
            Vector3 p = transform.position;
            for (int i = 0; i < _separationScratch.Count; i++)
            {
                Vector3 away = p - _separationScratch[i]; away.y = 0f;
                float d = away.magnitude;
                if (d >= HardSpacing) continue;
                if (d < 1e-4f)
                {
                    float ang = Uid * 2.399963f;
                    away = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)); d = 0f;
                }
                else away /= d;
                shove += away * ((HardSpacing - d) * 0.5f);   // each of the pair takes half the deficit
            }
            if (shove.sqrMagnitude < 1e-8f) return;
            float maxStep = HardSpacingMaxSpeed * dt;
            if (shove.magnitude > maxStep) shove = shove.normalized * maxStep;
            CharacterControllerMotion.SafeMove(_cc, shove);
        }

        /// <summary>MV-1466: Rect.Contains excludes xMax/yMax, so the leash pins strictly inside.</summary>
        private const float DeckEdgeInset = 0.01f;

        private void ClampToDeckFootprint(float dt)
        {
            if (_deckRects == null || _deckRects.Count == 0) return;

            Vector3 p = transform.position;
            var point = new Vector2(p.x, p.z);
            foreach (Rect r in _deckRects)
                if (r.Contains(point)) return;

            Vector2 nearest = point;
            float bestDistSq = float.MaxValue;
            foreach (Rect r in _deckRects)
            {
                var candidate = new Vector2(Mathf.Clamp(p.x, r.xMin, r.xMax - DeckEdgeInset), Mathf.Clamp(p.z, r.yMin, r.yMax - DeckEdgeInset));
                float distSq = (candidate - point).sqrMagnitude;
                if (distSq < bestDistSq) { bestDistSq = distSq; nearest = candidate; }
            }

            // MV-1043: p.y (untouched by this clamp) can already be non-finite off an unguarded write
            // elsewhere — guarded so the deck leash never becomes a second path that ships a NaN.
            NanMoveLog.GuardedWrite(transform, ProofClamp(new Vector3(nearest.x, p.y, nearest.y)), name,   // MV-1501
                "RobotEnemy.ClampToDeckFootprint", dt);
        }

        // --- Replicator lure (MV-706) — World 2's factory pulls an unaware robot off Max toward its
        // own hatch instead of the ordinary Chase route. The Replicator itself owns the lure-eligibility
        // scan and the consume/double timing; this robot only knows how to walk toward a point and how
        // to refuse a second doubling for a while (or forever) once it's already been through one. ---

        /// <summary>Where this robot is walking while <see cref="State.ReplicatorSeeking"/> — the
        /// Replicator's own hatch position. Meaningless (last-set value) outside that state; read back
        /// by <see cref="MaxWorlds.Factories.Replicator.TickLure"/>'s own test.</summary>
        public Vector3 ReplicatorSeekTarget { get; private set; }

        /// <summary>MV-1488: true for the robot at queue slot 0 - its final approach ignores the crowd
        /// separation push (as a lunging robot does) so separation can never hold it outside the
        /// Replicator's arrive tolerance.</summary>
        public bool ReplicatorSeekIgnoresSeparation { get; private set; }

        /// <summary>MV-820: which 1-based area this robot was placed into — stamped once by whoever
        /// spawned it (<see cref="MaxWorlds.Enemies.AreaAccumulationDirector"/>'s Spawn/SeedGarrison/
        /// PlacePendingGarrison, the same "known before anything reads it" ordering <see cref="SetLevel"/>
        /// already gets), not re-derived live from position. 0 until stamped.</summary>
        public int AreaIndex { get; private set; }

        /// <summary>MV-972: also (re-)registers this robot with the live map's area gate under its new
        /// home zone — a pooled robot's own re-tagging, the same "known before anything reads it"
        /// ordering the field itself already gets. <c>area &lt;= 0</c> (the pooled-reset moment, this
        /// robot inactive between lives) is a no-op registration; the next real placement re-registers.</summary>
        public void SetAreaIndex(int area)
        {
            _all.Add(this);
            AreaIndex = area;
            if (area > 0) _spawnAreaIndex = area;
            if (area > 0)
                MapStaticBatchRoot.Active?.RegisterGatedActor(this, $"area{area}");
        }

        /// <summary>MV-972: <see cref="IZoneGatedActor.ZoneGatePosition"/> — this robot's own live world
        /// position, read by the gate only for the "never hidden within 22 m of Max" chase override.</summary>
        Vector3 IZoneGatedActor.ZoneGatePosition => transform.position;

        private bool _zoneGateVisible = true;

        /// <summary>MV-972: <see cref="IZoneGatedActor.SetZoneGateVisible"/> — the area gate's own
        /// verdict, combined with (never overwriting) whatever this robot's own intrinsic visibility
        /// already is via <see cref="RefreshBodyVisibility"/>. Called only from
        /// <see cref="MapStaticBatchRoot.ApplyAreaGate"/> — on a zone change and at most 4x/second.
        ///
        /// MV-981 change 4: always calls <see cref="RefreshBodyVisibility"/>, even when
        /// <paramref name="visible"/> matches the cached <see cref="_zoneGateVisible"/> already — a
        /// pooled robot's own renderer state can drift out of sync with this cached flag between calls
        /// (a fresh <see cref="_bodyRenderers"/> array from a rebuilt rig, a park/unpark round-trip)
        /// without this value ever changing, and the old early-return left the renderers wrong until the
        /// NEXT gate tick that actually flips it. This call is cheap by construction (a plain loop over
        /// an already-cached array, see that method's own doc), so paying it unconditionally here is the
        /// same trade <see cref="MapStaticBatchRoot.ApplyAreaGate"/> already makes calling this at most
        /// 4x/second for every registered actor.</summary>
        void IZoneGatedActor.SetZoneGateVisible(bool visible)
        {
            _zoneGateVisible = visible;
            RefreshBodyVisibility();
        }

        private bool _noReplicate;
        private bool _noReplicatePermanent;
        private float _noReplicateTimer;

        /// <summary>True while this robot must never be lured into a Replicator (MV-706) — a fresh
        /// doubled pair for a few seconds after emerging, or permanently for a boss-volley add
        /// (<see cref="TagNoReplicatePermanent"/>).</summary>
        public bool NoReplicate => _noReplicatePermanent || _noReplicate;

        /// <summary>Refuse the lure for <paramref name="seconds"/> (MV-706: a freshly doubled pair
        /// can't immediately walk back into the box that made them). Extends rather than shortens an
        /// already-running timer, same "never shortens" convention as <see cref="ApplyHalt"/>.</summary>
        public void TagNoReplicate(float seconds)
        {
            _noReplicate = true;
            _noReplicateTimer = Mathf.Max(_noReplicateTimer, seconds);
        }

        /// <summary>Refuse the lure forever (MV-706: a robot flung by a Big Bermuda volley,
        /// <see cref="MaxWorlds.Bosses.BigBermudaBoss"/>). One-way — nothing ever clears this.</summary>
        public void TagNoReplicatePermanent() => _noReplicatePermanent = true;

        /// <summary>MV-1396: true for a robot a relay added (the second twin), or the first twin of a
        /// drop-less input. Carried for the robot's whole life (cleared only by <see cref="ResetState"/>
        /// on a fresh pooled life); <see cref="Die"/> then announces no drop of any kind.</summary>
        public bool NoDrops { get; private set; }

        /// <summary>MV-1396: marks this robot drop-less for its whole life.</summary>
        public void TagNoDrops() => NoDrops = true;

        /// <summary>MV-820: true while this robot is spoken for by a Replicator — either actually
        /// seeking one (queued or mid-Intake, <see cref="State.ReplicatorSeeking"/>) or mid-attack and
        /// tagged to seek one the instant that attack finishes (<see cref="_hasPendingReplicatorSeek"/>).
        /// What a box's own eligibility scan reads to make sure two boxes never claim the same robot.</summary>
        public bool IsAssignedToReplicator => Current == State.ReplicatorSeeking || _hasPendingReplicatorSeek;

        private bool _hasPendingReplicatorSeek;
        private Vector3 _pendingReplicatorSeekTarget;

        /// <summary>Sets this robot lured toward a Replicator's hatch instead of Max (MV-706). Dead is
        /// the only outright no-op — MV-820 Change 1 lets a Dormant robot be woken by being assigned
        /// (no Alert beat: it's being physically pulled, not spotting Max on its own) and a robot
        /// mid-Telegraph/Lunge finish its committed attack first: this only TAGS the hand-off
        /// (<see cref="_hasPendingReplicatorSeek"/>) rather than yanking it out of the wind-up/strike —
        /// <see cref="TickRecover"/> is what actually starts the seek once that attack's own EnterRecover
        /// runs on its own schedule. Safe to call again on an already-seeking robot (a box's own refill
        /// re-targets a promoted queue slot this way) — it just refreshes the target point.</summary>
        public void SeekReplicator(Vector3 hatchPosition, bool ignoreSeparation = false)
        {
            if (!IsAlive) return;
            ReplicatorSeekIgnoresSeparation = ignoreSeparation;   // MV-1488: the queue head
            if (Current == State.Telegraph || Current == State.Lunge)
            {
                _hasPendingReplicatorSeek = true;
                _pendingReplicatorSeekTarget = hatchPosition;
                return;
            }
            if (Current != State.ReplicatorSeeking)
            {
                Current = State.ReplicatorSeeking;
                _stateTimer = 0f;
                _seekStallTimer = 0f; // MV-812: fresh stall window for a fresh seek
                _seekLastProgressDist = -1f;
                _seekElapsedSeconds = 0f; // MV-1066: fresh guaranteed-arrival window for a fresh seek
                _seekGiveUpDist = -1f; _seekGiveUpTimer = 0f; // MV-1501
                _zoneRouteBudget.Reset(); // MV-1066: a stale Chase-session cached step is never this seek's
                _bar?.SetReplicatorMarker(true);
            }
            if ((ReplicatorSeekTarget - hatchPosition).sqrMagnitude > 1e-4f) { _seekGiveUpDist = -1f; _seekGiveUpTimer = 0f; }   // MV-1501
            ReplicatorSeekTarget = hatchPosition;
        }

        /// <summary>Break off a lure and resume the ordinary chase (MV-820 R2/R3) — called when this
        /// robot's box dies, empties (capacity hits 0), or Max leaves its area. Also drops a not-yet-
        /// started pending hand-off (a robot still mid-Telegraph/Lunge when its box goes away), which a
        /// bare <see cref="Current"/> check would otherwise miss since that robot never actually reached
        /// <see cref="State.ReplicatorSeeking"/>.</summary>
        public void CancelReplicatorSeeking()
        {
            _hasPendingReplicatorSeek = false;
            ReplicatorSeekIgnoresSeparation = false;
            if (Current != State.ReplicatorSeeking) return;
            Current = State.Chase;
            _stateTimer = 0f;
            IsBeingDrawnIn = false;
            _bar?.SetReplicatorMarker(false);
        }

        /// <summary>True once a Replicator has pulled this robot past its hatch's arrive gate and
        /// started the Intake beat (MV-775) — this robot's own <see cref="TickReplicatorSeeking"/>
        /// stops moving it from here; the Replicator now drives its position directly (drawn into the
        /// mouth) until it despawns it into the cycle.</summary>
        public bool IsBeingDrawnIn { get; private set; }

        /// <summary>Hands this robot's position over to the Replicator's own Intake beat (MV-775). A
        /// no-op call site guard belongs to the caller (<see cref="MaxWorlds.Factories.Replicator"/>
        /// only calls this once, right as it removes the robot from its own seeking list).</summary>
        public void BeginReplicatorIntake() => IsBeingDrawnIn = true;

        /// <summary>MV-812: seconds of no real progress toward <see cref="ReplicatorSeekTarget"/> before
        /// <see cref="TickReplicatorSeeking"/> stops trusting <see cref="CharacterControllerMotion.SafeMove"/>
        /// and steps the robot directly for one frame instead — a robot pinned by another body's collider
        /// must not be able to stand still forever.</summary>
        private const float ReplicatorSeekStallSeconds = 1f;

        /// <summary>MV-812: closing less than this much distance counts as "no progress" for
        /// <see cref="ReplicatorSeekStallSeconds"/>'s own stall window.</summary>
        private const float ReplicatorSeekProgressThreshold = 0.05f;

        private float _seekStallTimer;
        private float _seekLastProgressDist = -1f; // MV-812: -1 is "no checkpoint yet this seek"

        /// <summary>MV-1066: seconds since THIS seek last entered <see cref="State.ReplicatorSeeking"/>
        /// fresh (reset only there, in <see cref="SeekReplicator"/> — never on a mere retarget as the
        /// queue shifts forward). Once this crosses <see cref="GuaranteedArrivalSeconds"/>, Lee's "no
        /// robot stays assigned and stationary" rule takes over regardless of how far the authored
        /// garrison placement that lured it actually was.</summary>
        private float _seekElapsedSeconds;

        /// <summary>MV-1066: Lee's own number for "a robot that has not reached its slot within
        /// this long is drawn straight to the hatch". Real seek distances (garrison robots lured from
        /// across a whole World 2 area, not just the next room) can run into the hundreds of metres —
        /// this ticket's own repro proved 60 s of ordinary beelining never closes that gap for most of
        /// a box's queue — so this is a hard guarantee, not a stall-recovery nudge.</summary>
        private const float GuaranteedArrivalSeconds = 6f;

        /// <summary>MV-1067: true only across the guaranteed-arrival PULL itself — the window the box's
        /// own green beam/tint tell must cover, per Lee's "I don't want robots just suddenly
        /// disappearing" (2026-10-02). Excludes <see cref="IsBeingDrawnIn"/> deliberately: once the
        /// robot has actually arrived and the normal Intake beat (hatch open/walk/shrink/close) has
        /// taken over, the pull itself is over even though <see cref="Current"/> and
        /// <see cref="_seekElapsedSeconds"/> alone can't tell the two states apart — see
        /// <see cref="MaxWorlds.Factories.Replicator"/>'s own pull-beam tracker and this class's own
        /// body-tint tell in <see cref="MaxWorlds.VFX.RobotRig"/>, both driven off this.</summary>
        public bool IsInGuaranteedArrivalGlide =>
            Current == State.ReplicatorSeeking && !IsBeingDrawnIn && _seekElapsedSeconds >= GuaranteedArrivalSeconds;

        /// <summary>MV-1501: seconds a seeking robot may make no progress before it drops the lure.</summary>
        private const float ReplicatorSeekGiveUpSeconds = 3f;
        /// <summary>MV-1501: within this distance of its slot a robot is "there", never "stuck".</summary>
        private const float ReplicatorSeekGiveUpMinDistance = 1f;
        /// <summary>MV-1501: after giving up, seconds before this robot may be lured again.</summary>
        private const float ReplicatorLureLockoutSeconds = 8f;
        private float _seekGiveUpTimer;
        private float _seekGiveUpDist = -1f;
        private float _lureLockoutTimer;
        private int _proofIgnoreVersion;

        /// <summary>MV-1501: true while this robot has recently given up on a relay and may not be lured again.</summary>
        public bool ReplicatorLureLockedOut => _lureLockoutTimer > 0f;

        /// <summary>MV-1501: a direct position write, clamped so it cannot end inside, or on the far side of,
        /// robot-proof cover. Y is whatever the caller asked for.</summary>
        private Vector3 ProofClamp(Vector3 to) => RobotProofCover.Clamp(_cc, transform.position, to);

        private bool TrackSeekGiveUp(float dist, float dt)
        {
            if (dist <= ReplicatorSeekGiveUpMinDistance) { _seekGiveUpTimer = 0f; _seekGiveUpDist = -1f; return false; }
            if (_seekGiveUpDist < 0f || _seekGiveUpDist - dist >= ReplicatorSeekProgressThreshold)
            {
                _seekGiveUpDist = dist;
                _seekGiveUpTimer = 0f;
                return false;
            }
            // Moved AWAY (knocked back, or repositioned): re-baseline here, so only walking forward from the
            // new spot counts as progress; the no-progress clock keeps running.
            if (dist - _seekGiveUpDist >= ReplicatorSeekProgressThreshold) _seekGiveUpDist = dist;
            _seekGiveUpTimer += dt;
            if (_seekGiveUpTimer < ReplicatorSeekGiveUpSeconds) return false;
            _lureLockoutTimer = ReplicatorLureLockoutSeconds;
            CancelReplicatorSeeking();   // back to Chase: it fights; it may be lured again after the lockout
            return true;
        }

        /// <summary>Walks toward <see cref="ReplicatorSeekTarget"/> (MV-706), routing around this room's
        /// own authored cover the same <see cref="EnemyNavigation.Waypoint"/>/<see cref="ZoneRouteGrid"/>
        /// way <c>TickChase</c> does (MV-1066 Step 2.2) — no sight gate, just the room-local steering,
        /// since a lured robot already knows exactly where it's going. Arrival itself is the
        /// Replicator's own call (it watches the distance and consumes the robot); this only ever closes
        /// the gap. MV-1066: past <see cref="GuaranteedArrivalSeconds"/> this drops routing altogether
        /// and glides straight at the real target instead — see that branch's own comment.
        ///
        /// MV-812 change 3: if distance to target hasn't closed by <see cref="ReplicatorSeekProgressThreshold"/>
        /// over the last <see cref="ReplicatorSeekStallSeconds"/>, this frame's step is applied directly to
        /// <see cref="Transform.position"/> instead of going through <see cref="CharacterControllerMotion.SafeMove"/>
        /// — a robot nudged off its slot or wedged by another body's collider closes the gap anyway rather
        /// than standing there forever.</summary>
        private void TickReplicatorSeeking(float dt)
        {
            if (IsBeingDrawnIn) return; // MV-775: the Replicator now moves this robot directly

            // MV-820 R3 (commitment): an assigned robot never cancels for proximity to Max, sight of
            // him, or taking damage, and never times out — it stops only via CancelReplicatorSeeking
            // (it dies, its box dies/empties, or Max leaves the area), called externally by the box.

            Vector3 rawTo = ReplicatorSeekTarget - transform.position;
            rawTo.y = 0f;
            float rawDist = rawTo.magnitude;
            if (rawDist <= 0.001f) { NudgeApart(dt, SeparationPush()); return; }   // MV-1442: parked on a slot, still shoved clear of a crowd

            _seekElapsedSeconds += dt; // MV-1066

            // MV-1066: guaranteed arrival — once this seek has run GuaranteedArrivalSeconds without
            // reaching its target, stop routing and stop tracking stalls; head straight at the real
            // target, collisions ignored, same direct-write escape as the stall nudge below, just
            // permanent instead of a one-off. MV-1067 (Lee, 2026-10-02: "I don't want robots just
            // suddenly disappearing"): this used to glide at a fixed 40 m/s — visibly faster than any
            // kind's own move speed, which read as a snap/teleport, the exact thing Lee rejected. It
            // now moves at this robot's own EffectiveMoveSpeed, same as every other walk in this file —
            // never a teleport — while Replicator's own green beam/tint tell (gated on
            // IsInGuaranteedArrivalGlide) makes the pull itself visible instead of relying on speed to
            // read as "something is happening".
            if (_seekElapsedSeconds >= GuaranteedArrivalSeconds)
            {
                // MV-1501: the glide no longer cuts straight through whatever stands between this robot and
                // the slot. It follows the same routed waypoint the walk uses, and every write is clamped
                // so it can never end inside, or on the far side of, robot-proof cover. A glide that makes
                // no progress for ReplicatorSeekGiveUpSeconds drops the lure (TrackSeekGiveUp).
                if (TrackSeekGiveUp(rawDist, dt)) return;
                MapZone glideZone = EnemyNavigation.Map?.ZoneAt(transform.position.x, transform.position.z);
                Vector3 glideWaypoint = EnemyNavigation.Waypoint(transform.position, ReplicatorSeekTarget,
                    glideZone?.id, true, _zoneRouteBudget, dt);   // MV-1501: every kind routes around cover on a lure
                Vector3 glideDir = glideWaypoint - transform.position; glideDir.y = 0f;
                glideDir = glideDir.sqrMagnitude > 1e-6f ? glideDir.normalized : rawTo / rawDist;
                RotateToward(glideDir, dt);
                float glideStep = Mathf.Min(EffectiveMoveSpeed * dt, rawDist);
                NanMoveLog.GuardedWrite(transform, ProofClamp(transform.position + glideDir * glideStep), name,
                    "RobotEnemy.TickReplicatorSeeking.GuaranteedArrival", dt);
                return;
            }

            // MV-1066 Step 2.2: route around this room's own authored cover to the slot — the same
            // EnemyNavigation.Waypoint + ZoneRouteGrid steering TickChase already uses (see that
            // method's own call below), reused rather than forked, so a lured robot stops beelining
            // through walls and other boxes on its way to the hatch.
            MapZone rawZone = EnemyNavigation.Map?.ZoneAt(transform.position.x, transform.position.z);
            Vector3 waypoint = EnemyNavigation.Waypoint(transform.position, ReplicatorSeekTarget,
                rawZone?.id, true, _zoneRouteBudget, dt);   // MV-1501: every kind routes around cover on a lure, not just the melee ones

            Vector3 to = waypoint - transform.position;
            to.y = 0f;
            float dist = to.magnitude;
            if (dist <= 0.001f) return;
            Vector3 dir = ReplicatorSeekIgnoresSeparation
                ? to / dist   // MV-1488: the queue head walks straight at slot 0
                : EnemySeparation.Steer(to / dist, SeparationPush());   // MV-1442

            // MV-820 R4: seeking speed is the speed this kind attacks at, not its ordinary chase speed
            // — the Charger's own committed charge lungeSpeed in a straight line, every other kind its
            // chase-with-sight EffectiveMoveSpeed. Sludge slow (a world rule) still applies to the
            // Charger's own number, which EffectiveMoveSpeed doesn't read.
            float speed = Kind == EnemyKind.Charger
                ? lungeSpeed * MapSlowZones.Instance.SpeedMultiplierAtMover(transform.position, _pivotAboveFeet)
                : EffectiveMoveSpeed;
            float step = Mathf.Min(speed * dt, dist);

            // MV-816 change 4: face the slot it's actually walking to, not whatever it was last facing
            // before the lure took over — same capped-rate turn FaceAndMove already uses elsewhere, so
            // a lured robot doesn't visibly drag sideways still facing Max.
            RotateToward(dir, dt);

            if (TrackSeekGiveUp(rawDist, dt)) return;   // MV-1501: progress toward the slot itself, not the rolling waypoint

            // MV-812 change 3: track whether this seek is actually closing the gap.
            if (_seekLastProgressDist < 0f) _seekLastProgressDist = dist; // first tick of this seek
            if (_seekLastProgressDist - dist >= ReplicatorSeekProgressThreshold)
            {
                _seekLastProgressDist = dist;
                _seekStallTimer = 0f;
            }
            else
            {
                _seekStallTimer += dt;
            }

            if (_seekStallTimer >= ReplicatorSeekStallSeconds)
            {
                // Stalled for a full window — step directly this frame, bypassing whatever collider is
                // pinning the CharacterController, then start a fresh window from the new position.
                // MV-1043: guarded the same as every other direct transform write this ticket found —
                // dir is a normalized (to/dist) vector, so a non-finite ReplicatorSeekTarget is the only
                // way this could turn non-finite.
                NanMoveLog.GuardedWrite(transform, ProofClamp(transform.position + dir * step), name,   // MV-1501
                    "RobotEnemy.TickReplicatorSeeking", dt);
                _seekStallTimer = 0f;
                _seekLastProgressDist = dist - step;
            }
            else
            {
                CharacterControllerMotion.SafeMove(_cc, dir * step);
            }
        }

        /// <summary>How far through the wind-up this enemy is, 0..1 (0 when not telegraphing).
        /// A read-only window into existing state so the readability VFX (YT-53) can draw a
        /// dodge-window indicator on the ground — a colour tell on a small robot doesn't read at
        /// the fixed ~72° camera with 20–30 enemies on screen. No behaviour change.</summary>
        public float TelegraphProgress =>
            Kind == EnemyKind.Dreadnought
                ? DreadnoughtTurretWarnProgress
                : Kind == EnemyKind.ArcStriker
                    ? (_arcStriker != null ? _arcStriker.MarkProgress : 0f)
                : Kind == EnemyKind.Orbital
                    ? (_orbital != null ? Mathf.Max(_orbital.GlowProgress, _orbital.SpinUpProgress < 1f ? _orbital.SpinUpProgress * 0.5f : 0f) : 0f)
                : Current == State.Telegraph && telegraphTime > 0f
                    ? Mathf.Clamp01(_stateTimer / telegraphTime)
                    : 0f;

        /// <summary>MV-757: how far through RATTLE this Grate Lurker is, 0..1 (0 outside RATTLE) — the
        /// same "read-only window for VFX" idiom as <see cref="TelegraphProgress"/>, so
        /// <see cref="MaxWorlds.VFX.TelegraphVfx"/> can draw a world-space ground tell for a wind-up
        /// that happens while the body itself is still hidden (<see cref="SetBodyVisible"/>).</summary>
        public float LurkerRattleProgress =>
            Kind == EnemyKind.Lurker && _lurkerPhase == LurkerCycle.Phase.Rattle
                ? Mathf.Clamp01(_lurkerPhaseElapsed / LurkerCycle.RattleDuration)
                : 0f;

        /// <summary>The Gunner's committed beam length and half-width (MV-312) — the same
        /// <see cref="lungeRange"/>/<see cref="contactRadius"/> fields <see cref="TickBeam"/> already
        /// hit-tests against (see <see cref="EnemyArchetype.Gunner"/>'s own doc comment for why they
        /// double as beam geometry), exposed read-only so <see cref="MaxWorlds.VFX.RobotRig"/> can draw
        /// the beam VFX from the same numbers gameplay uses, instead of a second copy that could drift.</summary>
        public float BeamRange => lungeRange;
        public float BeamHalfWidth => contactRadius;

        /// <summary>Melee/attack range this robot commits from — what a Blinker squad jump (MV-366)
        /// checks against to decide whether it's still worth blinking in, and how close a landing
        /// point needs to be to read as "arrives and attacks" rather than "arrives and walks the rest
        /// of the way".</summary>
        public float LungeRange => lungeRange;

        /// <summary>MV-716: mutable, not a hardcoded constant — a converted robot flips to
        /// <see cref="Core.Team.Player"/> permanently, until it is killed (MV-1035 removed the old timed
        /// expiry; see <see cref="TryConvert(bool)"/>). <see cref="Core.Team.Enemy"/> otherwise, exactly
        /// as before this ticket.</summary>
        private Team _team = Team.Enemy;

        public Team Team => _team;

        /// <summary>Fired on death (spawner decrements its live count). Arg = this enemy.</summary>
        public event Action<RobotEnemy> Died;

        private CharacterController _cc;
        private IDamageable _targetDamageable;

        /// <summary>MV-952: extends MV-946's fall recovery (Max, Sentinels) to robots — nothing
        /// previously returned a robot that fell out of the world, so it kept falling forever with
        /// every Sentinel and Max recovering around it. Re-seeded in <see cref="ResetState"/> from this
        /// life's own spawn position, same as <see cref="Sentinel"/>'s own field re-seeded in Init.</summary>
        private FallRecoveryState _fallRecovery;

        /// <summary>Max's own transform — fixed the moment it's acquired, and what every distance
        /// comparison in <see cref="RetargetIfNeeded"/> measures against even while <see cref="target"/>
        /// is pointed at a Sentinel or a captured robot (MV-362, extended MV-1092).</summary>
        private Transform _playerTarget;

        /// <summary>The Sentinel currently being engaged, or null while targeting Max or a captured
        /// robot (MV-362).</summary>
        private Sentinel _engagedSentinel;

        /// <summary>The captured (<see cref="Core.Team.Player"/>) robot currently being engaged, or
        /// null while targeting Max or a Sentinel (MV-1092) — the same proximity engage test
        /// <see cref="_engagedSentinel"/> already gets, extended rather than duplicated; see
        /// <see cref="RetargetIfNeeded"/>.</summary>
        private RobotEnemy _engagedCapturedRobot;
        private float _health;

        // --- MV-1278: Elite --------------------------------------------------------------------------

        /// <summary>Whether this life is an elite (MV-1278) — stamped only by <see cref="Apply"/>, off
        /// the per-spawn <see cref="EnemyArchetype.Elite"/> roll <see cref="MaxWorlds.Enemies.EliteRoll"/>
        /// made before this robot's archetype was built. Deliberately NEVER touched by
        /// <see cref="ResetState"/> (unlike <see cref="IsSplicer"/>) — <see cref="ResetState"/> runs
        /// again on every <c>OnEnable</c>, which happens AFTER <see cref="Apply"/> for a robot spawned
        /// while its GameObject is still inactive (<see cref="AreaAccumulationDirector.CreateInstance"/>/
        /// <see cref="EnemySpawner.CreateInstance"/>), so a flag <see cref="ResetState"/> clears would be
        /// wiped the instant that first <c>OnEnable</c> fires. <see cref="maxHealth"/> is the existing
        /// proof this is safe: it is stamped in <see cref="Apply"/>/<see cref="Retoughen"/> only, never
        /// read or reset by <see cref="ResetState"/>, and has survived exactly this ordering since before
        /// this ticket.</summary>
        public bool IsElite { get; private set; }

        /// <summary>This elite's affix, <see cref="EliteAffix.None"/> for a plain elite or a non-elite.
        /// See <see cref="IsElite"/>.</summary>
        public EliteAffix Affix { get; private set; }

        /// <summary>MV-1321: true for a garrison robot authored with <see cref="MaxWorlds.Arena.WorldGarrisonEntry.carriesKey"/>
        /// — stamped once from the archetype in <see cref="Apply"/>, same "pooled robot, never carries a
        /// previous life's flag forward" footing as <see cref="IsElite"/>. Drives the "ELITE  KEY"
        /// nameplate (<see cref="MaxWorlds.UI.WorldHealthBar.SetEliteMarker"/>) and this robot's own
        /// VaultKey drop on removal — a kill, a clean-up safety-net kill (<see cref="Die"/>, either way),
        /// or a <see cref="Despawn"/>.</summary>
        public bool CarriesKey { get; private set; }

        /// <summary>MV-1285: the other half of this Linked pair, or null if this robot never paired
        /// (point 2's "reroll"/"plain elite" fallback), its partner is dead, or the tether has snapped
        /// (point 5's distance break, or point 4's death). See <see cref="TryEstablishLink"/>,
        /// <see cref="BreakLink"/>, <see cref="TickLinked"/>.</summary>
        public RobotEnemy LinkedPartner { get; private set; }

        /// <summary>Point 2's own "nearest robot ... within 8 m".</summary>
        private const float LinkSearchRadius = 8f;

        /// <summary>Point 5's own "more than 12 m apart".</summary>
        private const float LinkBreakDistance = 12f;

        /// <summary>Point 4's own "3 s countdown ring".</summary>
        private const float LinkReviveSeconds = 3f;

        /// <summary>True once this robot has run its one-time Linked pairing search (see
        /// <see cref="TryEstablishLink"/>) — never retried, whichever way it resolved.</summary>
        private bool _linkPairingAttempted;

        /// <summary>Counting down to a revenge heal while &gt;= 0 (point 4); -1 means no countdown is
        /// running. Started by this robot's own Linked partner's <see cref="Die"/>.</summary>
        private float _linkReviveTimer = -1f;

        /// <summary>How many robots in <see cref="_active"/> are a LIVE elite (alive, <see cref="IsElite"/>)
        /// in <paramref name="areaIndex"/> right now — what <see cref="MaxWorlds.Enemies.EliteRoll.TryRoll"/>
        /// checks against a world's <see cref="MaxWorlds.Arena.WorldDials.eliteMaxPerArea"/> before
        /// offering a new one. A captured/converted elite (<see cref="Team"/> flipped to
        /// <see cref="Core.Team.Player"/>) still counts here — the cap is about how many tough enemy
        /// bodies have existed in the area, not how many are still fighting Max — but an ally's own ring/
        /// tag/affix behaviour is suppressed regardless (<see cref="VFX.GroundAnchorVfx"/>,
        /// <see cref="TickBody"/>'s own marker refresh).</summary>
        public static int LiveEliteCountInArea(int areaIndex)
        {
            int n = 0;
            for (int i = 0; i < _active.Count; i++)
            {
                RobotEnemy r = _active[i];
                if (r != null && r.IsElite && r.IsAlive && r.AreaIndex == areaIndex) n++;
            }
            return n;
        }

        // --- MV-716: Splicer (enemy -> Sentinel) ---------------------------------------------------

        /// <summary>How far a Splicer's line-of-sight channel reaches (spec table).</summary>
        public const float SpliceRange = 10f;

        /// <summary>How long a Splicer's channel takes to complete (spec table).</summary>
        public const float SpliceChannelSeconds = 2.5f;

        /// <summary>A skin/role on the existing Gunner kind (spec: "not a new kind"), not gated on
        /// <see cref="Kind"/> here — a Splicer is still Kind == Gunner, this flag is the role stamped on
        /// top of it. Set by whatever placement path spawns a Splicer; cleared by <see cref="ResetState"/>
        /// so a pooled robot never inherits the last life's role.</summary>
        public bool IsSplicer { get; private set; }

        public void MarkAsSplicer() => IsSplicer = true;

        /// <summary>True while this Splicer is mid-channel on a Sentinel.</summary>
        public bool IsChannelingSplice { get; private set; }

        /// <summary>Seconds elapsed in the current channel — 0 while not channeling.</summary>
        public float SpliceChannelElapsed { get; private set; }

        private Sentinel _spliceTarget;

        /// <summary>Begins channeling on <paramref name="target"/> — trigger conditions per the spec
        /// table: this Splicer alive, not already channeling, the target within <see cref="SpliceRange"/>
        /// and in line of sight, and no Sentinel anywhere already spliced (<see cref="Sentinel.TryAcquireSpliceLock"/>,
        /// AC2). The lock is claimed here and held through the whole channel + hijack, released only by
        /// <see cref="CancelSpliceChannel"/> or the Sentinel's own hijack expiry.</summary>
        public bool TryBeginSpliceChannel(Sentinel target, float distance, bool hasLineOfSight)
        {
            if (!IsSplicer || !IsAlive || IsChannelingSplice) return false;
            if (target == null || !target.IsAlive) return false;
            if (distance > SpliceRange || !hasLineOfSight) return false;
            if (!Sentinel.TryAcquireSpliceLock(target)) return false;

            IsChannelingSplice = true;
            SpliceChannelElapsed = 0f;
            _spliceTarget = target;
            return true;
        }

        /// <summary>Advances the channel. Cancels it (releasing the world-wide lock) the instant this
        /// Splicer dies, its target dies, or line of sight breaks (spec table's "until" column) — never
        /// lets a channel silently keep counting toward completion once any of those has happened.
        /// Completes it into <see cref="Sentinel.BeginHijack"/> once <see cref="SpliceChannelSeconds"/>
        /// have elapsed.</summary>
        public void TickSpliceChannel(float deltaTime, bool hasLineOfSight)
        {
            if (!IsChannelingSplice) return;
            if (!IsAlive || _spliceTarget == null || !_spliceTarget.IsAlive || !hasLineOfSight)
            {
                CancelSpliceChannel();
                return;
            }

            SpliceChannelElapsed += deltaTime;
            if (SpliceChannelElapsed >= SpliceChannelSeconds)
            {
                Sentinel target = _spliceTarget;
                IsChannelingSplice = false;
                _spliceTarget = null;
                target.BeginHijack(Sentinel.HijackSeconds); // world-wide lock stays held, now owned by the hijack
            }
        }

        /// <summary>Cancels a channel in progress and releases the world-wide splice lock. A no-op if
        /// not currently channeling (safe to call unconditionally from <see cref="Die"/>).</summary>
        public void CancelSpliceChannel()
        {
            if (!IsChannelingSplice) return;
            IsChannelingSplice = false;
            Sentinel.ReleaseSpliceLock(_spliceTarget);
            _spliceTarget = null;
        }

        /// <summary>MV-1016: the real per-frame Splicer path — <see cref="TryBeginSpliceChannel"/> and
        /// <see cref="TickSpliceChannel"/> were MV-716 scaffolding with no caller until this. Not
        /// <see cref="IsSplicer"/> is the overwhelming common case and costs one bool check. Already
        /// channeling just advances it, recomputing line of sight fresh each tick (same "look, once"
        /// idiom <see cref="TickBody"/>'s own sight tick above uses) — never trusting a stale hit from
        /// the tick the channel began. Otherwise looks for the nearest un-hijacked <see cref="Sentinel"/>
        /// on this robot's own combat level (<see cref="NearestUnhijackedSentinelOnLevel"/>) and tries to
        /// start one. Returns true whenever a channel is in progress at the end of this call (just
        /// started, or already running) — <see cref="TickBody"/> uses that to skip this tick's ordinary
        /// state-machine movement, per the spec table's "channeling: does not move".</summary>
        private bool TickSplicer(float dt)
        {
            if (!IsSplicer) return false;

            if (IsChannelingSplice)
            {
                bool channelLineOfSight = _spliceTarget != null && LineOfSight.Between(transform, _spliceTarget.transform);
                TickSpliceChannel(dt, channelLineOfSight);
                return IsChannelingSplice;
            }

            Sentinel nearest = NearestUnhijackedSentinelOnLevel();
            if (nearest == null) return false;

            float distance = Vector3.Distance(transform.position, nearest.transform.position);
            bool hasLineOfSight = LineOfSight.Between(transform, nearest.transform);
            return TryBeginSpliceChannel(nearest, distance, hasLineOfSight);
        }

        /// <summary>The nearest live, un-hijacked <see cref="Sentinel"/> sharing this robot's own combat
        /// level (floor vs deck, <see cref="CombatLevel.SameLevel"/> — fails open with no live map, same
        /// as every other caller of it) — what a Splicer picks its channel target from every tick it
        /// isn't already channeling.</summary>
        private Sentinel NearestUnhijackedSentinelOnLevel()
        {
            Sentinel nearest = null;
            float nearestSqr = float.MaxValue;
            IReadOnlyList<Sentinel> active = Sentinel.Active;
            for (int i = 0; i < active.Count; i++)
            {
                Sentinel s = active[i];
                // MV-1113: a Sentinel still mid-arrival is untargetable — a Splicer must not channel on it.
                if (s == null || !s.IsAlive || s.IsHijacked || s.IsArriving) continue;
                if (!CombatLevel.SameLevel(EnemyNavigation.Map, transform.position, s.transform.position)) continue;

                float sqr = (s.transform.position - transform.position).sqrMagnitude;
                if (sqr < nearestSqr) { nearestSqr = sqr; nearest = s; }
            }
            return nearest;
        }

        // --- MV-716: Override (Max -> robot) — MV-1035 removed the 20s expiry/burnout blast and the
        // fixed MaxConvertedRobots=3 cap: a converted robot (whichever ability converted it) now stays
        // an ally until it is killed, and the live cap is whatever ConversionCap is set to. -----------

        /// <summary>HP fraction below which this robot exposes an override port (spec: "below 25%") —
        /// still the gate for the parameterless <see cref="TryConvert()"/> overload (MV-716's Override
        /// ability, not yet wired to a live trigger). The TRAP ability (MV-1035) converts via
        /// <see cref="TryConvert(bool)"/> with this bypassed — a caught robot converts regardless of HP.</summary>
        public const float OverrideHealthThreshold = 0.25f;

        /// <summary>MV-1035: how many robots may be converted to Max's side at once, right now —
        /// replaces the old fixed <c>MaxConvertedRobots</c> constant. The TRAP ability sets this to the
        /// current HOLD level (<c>p_tcap</c>) before each conversion; nothing else in production calls
        /// <see cref="TryConvert(bool)"/>. Defaults to 1 so a caller that never touches this still allows
        /// a single conversion rather than none.</summary>
        public static int ConversionCap { get; set; } = 1;

        private static readonly List<RobotEnemy> _converted = new List<RobotEnemy>(4);

        /// <summary>Every robot currently converted to Max's side, world-wide.</summary>
        public static IReadOnlyList<RobotEnemy> Converted => _converted;

        /// <summary>True while this robot is alive, not already converted, and below
        /// <see cref="OverrideHealthThreshold"/> HP — the "port exposed" condition that gates the
        /// parameterless <see cref="TryConvert()"/>. What ELSE has to be true for a conversion to
        /// actually trigger (a proximity check, a channel, whatever a given ability requires) is that
        /// ability's own responsibility, not this robot's.</summary>
        public bool IsPortExposed => IsAlive && !IsConverted && HealthNormalized < OverrideHealthThreshold;

        /// <summary>True while this robot is converted to Max's side. Permanent (MV-1035) until this
        /// robot dies — no more timed expiry.</summary>
        public bool IsConverted { get; private set; }

        /// <summary>Attempts to convert this robot for MV-716's Override ability — health-gated via
        /// <see cref="IsPortExposed"/>. See <see cref="TryConvert(bool)"/> for the TRAP ability's own
        /// entry point, which bypasses the health gate.</summary>
        public bool TryConvert() => TryConvert(requirePortExposed: true);

        /// <summary>Attempts to convert this robot. <paramref name="requirePortExposed"/> true (the
        /// parameterless overload) keeps MV-716's original health-gated Override precondition; false is
        /// the TRAP ability's own entry point (MV-1035) — any living, not-yet-converted enemy-team robot
        /// it holds converts regardless of HP, since capture (not low health) is TRAP's own trigger
        /// condition. Either way, refused if Max already has <see cref="ConversionCap"/> converted — the
        /// existing ones are left untouched, never evicted for a newer one.</summary>
        public bool TryConvert(bool requirePortExposed)
        {
            // MV-1217: a Dreadnought never converts, whichever ability drives this call — CAPTURE/TRAP
            // (requirePortExposed: false) and Override (requirePortExposed: true) alike. The first
            // kind-based exclusion in this method (see its own doc comment on the "no existing
            // precedent" history) rather than a change to IsPortExposed/IsTrapCatchable, since both of
            // those feed other read-only UI/targeting queries that should keep reporting the truth about
            // this robot's health/catchability even though an actual conversion attempt is refused.
            if (Kind == EnemyKind.Dreadnought) return false;
            if (requirePortExposed) { if (!IsPortExposed) return false; }
            else if (!IsAlive || IsConverted) return false;
            if (_converted.Count >= ConversionCap) return false;

            IsConverted = true;
            _team = Team.Player;
            // MV-1283 point 2: a captured Molten elite's trail is removed, same as on death.
            ClearMoltenPatches();
            // MV-1284 point 4: a captured Projector's dome drops at once, same as on death.
            CollapseDomeVisual();
            // MV-1286: a captured Jammer's own field drops at once, same reasoning.
            HideJammerFieldImmediate();
            _orbital?.PopAll();   // MV-1344: a captured ORBITAL's missiles pop, and it stops firing.
            _arcStriker?.Cancel();   // MV-1426: a captured ARC STRIKER's live mark drops with no strike.
            _rifle?.Cancel();        // MV-1429: ... and a captured marksman's aim line.
            // MV-1285: a captured Linked elite's tether snaps too, same as on death — "not captured"
            // is one of the partner-eligibility conditions in TryEstablishLink, so this also keeps a
            // captured ally from ever being picked as a fresh pairing candidate.
            BreakLink();
            _converted.Add(this);
            return true;
        }

        // --- MV-1035: TRAP ability (Ghostbusters-style catch -> hold -> convert) ---------------------

        /// <summary>The ally body colour a TRAP conversion lerps toward (spec: #5BE35A). Public
        /// (MV-1089): <see cref="MaxWorlds.VFX.RobotRig"/> is what actually drives a real robot's
        /// visible body colour (see <see cref="BeginTrapConversion"/>'s own doc comment for why
        /// <see cref="_skin"/> alone never reaches the screen), so it needs this value too.</summary>
        public static readonly Color TrapAllyColor = new Color(0.357f, 0.890f, 0.353f);

        /// <summary>How long the orange-&gt;green body lerp takes once a trap starts converting what it
        /// holds (spec: ~4.5s).</summary>
        public const float TrapConversionSeconds = 4.5f;

        private bool _trapHeld;
        private bool _trapConverting;
        private float _trapConvertElapsed;
        private Color _trapConvertFromColor;
        private CharacterSkin _skin;

        /// <summary>True while a <see cref="MaxWorlds.Weapons.RobotTrap"/> is holding (or converting)
        /// this robot — frozen, untargetable and undamageable from the moment it is caught. See
        /// <see cref="IsDamageable"/> and <see cref="IsEngageable"/>.</summary>
        public bool IsTrapHeld => _trapHeld;

        public bool IsTrapConverting => _trapConverting;

        /// <summary>0 while not converting; the conversion lerp's own progress while
        /// <see cref="IsTrapConverting"/>; 1 once <see cref="IsConverted"/> (and forever after, until
        /// this robot dies) — what <see cref="MaxWorlds.VFX.RobotRig"/> reads to drive the body tint
        /// itself (MV-1089), since a RobotRig-built body carries no <see cref="CharacterSkin"/> for
        /// <see cref="BeginTrapConversion"/>'s own write to ever reach.</summary>
        public float TrapConversionProgress01 =>
            IsConverted ? 1f
            : (_trapConverting && TrapConversionSeconds > 0f ? Mathf.Clamp01(_trapConvertElapsed / TrapConversionSeconds) : 0f);

        /// <summary>Eligible to be caught by a TRAP right now (MV-1035): alive, on the enemy team, not
        /// already converted or held, and not a Splicer mid-channel (spec: "Splicers mid-channel are
        /// never caught"). A boss is never a <see cref="RobotEnemy"/> at all (see
        /// <see cref="MaxWorlds.Bosses.BigBermudaBoss"/>), so "bosses are never caught" needs no check
        /// here — a trap can only ever iterate this type.</summary>
        public bool IsTrapCatchable => IsAlive && Team == Team.Enemy && !IsConverted && !_trapHeld && !IsChannelingSplice;

        /// <summary>MV-1465: what a <see cref="MaxWorlds.Weapons.RobotTrap"/> actually checks before it
        /// catches: <see cref="IsTrapCatchable"/> AND not a Dreadnought (MV-1217 makes it immune to
        /// capture; <see cref="IsTrapCatchable"/> itself stays truthful for its read-only users). A
        /// robot the trap can never convert must never be caught — no hold, tether, tint or slot.</summary>
        public bool CanBeCaughtByTrap => IsTrapCatchable && Kind != EnemyKind.Dreadnought;

        /// <summary>MV-1465: clean release of a robot a trap holds but will not (or can no longer)
        /// convert — conversion refused (cap full / immune kind), or the trap ending. Clears the hold
        /// and any conversion in progress, restores the body colour and the hold marker, so normal AI
        /// resumes. No-op on a robot that is not held.</summary>
        public void ReleaseTrapHold()
        {
            if (!_trapHeld && !_trapConverting) return;
            _trapHeld = false;
            _trapConverting = false;
            _trapConvertElapsed = 0f;
            if (_skin == null) _skin = GetComponent<CharacterSkin>();
            _skin?.SetAllyOverrideColor(null);
            _bar?.SetTrapMarker(false, false);
        }

        /// <summary>Caught: frozen, untargetable, undamageable from this instant (MV-1035). Releases any
        /// held lunge-attack token immediately, the same "never leak a token" idiom <see cref="Die"/>/
        /// <see cref="Despawn"/> already use, since a caught robot may never reach either of those to
        /// hand it back on its own.</summary>
        public void BeginTrapHold()
        {
            if (!IsAlive || _trapHeld) return;
            if (_holdsAttackToken) { LungeTokenPool.Release(); _holdsAttackToken = false; }
            _trapHeld = true;
            _bar?.SetTrapMarker(true, false);
        }

        /// <summary>Starts the orange-&gt;green conversion lerp (MV-1035) — still frozen/untargetable.
        /// Caches this body's current colour as the lerp's start so the fade always begins from whatever
        /// it actually looked like, not an assumed default.
        ///
        /// MV-1089: <see cref="_skin"/> is <see langword="null"/> for every real, RobotRig-built robot —
        /// <see cref="MaxWorlds.VFX.CharacterSkinDirector"/> never attaches a <see cref="CharacterSkin"/>
        /// to a body carrying <see cref="MaxWorlds.VFX.SelfDrivenTint"/>, which every
        /// <see cref="MaxWorlds.VFX.RobotRig"/> part does (the same wrong-object shape MV-1071 fixed for
        /// Max's hit flash). The write below is therefore a no-op on a real game robot; it is kept for a
        /// test double that attaches its own <see cref="CharacterSkin"/> directly. The write that actually
        /// reaches the screen is <see cref="MaxWorlds.VFX.RobotRig"/>'s own capture-tint block in
        /// <c>LateUpdate</c>, which reads <see cref="TrapConversionProgress01"/> straight off this robot
        /// instead.</summary>
        public void BeginTrapConversion()
        {
            if (!_trapHeld || _trapConverting) return;
            _trapConverting = true;
            _trapConvertElapsed = 0f;
            if (_skin == null) _skin = GetComponent<CharacterSkin>();
            _trapConvertFromColor = _skin != null ? _skin.BodyColor : Color.white;
        }

        /// <summary>Advances the TRAP conversion colour lerp — call every frame while converting.
        /// Completes the conversion (via <see cref="TryConvert(bool)"/>, health-gate bypassed) and
        /// returns true the instant the lerp reaches its end. See <see cref="BeginTrapConversion"/>'s own
        /// doc comment for why the <see cref="_skin"/> write below never reaches a real robot's screen.</summary>
        public bool TickTrapConversion(float dt)
        {
            if (!_trapConverting) return false;

            _trapConvertElapsed += dt;
            float t = TrapConversionSeconds > 0f ? Mathf.Clamp01(_trapConvertElapsed / TrapConversionSeconds) : 1f;
            _skin?.SetAllyOverrideColor(Color.Lerp(_trapConvertFromColor, TrapAllyColor, t));
            if (t < 1f) return false;

            _trapConverting = false;
            _trapHeld = false;
            bool converted = TryConvert(requirePortExposed: false);
            // MV-1465: a refused conversion (cap full / immune kind) is a clean release, not a half-capture.
            if (!converted) _skin?.SetAllyOverrideColor(null);
            _bar?.SetTrapMarker(converted, converted);
            return converted;
        }

        private float _stateTimer;
        private float _verticalVel;
        private Vector3 _lungeDir;
        private bool _dealtThisLunge;

        /// <summary>MV-1228: which of the Breaker's two attacks this Telegraph/Lunge/Recover cycle is —
        /// set at commit (<see cref="TickChase"/>), read by <see cref="TickTelegraph"/>/<see cref="TickLunge"/>/
        /// <see cref="TickRecover"/>/<see cref="HandleWallContact"/> to pick the ram's numbers (reusing
        /// the Charger's own fields) or the punch's own constants. Meaningless for every other kind.</summary>
        private bool _breakerIsRam;

        /// <summary>MV-1228: every <see cref="Sentinel"/> the Breaker's current ram has already hit —
        /// cleared at Telegraph completion alongside <see cref="_dealtThisLunge"/>, so a Sentinel
        /// standing in the ram's path for several consecutive ticks takes the hit once, not once per
        /// tick of overlap.</summary>
        private readonly List<Sentinel> _breakerRamSentinelsHit = new List<Sentinel>(4);

        /// <summary>Counts down to the next contact-damage tick for a non-lunging kind (MV-428).
        /// Seeded to a full <see cref="EffectiveContactCooldown"/> on reset — same "no free first hit"
        /// convention as <see cref="_teleportTimer"/> — and read/reset only by
        /// <see cref="TickContactTouch"/>.</summary>
        private float _contactCooldownTimer;

        // MV-1379: blocked-melee cover break-through state — see TickBlockedByDestructibleCover.
        private const float CoverBreakStallSeconds = 1f;   // ticket: "has not decreased for 1.0 s"
        private const float CoverBreakRange = 1.5f;        // ticket: "within 1.5 m of the piece"
        private const float CoverBreakProgressEpsilon = 0.05f;
        private float _coverBreakBestDist = float.MaxValue;
        private float _coverBreakStallTimer;
        private float _coverBreakHitTimer;

        /// <summary>True while this robot holds a slot in <see cref="LungeTokenPool"/> (MV-428) —
        /// only ever set for a Rusher/Blinker that is mid-Telegraph or mid-Lunge. Tracked per-instance
        /// so <see cref="Die"/>/<see cref="Despawn"/> can hand the token back even if death interrupts
        /// the attack before it reaches Recover.</summary>
        private bool _holdsAttackToken;

        /// <summary>Counts down to the next Force Field ram-drain (MV-586) — a robot body blocked by
        /// the bubble never reaches <see cref="TryContactDamage"/>/<see cref="TickContactTouch"/>, so
        /// without this the shield cost nothing to grind on forever. Rate-limited to this robot's own
        /// <see cref="recoverTime"/> (floored at <see cref="MinForceFieldRamInterval"/>), ticked down
        /// unconditionally in <see cref="Update"/> — same "no free first hit" seeding as
        /// <see cref="_contactCooldownTimer"/> would give, but zero here is correct: the very first
        /// contact with a freshly-raised bubble should cost it immediately, the same as ramming Max
        /// himself would.</summary>
        private float _forceFieldRamCooldownTimer;

        /// <summary>Floor on the ram rate limit (MV-586 spec) — a robot pushing against the bubble
        /// ticks the shield down at its own attack cadence, never faster than this even if its
        /// archetype's <see cref="recoverTime"/> is shorter.</summary>
        private const float MinForceFieldRamInterval = 0.5f;

        private MaterialPropertyBlock _mpb;
        private Vector3 _knockback;
        [Tooltip("How fast a spray shove bleeds off (m/s²). Higher = a shorter shove (YT-64).")]
        [SerializeField] private float knockbackDecay = 28f;

        /// <summary>Rounds cover and walls it presses into (YT-68), latched rather than a bare timer
        /// since MV-447 — see <see cref="WallLatch"/>'s own doc comment for the two bugs that lived in
        /// the timer this replaced.</summary>
        private readonly WallLatch _wallLatch = new WallLatch();

        /// <summary>Which room this robot counts itself as routing from right now (MV-447 cause 3) —
        /// see <see cref="ZoneHysteresis"/>'s own doc comment for the boundary-flip bug this fixes.</summary>
        private readonly ZoneHysteresis _zoneHysteresis = new ZoneHysteresis();

        /// <summary>Holds this robot to its current route decision for a minimum dwell (MV-477) —
        /// see <see cref="RouteDwell"/>'s own doc comment for the hedge-specific flip this fixes.
        /// </summary>
        private readonly RouteDwell _routeDwell = new RouteDwell();

        /// <summary>The last <see cref="EnemyNavigation.RouteEpoch"/> this robot has seen. A change
        /// means a gate opened or shut, or the level reset, since the last Chase tick — a genuinely
        /// new route decision that must not wait out <see cref="_routeDwell"/>'s own clock (MV-477).
        /// </summary>
        private int _routeEpoch;

        /// <summary>Throttles how often this robot's in-room <see cref="ZoneRouteGrid"/> step is
        /// re-solved (MV-611) — see <see cref="ZoneRouteBudget"/>'s own doc comment. Irrelevant for a
        /// kind that never sets <c>useZoneRoute</c> (<see cref="UsesGridRoute"/> false), which never
        /// touches it.</summary>
        private readonly ZoneRouteBudget _zoneRouteBudget = new ZoneRouteBudget();

        /// <summary>Below this fraction of <see cref="standoffRange"/>, a ranged kind backs off
        /// (MV-447 cause 4). Tuned against <see cref="StandoffCloseInFraction"/> to leave a band wide
        /// enough that ordinary chase jitter can't cross it twice in one tick.</summary>
        private const float StandoffBackOffFraction = 0.85f;

        /// <summary>Above this fraction of <see cref="standoffRange"/>, a ranged kind closes in
        /// (MV-447 cause 4). Between this and <see cref="StandoffBackOffFraction"/> it holds.</summary>
        private const float StandoffCloseInFraction = 1.15f;

        // --- MV-715: World 3's Reef re-skins — each of the eight kinds keeps its base archetype and
        // state machine (WorldEnemyOverride only ever renames/re-tints, see EnemyArchetype.WithOverride)
        // and gets exactly ONE behaviour tweak, gated on Skin so a base-table (non-Reef) robot of the
        // same Kind is never affected. ---
        private const string ReefSkinTag = "reef";

        /// <summary>Anglerfish-bot (Blinker's Reef reskin): invisible except its lure-light until Max
        /// closes within this range, at which point the whole body renders normally.</summary>
        private const float AnglerfishVisibleRange = 6f;

        /// <summary>Dredge Hulk (Brute's Reef reskin): damage multiplier for a hit that arrived from
        /// its front arc — armour plate there means it must be flanked. Full damage (1x) from every
        /// other angle.</summary>
        private const float DredgeHulkFrontArmorMultiplier = 0.4f;

        /// <summary>Scrap Eel (Rusher's Reef reskin): how fast its S-curve wobble oscillates.</summary>
        private const float ScrapEelWobbleFrequency = 2.4f;

        /// <summary>Scrap Eel (Rusher's Reef reskin): how far the S-curve pushes sideways, as a
        /// fraction of its forward direction — kept well under 1 so it still reads as "toward Max",
        /// just harder to lance through in a straight line.</summary>
        private const float ScrapEelWobbleAmplitude = 0.5f;

        /// <summary>Salvage Crab (Bruiser's Reef reskin): fixed sideways bias on its approach, standing
        /// in for the "charges sideways" tell now that MV-428 has removed the Bruiser's lunge outright
        /// (there is no straight-line dash left to redirect) — see <see cref="LungesAsKind"/>.</summary>
        private const float SalvageCrabSidewaysBias = 0.35f;

        /// <summary>Anglerfish-bot's stealth (MV-715, AC2) — public, same "an EditMode test can drive
        /// it directly" reasoning as <see cref="MaxWorlds.Factories.MowerHutch.Build"/>. A no-op for
        /// every kind/skin other than the Reef Blinker.</summary>
        public void ApplyReefStealthVisibility(float distanceToPlayer)
        {
            if (Kind != EnemyKind.Blinker || Skin != ReefSkinTag) return;
            SetBodyVisible(distanceToPlayer <= AnglerfishVisibleRange);
        }

        /// <summary>Shared front-arc test (MV-715 Dredge Hulk, MV-1281 Shielded): whether
        /// <paramref name="hitDirection"/> — the same source-to-target travel convention every
        /// <see cref="DamageInfo"/> already uses (e.g. WaterBlaster's own <c>transform.forward</c>) —
        /// arrived from this robot's front half. Its reverse points back toward whoever dealt the hit,
        /// so a positive dot with this robot's own forward means the attacker was in front of it. A
        /// flattened zero direction (ShoulderRack rockets/WaterBalloon send <see cref="Vector3.up"/>,
        /// Orbitals <see cref="Vector3.down"/>, Force Field sends outward) never counts as front.</summary>
        private bool IsFrontArcHit(Vector3 hitDirection)
        {
            Vector3 towardAttacker = -hitDirection;
            towardAttacker.y = 0f;
            if (towardAttacker.sqrMagnitude < 1e-6f) return false;
            return Vector3.Dot(towardAttacker.normalized, transform.forward) > 0f;
        }

        /// <summary>Dredge Hulk's front-arc armour (MV-715, AC3). Returns 1 (no reduction) for every
        /// kind/skin other than the Reef Brute. See <see cref="IsFrontArcHit"/>'s own doc comment for
        /// what counts as front.</summary>
        private float DredgeHulkFrontArcMultiplier(Vector3 hitDirection)
        {
            if (Kind != EnemyKind.Brute || Skin != ReefSkinTag) return 1f;
            return IsFrontArcHit(hitDirection) ? DredgeHulkFrontArmorMultiplier : 1f;
        }

        /// <summary>Shielded elite's front-arc plate (MV-1281 point 2): a hit arriving from this
        /// robot's front half is fully deflected (x0), never merely reduced — "it is 0 or full" per the
        /// ticket's own "do not re-raise". Returns 1 (no reduction) for every robot that is not a LIVE
        /// Shielded elite on <see cref="Team.Enemy"/> — once this elite is captured (<see cref="Team"/>
        /// flips off Enemy) its own affix behaviour is suppressed, same footing <see cref="IsElite"/>'s
        /// own doc comment already establishes for the elite ring/tag. Applies identically whichever
        /// source dealt the hit — a captured ally's contact damage already funnels through this same
        /// <see cref="TakeDamage"/> call (point 2's "contact from captured allies follows the same
        /// rule"), so there is no separate path to special-case.</summary>
        private float ShieldedFrontArcMultiplier(Vector3 hitDirection)
        {
            if (!IsElite || Affix != EliteAffix.Shielded || Team != Team.Enemy || PlateHealthCurrent <= 0f) return 1f;
            return IsFrontArcHit(hitDirection) ? 0f : 1f;
        }

        /// <summary>MV-1281 point 3: how fast a Shielded elite may turn to track Max, degrees/second —
        /// the ticket's own "&lt;=180 deg/s" cap. A yaw-only <see cref="Mathf.MoveTowardsAngle"/> value,
        /// not <see cref="RotateToward"/>'s movement-coupled <c>Quaternion.RotateTowards</c> — this must
        /// turn in place while standing still mid-Telegraph/Recover, not only while walking, same idiom
        /// the Dreadnought's own turret aim (<see cref="DreadnoughtTurretTurnRateDegPerSec"/>) uses.</summary>
        private const float ShieldedFaceTurnRateDegPerSec = 60f; // MV-1358: was 180 — a third, so Max can teleport behind the plate

        /// <summary>MV-1358: yaw degrees a live Shielded elite may still turn THIS tick, from any
        /// source. Refilled to <see cref="ShieldedFaceTurnRateDegPerSec"/> x dt by
        /// <see cref="TickShieldedFacing"/>; <see cref="TickShieldedFacing"/> and
        /// <see cref="RotateToward"/> both spend it, so facing + movement turning can never sum past the cap.</summary>
        private float _shieldedYawBudget;

        private bool IsShieldedTurnCapped => IsElite && Affix == EliteAffix.Shielded && Team == Team.Enemy
            && Current != State.Lunge;

        /// <summary>MV-1281 point 3: while awake and not mid-lunge/charge (<see cref="State.Lunge"/>
        /// covers both an ordinary lunge and the Cart Charger's own ram — there is no separate "charge"
        /// state), a Shielded elite keeps its front-arc plate oriented toward Max by turning its own yaw
        /// toward him at up to <see cref="ShieldedFaceTurnRateDegPerSec"/>, so the player can't just
        /// stand still and strafe around a motionless shield. Faces <see cref="_playerTarget"/>
        /// specifically (Max) — not whatever <c>target</c> this robot happens to be engaging (a
        /// Sentinel/captured robot) — per the ticket's own "turns to face Max". Ticked regardless of
        /// <see cref="Current"/> (so it still tracks through Telegraph/Recover/Search, not just Chase),
        /// same unconditional-every-tick footing as <see cref="TickDreadnoughtTurrets"/>; its own
        /// IsElite/Affix/Team gate lives at the call site, the awake/lunge gate lives here.</summary>
        public void TickShieldedFacing(float dt)
        {
            _shieldedYawBudget = ShieldedFaceTurnRateDegPerSec * dt; // MV-1358
            if (_playerTarget == null) return;
            if (!IsAwake || Current == State.Lunge) return;

            float bearing = BearingDegrees(transform.position, _playerTarget.position);
            float from = transform.eulerAngles.y;
            float yaw = Mathf.MoveTowardsAngle(from, bearing, _shieldedYawBudget);
            _shieldedYawBudget -= Mathf.Abs(Mathf.DeltaAngle(from, yaw));
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        /// <summary>MV-1283 point 2: every <see cref="MoltenPatchInterval"/> elapsed, drops a trailing
        /// <see cref="MoltenPatch"/> if (and only if) this robot has moved at least
        /// <see cref="MoltenMinMoveDistance"/> since the last one — a robot that has stalled leaves no
        /// patch that interval, but <see cref="_moltenLastPatchPos"/> is left unmoved so the distance
        /// keeps accumulating toward the next check rather than resetting.
        ///
        /// Public (MV-1015's own "public, not reflection-driven" convention for a per-state Tick* method
        /// a test needs to drive directly) so an EditMode test can exercise the trail-dropping cadence
        /// without also pulling in <see cref="Tick"/>'s own gravity/CharacterController machinery, which
        /// a bare capsule with no floor under it cannot survive several seconds of simulated time.</summary>
        public void TickMolten(float dt)
        {
            _moltenPatchTimer += dt;
            if (_moltenPatchTimer < MoltenPatchInterval) return;
            _moltenPatchTimer -= MoltenPatchInterval;

            if (Vector3.Distance(transform.position, _moltenLastPatchPos) < MoltenMinMoveDistance) return;

            DropMoltenPatch();
            _moltenLastPatchPos = transform.position;
        }

        /// <summary>Drops a patch at this robot's current position — a fresh <see cref="MoltenPatch.Spawn"/>
        /// under the cap, or the OLDEST already-live one repositioned in place
        /// (<see cref="MoltenPatch.ResetAt"/>) once <see cref="MoltenPatchCap"/> is reached, per the
        /// ticket's own "pooled" instruction. Prunes any entry a patch's own natural 3 s expiry already
        /// destroyed (Unity's fake-null) before counting, so a self-expired patch never blocks a fresh
        /// one from spawning.</summary>
        private void DropMoltenPatch()
        {
            _moltenPatches.RemoveAll(p => p == null);

            if (_moltenPatches.Count >= MoltenPatchCap)
            {
                MoltenPatch oldest = _moltenPatches[0];
                _moltenPatches.RemoveAt(0);
                oldest.ResetAt(transform.position);
                _moltenPatches.Add(oldest);
            }
            else
            {
                _moltenPatches.Add(MoltenPatch.Spawn(transform.position));
            }
        }

        /// <summary>MV-1283 point 2's "all its patches are removed when it dies or is captured" — called
        /// from <see cref="Die"/> and <see cref="TryConvert"/>, and from <see cref="Apply"/> so a pooled
        /// instance's previous life never leaves a stray trail behind.</summary>
        private void ClearMoltenPatches()
        {
            for (int i = 0; i < _moltenPatches.Count; i++)
            {
                MoltenPatch p = _moltenPatches[i];
                if (p != null) p.Expire();
            }
            _moltenPatches.Clear();
        }

        // --- MV-1285: Linked elite pairing, shared damage, revenge heal -------------------------

        /// <summary>Point 2/4/5's per-tick bookkeeping for a live Linked elite — see
        /// <see cref="TryEstablishLink"/> (pairing, attempted once), the distance break below (point 5)
        /// and the revenge-heal countdown below (point 4, started by the partner's own
        /// <see cref="BeginLinkRevengeCountdown"/>).
        ///
        /// Public (MV-1015's own "public, not reflection-driven" convention for a per-state Tick* method
        /// a test needs to drive directly) so an EditMode test can exercise pairing and the revenge-heal
        /// countdown without also pulling in <see cref="Tick"/>'s own gravity/CharacterController
        /// machinery, same reasoning <see cref="TickMolten"/> already documents for itself.</summary>
        public void TickLinked(float dt)
        {
            if (!_linkPairingAttempted)
            {
                _linkPairingAttempted = true;
                TryEstablishLink();
            }

            if (LinkedPartner != null)
            {
                if (!LinkedPartner.IsAlive)
                    LinkedPartner = null;
                else if (Vector3.Distance(transform.position, LinkedPartner.transform.position) > LinkBreakDistance)
                    BreakLink(); // point 5: the break is permanent — nothing re-pairs them later.
            }

            if (_linkReviveTimer >= 0f)
            {
                _linkReviveTimer -= dt;
                if (_linkReviveTimer <= 0f)
                {
                    _linkReviveTimer = -1f;
                    if (IsAlive)
                    {
                        // Point 4: "heals to full max health and is no longer Linked."
                        _health = maxHealth;
                        Affix = EliteAffix.None;
                    }
                }
            }
        }

        /// <summary>Point 2: the one-time pairing search, run from <see cref="TickLinked"/> on this
        /// robot's first tick after spawn — not from <see cref="Apply"/> itself, since
        /// <see cref="AreaIndex"/> is reset to 0 there and only stamped with the real value by the
        /// spawner AFTER <c>Apply</c> returns (see <c>Apply</c>'s own doc comment), so a search at
        /// Apply-time would always come up empty. Picks the nearest live, non-elite, non-converted,
        /// elite-eligible-kind robot in this robot's own <see cref="AreaIndex"/> within
        /// <see cref="LinkSearchRadius"/> — same "_active registry walk, nearest candidate" idiom as
        /// <see cref="IsProtectedByAnyDome"/>. If pairing would push the area over its own
        /// <see cref="WorldDials.eliteMaxPerArea"/> cap, or no eligible candidate exists at all, falls
        /// back to another implemented affix (or a plain elite) via
        /// <see cref="EliteRoll.RerollExcludingLinked"/> — the ticket's own "reroll among the world's
        /// other implemented affixes; if none fit, plain elite."</summary>
        private void TryEstablishLink()
        {
            RobotEnemy best = null;
            float bestSq = LinkSearchRadius * LinkSearchRadius;
            for (int i = 0; i < _active.Count; i++)
            {
                RobotEnemy r = _active[i];
                if (r == null || r == this || !r.IsAlive || r.IsElite || r.IsConverted) continue;
                if (r.AreaIndex != AreaIndex || !EliteRoll.IsEligibleKind(r.Kind)) continue;
                float sq = (r.transform.position - transform.position).sqrMagnitude;
                if (sq > bestSq) continue;
                bestSq = sq;
                best = r;
            }

            WorldDials dials = FindFirstObjectByType<AreaAccumulationDirector>()?.ActiveWorldConfig?.dials;
            int cap = dials != null ? Mathf.Max(0, dials.EliteMaxPerAreaFor(AreaIndex)) : int.MaxValue;

            if (best != null && LiveEliteCountInArea(AreaIndex) < cap)
            {
                best.PromoteToLinkedPartner(this);
                LinkedPartner = best;
                return;
            }

            Affix = dials != null ? EliteRoll.RerollExcludingLinked(dials.eliteAffixes, Kind, dials.rangedNeverShielded, AreaIndex) : EliteAffix.None;
        }

        /// <summary>Point 2: turns an ordinary robot into this Linked elite's paired partner —
        /// "the partner's marking/HP/drop are as for any elite," i.e. the same <see cref="IsElite"/>
        /// health-multiplier treatment <see cref="Apply"/> gives a freshly-rolled elite (healed to full
        /// on promotion, same as a fresh elite spawn always starts full).</summary>
        private void PromoteToLinkedPartner(RobotEnemy initiator)
        {
            IsElite = true;
            Affix = EliteAffix.Linked;
            maxHealth *= EliteRoll.MaxHealthMultiplier;
            _health = maxHealth;
            _linkPairingAttempted = true; // never runs its own search — it's already paired.
            LinkedPartner = initiator;
        }

        /// <summary>Point 4: starts this survivor's revenge-heal countdown — called by its partner's
        /// own <see cref="Die"/> the instant the tether snaps. See <see cref="TickLinked"/> for where
        /// the countdown is actually ticked down and resolved.</summary>
        private void BeginLinkRevengeCountdown() => _linkReviveTimer = LinkReviveSeconds;

        /// <summary>Severs this robot's Linked tether, if any — both sides lose the reference, so
        /// <see cref="TakeDamage"/>'s split and <see cref="TickLinked"/>'s break/revenge logic both stop
        /// touching the other. Called from <see cref="Die"/>, <see cref="TryConvert"/>, <see cref="Apply"/>
        /// (pooled-instance hygiene) and <see cref="TickLinked"/>'s own point-5 distance break.</summary>
        private void BreakLink()
        {
            if (LinkedPartner != null && LinkedPartner.LinkedPartner == this)
                LinkedPartner.LinkedPartner = null;
            LinkedPartner = null;
        }

        [Tooltip("Speed while walking out of the factory door, as a fraction of chase speed (YT-100). " +
                 "Dropped further at YT-169 so the birth beat reads as a distinctly slower, more " +
                 "deliberate step than the chase that follows it, not almost the same pace.")]
        [SerializeField] private float emergeSpeedScale = 0.65f;

        /// <summary>How close to the spot outside the door counts as "out". Loose — the point is to
        /// be clear of the building, not to hit a coordinate.</summary>
        private const float EmergeArriveRadius = 0.35f;

        [Header("Dormant / concealed (MV-363)")]
        [Tooltip("How long the 'waking up' beat lasts between spotting Max and actually joining " +
                 "the chase — Lee, 12 Aug: give the player a beat to react, so being spotted reads " +
                 "as legible rather than instant.")]
        [SerializeField] private float alertTime = 0.45f;

        /// <summary>Longest a robot may spend getting out of the door before it gives up and fights
        /// anyway. The walk is well under a second; this only ever catches a blocked doorway.</summary>
        private const float EmergeTimeout = 1.5f;

        /// <summary>MV-998: longest a robot may spend walking to a muster point before it settles for
        /// wherever it got to. Deliberately much longer than <see cref="EmergeTimeout"/> — that budget
        /// covers the short (~2 m) doorway clearance alone; this covers the full
        /// <see cref="FactoryMouth.MusterDistance"/> (4 m) walk PAST it, which a whole factory's worth of
        /// robots mustering at once (the exact scenario this ticket exists for) can genuinely take a
        /// while to clear through mutual CharacterController jostling — correctness (never resting back
        /// inside the zone) matters far more here than speed.</summary>
        private const float MusterTimeout = 8f;

        private Vector3 _emergeTarget;

        /// <summary>MV-998: where this robot walks to, past a factory's exit zone, before it is allowed
        /// to rest — see <see cref="BeginMuster"/>/<see cref="TryMusterAwayFromExitZone"/>.</summary>
        private Vector3 _musterTarget;
        private bool _hasMusterTarget;

        /// <summary>MV-998: bounds how many times in a row <see cref="BeginDormant"/> may re-route this
        /// robot away from an exit zone before giving up and resting anyway — a pathological zone (or
        /// two overlapping ones) must never oscillate a robot forever. Reset the moment it actually
        /// lands in <see cref="State.Dormant"/>.</summary>
        private int _musterAttempts;

        /// <summary>MV-1027: true while this robot is resting exactly where Lee's own garrison data
        /// placed it (<see cref="AreaAccumulationDirector.PlacePendingGarrison"/>/<c>SeedGarrison</c>,
        /// both via <see cref="BeginDormant(bool)"/>'s <c>authoredSlot</c> argument) — authored level
        /// data is authority (<c>CC_AUTONOMY.md</c>, "Decide"), so the MV-998 exit-zone rule must never
        /// re-route it, either at placement (<see cref="BeginDormant(bool)"/>) or on
        /// <see cref="CentralWakeCheck"/>'s later safety sweep. Cleared on pool reuse
        /// (<see cref="ResetState"/>); a robot only ever earns this by being placed as authored garrison
        /// again. Never set for a robot that has walked anywhere since — <see cref="BeginMuster"/>'s own
        /// <see cref="BeginDormant()"/> call (a spawned robot finishing its walk-out, or a mustered robot
        /// settling after being routed away) always uses the zero-arg overload, so the exit-zone rule
        /// stays in force for exactly the population MV-998 was written for.</summary>
        private bool _authoredSlot;

        /// <summary>Tracks whether the current lost-sight hunt has run its course — reached the spot
        /// it is hunting, or stopped getting any closer to it. This is what "it has lost him" means
        /// now (YT-93) — not "it hasn't seen him lately", which is true of every robot the moment it
        /// is born.</summary>
        private readonly PursuitStall _pursuitStall = new PursuitStall();

        /// <summary>Seconds until a Blinker may next flank-teleport (MV-293); irrelevant, and never
        /// counted down, for every other kind.</summary>
        private float _teleportTimer;

        /// <summary>Where a Blinker is warping to — computed the instant the teleport triggers, in
        /// <see cref="TickChase"/>, then executed after the charge-up in <see cref="TickTeleport"/>.
        /// Also what a Skitter's next hop lands at (MV-1224) — <see cref="TickTeleport"/> doesn't know
        /// or care which kind set it.</summary>
        private Vector3 _teleportTarget;

        /// <summary>Which side of the line to Max a Skitter's next hop zig-zags toward (MV-1224) —
        /// flipped every hop in <see cref="TickChase"/> so the path actually alternates rather than
        /// curving to one side. Irrelevant, and never flipped, for every other kind.</summary>
        private float _skitterHopSign = 1f;

        // --- Grate Lurker cycle (MV-688) — irrelevant, and never advanced, for every other kind. ---

        /// <summary>Which beat of <see cref="LurkerCycle"/> this Lurker is actually in — every beat
        /// shares the one <see cref="State.Submerged"/> value on <see cref="Current"/>.</summary>
        private LurkerCycle.Phase _lurkerPhase = LurkerCycle.Phase.Submerged;

        /// <summary>Time already spent in <see cref="_lurkerPhase"/> — <see cref="LurkerCycle.Step"/>'s
        /// own clock.</summary>
        private float _lurkerPhaseElapsed;

        /// <summary>Landed hits this emergence — <see cref="LurkerCycle"/>'s own "up to 2 hits" early
        /// re-submerge cap.</summary>
        private int _lurkerHitsThisEmergence;

        /// <summary>Latched true the first time the universal "dormant until seen" wake check passes
        /// (the grate itself is the visible body while submerged) — never reverts, same one-way idiom
        /// as <see cref="Activate"/>.</summary>
        private bool _lurkerAwake;

        /// <summary>The grate this Lurker currently stands on/in.</summary>
        private Vector3 _grateHome;

        /// <summary>MV-831: this Lurker's own spawned <see cref="CharacterController.radius"/>, cached
        /// the first time its collision solidity is toggled — restored whenever it becomes EMERGED
        /// again, so shrinking it while concealed can never leak into the radius a fresh spawn was
        /// actually given.</summary>
        private float _lurkerSolidRadius = -1f;

        /// <summary>MV-831: while SUBMERGED/RATTLE the grate itself is this Lurker's visible body (see
        /// <see cref="SetBodyVisible"/>) but its <see cref="CharacterController"/> stayed full-sized and
        /// enabled regardless — an invisible wall Max could walk into. Shrinking the radius to near-zero
        /// rather than disabling the controller outright keeps <see cref="ApplyGravity"/>/
        /// <see cref="ApplyKnockback(float)"/>'s unconditional per-frame <c>SafeMove</c> calls working
        /// normally for every state, Lurker included.</summary>
        private const float LurkerHiddenRadius = 0.02f;

        /// <summary>Ties this Lurker's collision footprint to the same visible/concealed split
        /// <see cref="SetBodyVisible"/> already draws — solid exactly when EMERGED/SUBMERGING (a robot
        /// you can see), non-blocking exactly when SUBMERGED/RATTLE (a robot under a grate must not stop
        /// Max walking over the grate). Also disables every OTHER enabled <see cref="Collider"/> on this
        /// body while non-solid — <see cref="MaxWorlds.VFX.RobotRig.EnsureBuilt"/>'s own doc comment
        /// notes "its colliders stay" when the greybox stand-in <c>GameObject.CreatePrimitive</c> built
        /// is torn down, but that stand-in's own auto-attached Collider (a plain CapsuleCollider/
        /// BoxCollider, never destroyed, sitting right alongside the <see cref="CharacterController"/>
        /// this class actually moves with) ignores the radius shrink above entirely — a second, full-
        /// sized invisible wall of its own that survived every prior fix aimed only at <c>_cc</c>.</summary>
        private void SetLurkerCollisionSolid(bool solid)
        {
            // BeginSubmerged() (unlike OnLurkerPhaseChanged) runs at placement, before Awake() is
            // guaranteed to have resolved _cc yet (an EditMode-built garrison never runs a player loop
            // to force it) — same lazy-resolve idiom already used for _lurkerSolidRadius below.
            if (_cc == null) _cc = GetComponent<CharacterController>();
            if (_lurkerSolidRadius < 0f) _lurkerSolidRadius = _cc.radius;
            _cc.radius = solid ? _lurkerSolidRadius : LurkerHiddenRadius;

            foreach (Collider c in GetComponents<Collider>())
            {
                if (c is CharacterController) continue;
                c.enabled = solid;
            }
        }

        /// <summary>Every grate in this Lurker's own area (including its own) — <see cref="LurkerCycle.PickReappearGrate"/>
        /// picks the next one to warp to on re-submerge.</summary>
        private IReadOnlyList<Vector3> _areaGrates = Array.Empty<Vector3>();

        /// <summary>Every renderer under this robot's body — cached the first time a Lurker needs to
        /// hide/show itself (MV-688: invisible while SUBMERGED/RATTLE, visible while EMERGED/SUBMERGING).
        /// Unused, and never populated, for every other kind.</summary>
        private Renderer[] _bodyRenderers;

        /// <summary>What this robot knows about where Max is — which, since YT-83, is no longer the
        /// same thing as where he is. Read-only outside; the state machine drives it.</summary>
        public Perception Sight => _sight;
        private readonly Perception _sight = new Perception();
        private float _preferSign = 1f;

        // --- IHealthReadout (YT-111): what the floating bar over this robot reads. ---
        public float HealthNormalized => maxHealth > 0f ? Mathf.Clamp01(_health / maxHealth) : 0f;
        public float HealthCurrent => _health;

        /// <summary>MV-1457: remaining HP of a Shielded elite's breakable front plate (0 = none/broken).</summary>
        public float PlateHealthCurrent { get; private set; }
        // MV-701: reads the archetype's own DisplayName (stamped by Apply) rather than switching on
        // Kind directly — a world's enemyOverrides can rename a kind (Scrap Rat) without this needing
        // its own second copy of the name table to keep in step.
        public string ReadoutName => DisplayName;

        /// <summary>This robot's full HP, unscaled by current damage — what Water Balloon's
        /// percentage splash (WV-231, spec §9 <c>waterBalloonDamagePct</c>) is a fraction of.
        /// Deliberately not part of <see cref="IHealthReadout"/>: that interface is a UI readout and
        /// says nothing about max on purpose (see its own doc comment); this is a combat number a
        /// weapon actually needs.</summary>
        public float MaxHealth => maxHealth;

        /// <summary>Seconds left on a Water Balloon halt (WV-231) — 0 when not halted.</summary>
        private float _haltTimer;

        /// <summary>True while frozen by a halt — the state machine and its timer are paused, but
        /// knockback and gravity still apply (a halted robot can still be shoved or fall).</summary>
        public bool IsHalted => _haltTimer > 0f;

        // --- IHaltable (WV-231) ---
        public void ApplyHalt(float seconds)
        {
            if (Current == State.Dead) return;
            _haltTimer = Mathf.Max(_haltTimer, seconds);
        }

        /// <summary>Seconds left on a Shock stun (MV-708, the LPPE's World 2 special) — a separate
        /// clock from <see cref="_haltTimer"/> so the two freezes (Water Balloon's halt vs. Shock)
        /// are visually distinguishable, even though both gate the same freeze branch in
        /// <see cref="Update"/>.</summary>
        private float _stunTimer;

        /// <summary>True while frozen by Shock — movement, attack timers and (for a Blinker) the
        /// teleport cooldown are all held, the same "true freeze" <see cref="IsHalted"/> already gives
        /// Water Balloon (see <see cref="Update"/>'s combined freeze branch).</summary>
        public bool IsStunned => _stunTimer > 0f;

        /// <summary>How long is left on the current Shock stun, 0 when not stunned — the resolved
        /// value <c>PulseLaserTests</c> asserts against (MV-708 AC1), never an authored constant.</summary>
        public float StunTimeRemaining => _stunTimer;

        /// <summary>The damage-taken multiplier <see cref="Stun"/> was last called with (MV-707) — 1
        /// for every ordinary Shock stun (MV-708 never asked for one), and the Cart Charger's own 1.5
        /// while it's reeling from a wall/cover ram. Only read while <see cref="IsStunned"/> is true
        /// (<see cref="DamageTakenMultiplier"/> gates on that), so a stale value left over from a
        /// stun that already expired is never applied to a later hit.</summary>
        private float _stunDamageMultiplier = 1f;

        /// <summary>Seconds left on the Pipe Turret's CORRODED status (MV-691) — 0 when not corroded.
        /// A robot can be corroded the same as Max ("Max (and robots)" per the ticket): a puddle
        /// doesn't care whose feet are standing in it.</summary>
        private float _corrodedTimer;

        /// <summary>Whether this robot is currently CORRODED.</summary>
        public bool IsCorroded => CorrodedStatus.IsActive(_corrodedTimer);

        /// <summary>Seconds left on the CORRODED status, 0 when inactive — the resolved value a test
        /// reads, never an authored constant.</summary>
        public float CorrodedTimeRemaining => _corrodedTimer;

        /// <summary>What <see cref="TakeDamage"/> actually multiplies an incoming hit by right now —
        /// CORRODED's multiplier, or the current stun's own (MV-707: the Cart Charger's 1.5 while
        /// reeling from a wall ram), whichever is larger. The two are independent sources, so a robot
        /// that happens to be both takes the worse of the two rather than stacking them.</summary>
        public float DamageTakenMultiplier => Mathf.Max(
            CorrodedStatus.MultiplierFor(_corrodedTimer),
            IsStunned ? _stunDamageMultiplier : 1f);

        /// <summary>Marks this robot CORRODED for a fresh <see cref="CorrodedStatus.Duration"/>
        /// (MV-691) — called every tick a <see cref="CorrosionPuddle"/> finds it standing inside.
        /// Refreshes rather than stacks, same convention as <see cref="ApplyHalt"/>/<see cref="Stun"/>.</summary>
        public void ApplyCorroded()
        {
            if (Current == State.Dead) return;
            _corrodedTimer = CorrodedStatus.Refresh();
        }

        /// <summary>Shock's tell (spec: "yellow zigzag flash") — greybox placeholder is a colour flash,
        /// the same idiom every other tell in this class already uses (<see cref="idleTell"/>,
        /// <see cref="windupTell"/>, the white hit-flash in <see cref="TakeDamage"/>).</summary>
        private static readonly Color ShockTell = new Color(1f, 0.86f, 0.1f);

        /// <summary>Freeze this robot for <paramref name="seconds"/> (MV-708's Shock) — extends rather
        /// than resets an existing stun, same "never shortens" convention as <see cref="ApplyHalt"/>.
        /// A dead robot ignores it. Bosses are immune by construction: <see cref="MaxWorlds.Weapons.SeekerPulse"/>
        /// only ever locks onto a <see cref="RobotEnemy"/>, which a boss (e.g. <c>BigBermudaBoss</c>) is
        /// never — no boss-specific check needed here. <paramref name="damageTakenMultiplier"/> defaults
        /// to 1 (Shock's own behaviour, unchanged) — the Cart Charger's wall-ram stun (MV-707) is the
        /// one caller that passes 1.5.</summary>
        public void Stun(float seconds, float damageTakenMultiplier = 1f)
        {
            if (Current == State.Dead) return;
            _stunTimer = Mathf.Max(_stunTimer, seconds);
            _stunDamageMultiplier = damageTakenMultiplier;
            SetTell(ShockTell);
            ShockZigzagVfx.Show(transform, _stunTimer);   // MV-702: the "yellow zigzag flash" the spec names
        }

        /// <summary>MV-1604: set by <see cref="StunZeroPoint"/>, cleared the moment the stun runs out - the
        /// flag the ZERO POINT VFX ticket (Z2) reads to give this stun its own "fried" look.</summary>
        private bool _zeroPointLook;

        /// <summary>MV-1604: true while the current stun came from ZERO POINT.</summary>
        public bool IsZeroPointStunned => _zeroPointLook && _stunTimer > 0f;

        /// <summary>MV-1604: ZERO POINT's stun - <see cref="Stun"/> (extend, never shorten) plus the
        /// <see cref="IsZeroPointStunned"/> flag.</summary>
        public void StunZeroPoint(float seconds)
        {
            if (Current == State.Dead) return;
            Stun(seconds);
            _zeroPointLook = true;
            // MV-1605: the orange "fried" look - EMP's blue look recoloured, plus smoke.
            _friedSparkTimer = UnityEngine.Random.Range(0.4f, 0.8f);
            _friedSmokeTimer = UnityEngine.Random.Range(0.1f, 0.5f);
            MaxWorlds.Weapons.ZeroPointFry.Spark(transform.position + Vector3.up * 0.8f);
            ShockZigzagVfx.Show(transform, _stunTimer, MaxWorlds.Weapons.ZeroPointLook.Orange);
        }

        private float _friedSparkTimer, _friedSmokeTimer;
        private const float FriedFlickerSeconds = 12f;   // lights flicker orange/dark the whole stun

        /// <summary>MV-1605: true while this robot shows ZERO POINT's fried look (orange flicker, sparks, smoke).</summary>
        public bool IsFriedLookActive => IsZeroPointStunned;

        private void TickFriedLook(float dt)
        {
            if (!IsZeroPointStunned) return;
            bool on = Mathf.FloorToInt(Time.time * FriedFlickerSeconds) % 2 == 0;
            SetTell(on ? MaxWorlds.Weapons.ZeroPointLook.Orange : idleTell * 0.15f);
            _friedSparkTimer -= dt;
            if (_friedSparkTimer <= 0f)
            {
                _friedSparkTimer = UnityEngine.Random.Range(0.4f, 0.8f);
                MaxWorlds.Weapons.ZeroPointFry.Spark(transform.position + Vector3.up * 0.8f);
            }
            _friedSmokeTimer -= dt;
            if (_friedSmokeTimer <= 0f)
            {
                _friedSmokeTimer = UnityEngine.Random.Range(0.5f, 1f);   // 1-2 puffs a second
                MaxWorlds.Weapons.ZeroPointFry.Smoke(transform.position + Vector3.up * 1.0f);
            }
        }

        /// <summary>MV-1511: true while this stun came from the EMP PULSE booster - lights dimmed to 20 %,
        /// blue sparks, blue zigzag, flickering back on in the last <see cref="EmpFlickerSeconds"/>.</summary>
        private bool _empLook;
        private float _empSparkTimer;
        private const float EmpDimFraction = 0.2f;
        private const float EmpFlickerSeconds = 3f;   // MV-1664: well inside the 10 s window

        /// <summary>True while the current stun is an EMP stun (MV-1511).</summary>
        public bool IsEmpStunned => _empLook && _stunTimer > 0f;

        /// <summary>MV-1511: the EMP PULSE booster's stun - <see cref="Stun"/> plus the blue powered-down look.</summary>
        public void StunEmp(float seconds)
        {
            if (Current == State.Dead) return;
            Stun(seconds);
            _empLook = true;
            _empSparkTimer = UnityEngine.Random.Range(0.5f, 1f);
            MaxWorlds.Pickups.EmpPulse.Spark(transform.position + Vector3.up * 0.8f);   // crackle the instant the ring lands
            ShockZigzagVfx.Show(transform, _stunTimer, MaxWorlds.Pickups.BoosterState.ColorOf(MaxWorlds.Pickups.BoosterKind.EmpPulse));
            TickEmpLook(0f);
        }

        private void TickEmpLook(float dt)
        {
            if (!_empLook) return;
            if (_stunTimer <= 0f)
            {
                _empLook = false;
                SetTell(idleTell);
                return;
            }
            bool flickerOn = _stunTimer <= EmpFlickerSeconds && Mathf.FloorToInt(Time.time * 12f) % 2 == 0;
            SetTell(flickerOn ? idleTell : idleTell * EmpDimFraction);
            _empSparkTimer -= dt;
            if (_empSparkTimer <= 0f)
            {
                _empSparkTimer = UnityEngine.Random.Range(0.5f, 1f);
                MaxWorlds.Pickups.EmpPulse.Spark(transform.position + Vector3.up * 0.8f);
            }
        }

        private void Awake()
        {
            _all.Add(this);
            _cc = GetComponent<CharacterController>();
            _mpb = new MaterialPropertyBlock();
            _preferSign = ObstacleSteering.PreferSignFor(Uid);
            ResetState();

            // A child of the body, so it deactivates and comes back with a POOLED robot instead of
            // needing to be reattached on reuse. The bar re-derives its own metre space every frame,
            // so it does not care that Apply() stamps this body's scale on after Awake has run.
            //
            // MV-788: was alwaysShow (YT-122) — every robot carried its bar from the moment it spawned.
            // That read fine on World 1's bright grass but on World 2's floor a bright-green full-health
            // pill on every untouched unit was the brightest thing in the room ("what are the neon green
            // shapes", Lee). A robot's bar now earns its visibility (WorldHealthBar.Refresh's own
            // damage/target trigger) instead of always carrying one — Max's own bar and an AreaGate's
            // stay alwaysShow, both being navigational.
            //
            // MV-473's de-clutter pass (WorldHealthBarDeclutter) is what keeps a pile of currently-
            // showing bars from stacking illegibly — see that class's own doc comment.
            _bar = WorldHealthBar.Attach(gameObject, this, BarHeightFor(EnemyArchetype.Rusher), BarWidth,
                                         groupable: true);
        }

        private WorldHealthBar _bar;

        /// <summary>MV-1380: this robot's own nameplate/bar (Tier 2 test read).</summary>
        public WorldHealthBar HealthBar => _bar;

        /// <summary>Metres above a robot's origin its bar floats — per archetype (MV-473), since a flat
        /// 1.15 m cleared a Rusher's 1.4 m collider with room to spare but barely cleared a Brute's
        /// 1.9 m one. <see cref="HeadClearance"/> is the same world-space margin for every kind; the
        /// actual on-screen daylight above that also depends on <see cref="WorldHealthBar"/>'s
        /// camera-space <c>ScreenClearance</c>, which is pitch-tuned once, shared by every bar in the
        /// game rather than duplicated per call site.</summary>
        private static float BarHeightFor(in EnemyArchetype a) => a.ColliderHeight * 0.5f + HeadClearance;
        private const float HeadClearance = 0.35f;
        private const float BarWidth = 1.5f;   // YT-136: wider so a flat, short bar still reads at 23 m zoom

        private void OnEnable()
        {
            _active.Add(this);
            _all.Add(this);
            // MV-966: SetParked(false) stamps this so a park/unpark round-trip comes back exactly as
            // it left — health, position, Dormant/Submerged sub-state, garrison slot — instead of
            // ResetState() (built for POOLED reuse, a genuinely fresh life) stomping all of that back
            // to a full-health Chase the moment AreaAccumulationDirector.ParkByReach brings this robot
            // back into reach.
            if (_skipResetOnNextEnable) { _skipResetOnNextEnable = false; return; }
            ResetState(); // reset for pooling reuse
        }

        private BlinkerLandingWarning _landingWarning;   // MV-1542

        /// <summary>MV-1542: the landing-warning object while a Blinker is winding up a teleport; null otherwise.</summary>
        public BlinkerLandingWarning LandingWarning => _landingWarning != null && _landingWarning.Visible ? _landingWarning : null;

        private void ReleaseLandingWarning()
        {
            if (_landingWarning == null) return;
            BlinkerLandingWarning.Release(_landingWarning);
            _landingWarning = null;
        }

        /// <summary>MV-1542: the warning shows exactly while a live, un-captured, un-held Blinker is in its
        /// teleport wind-up (stun/halt freeze the wind-up timer, so they hide it until it resumes).</summary>
        private void SyncLandingWarning()
        {
            if (Kind != EnemyKind.Blinker && _landingWarning == null) return;
            bool want = Kind == EnemyKind.Blinker && Current == State.Teleport && IsAlive
                && Team == Team.Enemy && !_trapHeld && _haltTimer <= 0f && _stunTimer <= 0f;
            if (!want) { ReleaseLandingWarning(); return; }
            _landingWarning ??= BlinkerLandingWarning.Acquire();
            _landingWarning.Show(_teleportTarget, _stateTimer, telegraphTime);
        }

        private void OnDisable()
        {
            ReleaseLandingWarning();
            _active.Remove(this);
            _separationGrid.Remove(Uid);   // MV-611: else a dead/pooled robot stays a phantom neighbour forever
        }

        /// <summary>MV-981: this robot is pooled/parked for the lifetime of a loaded map (see
        /// <see cref="MapStaticBatchRoot"/>'s own "never pruned" doc on <c>_gatedActors</c>) rather than
        /// destroyed, but scene teardown/reload still runs Unity's own <c>OnDestroy</c> — unregistering
        /// here means a stale entry can never outlive this robot the way a <c>CorrosionPuddle</c>'s did
        /// (MV-981's root cause), regardless of what eventually destroys it.</summary>
        private void OnDestroy()
        {
            _all.Remove(this);
            MapStaticBatchRoot.Active?.UnregisterGatedActor(this);
        }

        private bool _skipResetOnNextEnable;

        /// <summary>MV-966, Change 1: takes this robot off the field, or brings it back, without
        /// touching anything it's carrying — the one thing plain <c>gameObject.SetActive</c> almost
        /// gives for free except for <see cref="OnEnable"/>'s own <see cref="ResetState"/> call, which
        /// would otherwise stomp a live robot's health/position/sub-state back to a fresh full-health
        /// Chase the instant it's brought back into reach. Guarded both ways so a redundant call
        /// (already parked / already active) never toggles <c>SetActive</c> for no reason. Called only
        /// by <see cref="AreaAccumulationDirector"/> on a robot it has already confirmed is
        /// <see cref="IsAlive"/> and <see cref="IsResting"/> — an awake, chasing robot is never parked
        /// regardless of area.</summary>
        public void SetParked(bool parked)
        {
            if (parked)
            {
                if (!gameObject.activeSelf) return;
                gameObject.SetActive(false);
            }
            else
            {
                if (gameObject.activeSelf) return;
                _skipResetOnNextEnable = true;
                gameObject.SetActive(true);
            }
        }

        private bool _cutsceneFrozen;

        /// <summary>MV-1081: holds this robot motionless and untouchable for a scripted cutscene
        /// (<see cref="MaxWorlds.Intro.WorldJoinSequence"/>'s arrival/exit walk,
        /// <see cref="MaxWorlds.VFX.WorldFinaleGate"/>'s weapon/exit beat) WITHOUT disabling the
        /// component — the thing every cutscene used to do instead, which fired <see cref="OnEnable"/>'s
        /// own <see cref="ResetState"/> on restore and stomped every robot's state/health/Submerged
        /// body-visibility/IsConverted back to a fresh full-health Chase the moment gameplay resumed
        /// (root cause: a Dormant garrison waking and an invisible, unkillable Submerged Lurker chasing
        /// Max through the World 2 arrival walk). Frozen, <see cref="Tick"/> and <see cref="TakeDamage"/>
        /// both no-op, so nothing it was carrying — state, health, body visibility, collision solidity,
        /// garrison slot, IsConverted, attack token, area index — ever touches <see cref="ResetState"/>;
        /// on unfreeze it is exactly as it was the instant freeze lifted.</summary>
        public void SetCutsceneFrozen(bool frozen) => _cutsceneFrozen = frozen;

        /// <summary>Reset to a fresh, alive Chase state. Called from Awake/OnEnable and
        /// directly by tests (which don't get Unity lifecycle callbacks).</summary>
        public void ResetState()
        {
            _health = maxHealth;
            Current = State.Chase;
            _stateTimer = 0f;
            _walkOutActive = false; // MV-1366
            _wallLatch.Reset();      // a pooled robot doesn't inherit the last one's wall
            _zoneHysteresis.Reset();  // ...nor its idea of which room it was routing from
            _pursuitStall.NoteSightHeld(); // ...nor its idea of how well the last one was doing
            _routeDwell.Reset();       // ...nor its committed route decision (MV-477)
            _zoneRouteBudget.Reset();  // ...nor its cached in-room ZoneRouteGrid step (MV-611)
            _routeEpoch = EnemyNavigation.RouteEpoch;
            _knockback = Vector3.zero;
            _hitHoldTimer = 0f;   // MV-1480
            _haltTimer = 0f;
            _stunTimer = 0f;
            _stunDamageMultiplier = 1f;
            _empLook = false;
            _zeroPointLook = false;   // MV-1605
            _corrodedTimer = 0f;
            // Full cooldown, not zero: a freshly spawned Blinker gets the same beat as everything
            // else before its first attack, rather than an instant blink the moment it's born.
            _teleportTimer = teleportCooldown;
            // MV-1224: a pooled Skitter starts its zig-zag fresh, not mid-alternation from its last life.
            _skitterHopSign = 1f;
            // Same convention (MV-428): a fresh Bruiser/Heavy/Brute doesn't get a free hit the
            // instant it touches Max.
            _contactCooldownTimer = EffectiveContactCooldown;
            // A pooled robot must never hand back a token it doesn't hold — Die()/Despawn() already
            // released whatever this body was carrying in its last life before it got here.
            _holdsAttackToken = false;
            // A pooled robot must never inherit the last life's ram cooldown (MV-586) — its first
            // contact with a fresh bubble this life should cost it immediately.
            _forceFieldRamCooldownTimer = 0f;
            // MV-706: a pooled robot must not carry the last life's lure tag or hatch target forward —
            // the common case (never lured) is the correct default until a Replicator calls SeekReplicator/
            // TagNoReplicate again this life. Permanent boss-volley tagging is NOT cleared here — Apply()
            // (called right after a boss's TakeAdd) re-tags it anyway, but a plain pooled reuse through
            // EnemySpawner must never un-permanent a tag it never re-applies.
            _noReplicate = false;
            _noReplicateTimer = 0f;
            NoDrops = false; // MV-1396: a fresh life; the relay re-tags after spawn
            _bar?.SetReplicatorMarker(false);
            // MV-775: a pooled robot must not carry the last life's "being drawn into a hatch" latch
            // forward — SeekReplicator/BeginReplicatorIntake re-stamp it fresh each time a Replicator
            // actually captures this body.
            IsBeingDrawnIn = false;
            // MV-820: a pooled robot must not carry the last life's mid-attack hand-off forward either.
            _hasPendingReplicatorSeek = false;
            // MV-688: a pooled Lurker must not carry the last life's cycle progress/wake latch forward —
            // BeginSubmerged() (called right after this by whoever placed it) re-stamps these anyway, but
            // a plain pooled reuse that skips BeginDormant/BeginSubmerged must never inherit them either.
            _lurkerPhase = LurkerCycle.Phase.Submerged;
            _lurkerPhaseElapsed = LurkerCycle.CooldownDuration;
            _lurkerHitsThisEmergence = 0;
            _lurkerAwake = false;
            // MV-716: a pooled robot must not carry the last life's Splicer role, mid-channel state, or
            // conversion forward — CancelSpliceChannel releases the world-wide lock first (a no-op if not
            // channeling), and a converted robot's slot is freed rather than left stuck occupied.
            CancelSpliceChannel();
            IsSplicer = false;
            if (IsConverted) _converted.Remove(this);
            IsConverted = false;
            // MV-1035: a pooled robot must not carry the last life's TRAP hold/conversion state or ally
            // body-colour override forward.
            _trapHeld = false;
            _trapConverting = false;
            if (_skin == null) _skin = GetComponent<CharacterSkin>();
            _skin?.SetAllyOverrideColor(null);
            _team = Team.Enemy;
            // MV-980: a pooled robot must not carry the last life's disabled CharacterController
            // forward — one that died mid-Dormant (BeginDormant disables it; only Activate re-enables)
            // would otherwise spawn back in unable to move at all. ResetState always lands in the awake
            // State.Chase, so unconditionally re-enabling here is always correct.
            if (_cc == null) _cc = GetComponent<CharacterController>();
            // MV-1021: ResetState runs from OnEnable — every caller that reactivates a pooled/fresh
            // RobotEnemy (EnemySpawner.SpawnKind, BigBermudaBoss/SludgequeenBoss's own add activation)
            // lands here, so this is the single choke point where the native PhysX controller actually
            // gets (re)created for all of them. Guarded centrally rather than trusting every caller to
            // have validated first — a caller's own pre-check (see EnemySpawner.SpawnKind) still gives a
            // cleaner refusal (never goes active at all); this is the backstop for the rest.
            if (_cc != null)
            {
                if (CharacterControllerSafety.CanCreate(transform, _cc, out string resetReason))
                {
                    _cc.enabled = true;
                }
                else
                {
                    CharacterControllerSafety.LogRefusal("RobotEnemy.ResetState", gameObject.name,
                        resetReason, transform.position, transform.lossyScale);
                }
            }
            // MV-952: a pooled robot must not carry the last life's fall-recovery memory forward — this
            // life's own spawn position (already stamped onto transform.position by EnemySpawner before
            // SetActive) is the only "last grounded" point that means anything to it.
            _fallRecovery = new FallRecoveryState(transform.position);
            _areaNetTimer = 0f;       // MV-1494
            _areaNetLogged = false;
            // MV-998: a pooled robot must not carry the last life's muster-in-progress state forward —
            // BeginEmergence/BeginDormant re-stamp _musterTarget/_hasMusterTarget fresh whenever they
            // actually matter, but _musterAttempts otherwise keeps counting toward a life that's over.
            _hasMusterTarget = false;
            _musterAttempts = 0;
            // MV-1027: a pooled robot must not carry the last life's authored-slot exemption forward —
            // BeginDormant(authoredSlot:) re-stamps it fresh only when garrison placement actually calls
            // it again; a plain respawn/ambient reuse must go through the ordinary MV-998 check.
            _authoredSlot = false;
            AcquireTarget();
            SetTell(idleTell);
        }

        private void AcquireTarget()
        {
            if (target == null)
            {
                var p = GameObject.FindGameObjectWithTag("Player");
                if (p != null) target = p.transform;
            }
            _playerTarget = target;
            _engagedSentinel = null;
            _engagedCapturedRobot = null;
            _targetDamageable = target != null ? target.GetComponent<IDamageable>() : null;

            // A robot is dispatched toward the fight, not born knowing where it is. Without a seed
            // it has never seen anything, has nowhere to go, and stands in the factory mouth — which
            // is precisely what happens now that the hutch it just walked out of blocks its view.
            if (target != null) _sight.Spawn(target.position);
        }

        /// <summary>Re-decide whether to chase Max, the nearest Sentinel, or the nearest captured
        /// robot (MV-362, extended MV-1092: "if my robots are closer than I am then enemies should
        /// attack them instead of me" — Lee, 2026-10-06) — proximity-based only ("must NOT always
        /// prefer a Sentinel/captured robot over Max"), checked once per Chase tick, never
        /// mid-Telegraph/Lunge (same "no info through the wind-up" rule the state machine already
        /// locks everything else against). MV-1105: Blinker used to be excluded outright here on the
        /// theory that "its answer to an obstacle is to blink past it, not to fight it" — but that
        /// conflated two different questions. <see cref="UsesGridRoute"/>-style obstacle ROUTING is a
        /// separate concern (Blinker still answers a wall by teleporting past it, unchanged); this
        /// method only decides WHO to fight, and the ticket's own scope names Blinker
        /// as one of the twelve kinds that must be able to engage and damage a Sentinel exactly like
        /// every other kind, ranged ones included (shooting/lunging from their existing standoff band
        /// or teleport-flank exactly as they would Max).
        ///
        /// One shared engage test (<see cref="SentinelTargeting.ShouldEngageSentinel"/>) decides
        /// against whichever of the two non-Max candidates is actually nearer — a Sentinel never loses
        /// to a farther captured robot, and vice versa — rather than running two separate rules.</summary>
        private void RetargetIfNeeded()
        {
            // MV-1015: a converted robot fights the rest of the swarm, not Max or a Sentinel — its
            // own retarget pass runs instead of the Max/Sentinel/captured-robot dance below, and runs
            // even with no Max in the world (a converted robot can still find another robot to fight).
            if (IsConverted)
            {
                RetargetToNearestEnemyRobot();
                return;
            }

            if (_playerTarget == null) return;

            // Whatever this robot was engaging died since the last tick — fall back to Max before
            // re-evaluating, so a dead Transform is never read below.
            if ((_engagedSentinel != null && !_engagedSentinel.IsAlive) ||
                (_engagedCapturedRobot != null && !_engagedCapturedRobot.IsAlive))
            {
                _engagedSentinel = null;
                _engagedCapturedRobot = null;
                RetargetTo(_playerTarget, _playerTarget.GetComponent<IDamageable>());
            }

            // MV-944: a candidate on the other combat level is never valid — this robot must fall
            // through to Max exactly as if it didn't exist (still gated same-level itself at the
            // actual fire/contact sites below, since Max can also be off-level).
            MapData map = EnemyNavigation.Map;
            float distToPlayer = Vector3.Distance(transform.position, _playerTarget.position);

            Sentinel nearestSentinel = SentinelTargeting.Nearest(transform.position);
            if (nearestSentinel != null &&
                !CombatLevel.SameLevel(map, transform.position, nearestSentinel.transform.position))
                nearestSentinel = null;
            float distToSentinel = nearestSentinel != null
                ? Vector3.Distance(transform.position, nearestSentinel.transform.position)
                : float.MaxValue;

            RobotEnemy nearestCaptured = NearestCapturedRobot(map);
            float distToCaptured = nearestCaptured != null
                ? Vector3.Distance(transform.position, nearestCaptured.transform.position)
                : float.MaxValue;

            // Whichever of the two is actually closer is the one candidate run against Max below.
            bool preferSentinel = distToSentinel <= distToCaptured;
            float distToCandidate = preferSentinel ? distToSentinel : distToCaptured;
            bool haveCandidate = preferSentinel ? nearestSentinel != null : nearestCaptured != null;

            bool engageCandidate = haveCandidate &&
                SentinelTargeting.ShouldEngageSentinel(distToPlayer, distToCandidate, SentinelTargeting.AggroRadius);

            Sentinel engageSentinelNow = engageCandidate && preferSentinel ? nearestSentinel : null;
            RobotEnemy engageCapturedNow = engageCandidate && !preferSentinel ? nearestCaptured : null;

            if (engageSentinelNow != null && engageSentinelNow != _engagedSentinel)
            {
                _engagedSentinel = engageSentinelNow;
                _engagedCapturedRobot = null;
                RetargetTo(engageSentinelNow.transform, engageSentinelNow);
            }
            else if (engageCapturedNow != null && engageCapturedNow != _engagedCapturedRobot)
            {
                _engagedCapturedRobot = engageCapturedNow;
                _engagedSentinel = null;
                RetargetTo(engageCapturedNow.transform, engageCapturedNow);
            }
            else if (!engageCandidate && (_engagedSentinel != null || _engagedCapturedRobot != null))
            {
                _engagedSentinel = null;
                _engagedCapturedRobot = null;
                RetargetTo(_playerTarget, _playerTarget.GetComponent<IDamageable>());
            }
        }

        /// <summary>MV-1092: the nearest live captured (<see cref="Core.Team.Player"/>) robot
        /// (<see cref="Converted"/>) sharing this robot's own combat level — the other half of the
        /// engage candidate <see cref="RetargetIfNeeded"/> weighs against a Sentinel, picked the same
        /// "closer wins" way <see cref="SentinelTargeting.Nearest"/> already picks a Sentinel. No
        /// line-of-sight gate, matching <see cref="SentinelTargeting.Nearest"/>'s own same-level-only
        /// rule — a captured robot is exactly as "known about" as a Sentinel, never more cautiously.</summary>
        private RobotEnemy NearestCapturedRobot(MapData map)
        {
            RobotEnemy best = null;
            float bestSq = float.MaxValue;
            IReadOnlyList<RobotEnemy> converted = Converted;
            for (int i = 0; i < converted.Count; i++)
            {
                RobotEnemy robot = converted[i];
                if (robot == null || robot == this || !robot.IsAlive) continue;
                if (!CombatLevel.SameLevel(map, transform.position, robot.transform.position)) continue;

                float d = (robot.transform.position - transform.position).sqrMagnitude;
                if (d < bestSq) { bestSq = d; best = robot; }
            }
            return best;
        }

        /// <summary>Point <see cref="target"/>/<see cref="_targetDamageable"/> at a new goal and give
        /// it fresh sight memory (MV-362) — every state below reads only these two fields, so
        /// switching them is the whole retarget.</summary>
        private void RetargetTo(Transform newTarget, IDamageable newDamageable)
        {
            target = newTarget;
            _targetDamageable = newDamageable;
            if (target != null) _sight.Spawn(target.position);
        }

        /// <summary>MV-1015 Change 2: a converted robot's own retarget pass, run by
        /// <see cref="RetargetIfNeeded"/> instead of the ordinary Max/Sentinel dance — the nearest
        /// living, enemy-team robot (<see cref="Team"/> != <see cref="Core.Team.Player"/>, which also
        /// excludes every OTHER currently-converted robot) in range
        /// (<see cref="SentinelTargeting.AggroRadius"/> — the same "how far a robot treats as a live
        /// threat" radius <see cref="RetargetIfNeeded"/> already reuses for Sentinel engagement) and in
        /// sight (<see cref="LineOfSight.Between"/>, the same check <see cref="TickBody"/> already runs
        /// every frame), on the same combat level. Falls back to following Max for movement only when
        /// no enemy robot qualifies — <see cref="TakeDamage"/>'s own friendly-fire gate (this robot's
        /// <see cref="Team"/> is <see cref="Core.Team.Player"/> while converted), not this method, is
        /// what keeps its hits off Max and every Sentinel even while <see cref="target"/> points at
        /// Max.</summary>
        private void RetargetToNearestEnemyRobot()
        {
            MapData map = EnemyNavigation.Map;
            RobotEnemy best = null;
            float bestSq = float.MaxValue;
            var active = Active;
            for (int i = 0; i < active.Count; i++)
            {
                RobotEnemy other = active[i];
                if (other == null || other == this || !other.IsAlive || other.Team != Team.Enemy) continue;
                if (!CombatLevel.SameLevel(map, transform.position, other.transform.position)) continue;
                if (!LineOfSight.Between(transform, other.transform)) continue;

                float d = (other.transform.position - transform.position).sqrMagnitude;
                if (d > SentinelTargeting.AggroRadius * SentinelTargeting.AggroRadius) continue;
                if (d < bestSq) { bestSq = d; best = other; }
            }

            if (best != null)
            {
                if (target != best.transform) RetargetTo(best.transform, best);
            }
            else if (_playerTarget != null && target != _playerTarget)
            {
                RetargetTo(_playerTarget, _playerTarget.GetComponent<IDamageable>());
            }
        }

        private void Update()
        {
            // MV-881: awake here matches PopulationReadout.BuildLine's own definition (not Dormant AND
            // alive) — same threshold used to count "awake" on the population line, so FrameCost's
            // "robot X.X (awake N)" reads against the same N a QA session already recognises.
            FrameCost.Begin(FrameCost.Bucket.Robot, IsAlive && !IsDormant);
            Tick(Time.deltaTime);
            FrameCost.End(FrameCost.Bucket.Robot);
        }

        /// <summary>The per-frame body, split out from <see cref="Update"/> (MV-870) so an EditMode
        /// test can drive an exact, controlled sequence of ticks — the same seam every per-state
        /// Tick* method below already has.
        ///
        /// MV-966: used to throttle a Dormant-and-well-behind robot's WHOLE tick to 4 Hz here
        /// (MV-870's own accumulator/stagger dance) rather than skip it outright, because the old
        /// index-based <see cref="IsWellBehindPlayer"/> test couldn't be trusted to mean "off the field
        /// for good" — World 2's downward-numbered deck route (15→12→11→10) never even read as
        /// "behind" in the first place (this ticket's own root cause). <see cref="AreaAccumulationDirector.ParkByReach"/>
        /// now parks (deactivates) any Dormant/Submerged robot outside Max's reach on every zone
        /// crossing, which means Unity simply never calls this method for it at all — a stronger
        /// guarantee than any per-frame throttle, so the throttle itself is gone.
        ///
        /// MV-1015: public (was private, reflection-driven by convention) so an EditMode test can
        /// drive the real per-frame path a converted robot actually runs — no private call, no
        /// reflection — instead of hand-picking which private Tick* method to invoke.</summary>
        public void Tick(float dt)
        {
            SyncLandingWarning();   // MV-1542: before any early return, so a held/frozen/dead Blinker drops its ring
            if (Current == State.Dead) return;
            TickHitHold(dt);   // MV-1480

            // MV-1081: a cutscene holds this robot frozen — no tick at all, state and timers exactly
            // as they were, regardless of what state it's frozen in (Dormant, Submerged, Chase...).
            if (_cutsceneFrozen) return;

            // MV-980: a Dormant robot costs NOTHING per frame until it wakes — no gravity/SafeMove, no
            // LineOfSight, no fall-recovery tick, no separation-grid write, nothing TickBody below does.
            // Guarded here (not just in Update()) so ANY caller — the real Update() loop or a test
            // driving Tick directly — gets the same guarantee. DormantWakeScheduler is the only place a
            // Dormant robot's wake test still runs, on its own central, bounded (<=10 Hz) pass, via
            // CentralWakeCheck — MV-936's own per-instance round-robin throttle is retired below (it
            // bounded only the wake CHECK; everything else in TickBody still ran every frame for it).
            if (Current == State.Dormant) return;

            // MV-1035: frozen while a TRAP holds (or is converting) this robot — RobotTrap drives its
            // transform and body colour directly. Nothing below (state machine, sight, splice channel,
            // contact damage, knockback decay) may run against a body that cannot move or be targeted.
            if (_trapHeld) return;

            // MV-940: diagnostic-only breakdown nested inside the outer Bucket.Robot charge Update()
            // already wraps this whole call in (see RobotSubPhase's own doc comment). MV-980:
            // RobotSubPhase.Dormant never gets charged any more — Tick() above already returned for a
            // Dormant robot, so everything that reaches here is awake by construction; the FrameCost
            // report's own "dormant" bucket reading 0 forever is the correct proof of that, not a bug.
            FrameCost.BeginRobotSub(FrameCost.RobotSubPhase.AwakeAiRoute);
            try
            {
                TickBody(dt);
            }
            finally
            {
                FrameCost.EndRobotSub(FrameCost.RobotSubPhase.AwakeAiRoute);
            }
        }

        /// <summary>MV-1380: pushes this robot's elite state (tag, affix text, always-show) to its bar.
        /// Called every awake tick; public so a test can drive it without a full Tick.</summary>
        public void SyncEliteMarker() =>
            _bar?.SetEliteMarker(IsElite && _team == Team.Enemy, CarriesKey,
                                 Affix == EliteAffix.None ? null : Affix.ToString().ToUpperInvariant(), DisplayName);

        /// <summary>MV-940: split out of <see cref="Tick"/> purely so the sub-phase try/finally above
        /// has a single call to wrap — no behaviour here changed by this split.</summary>
        private TeleportLoseLock.Follower _teleportLose = TeleportLoseLock.Follower.New();
        private bool _teleportLocked;

        /// <summary>MV-1503: the kinds whose attack is the generic Telegraph->Lunge ranged shot (Gunner beam,
        /// Launcher missile, a non-marksman Bolter's bolt, Turret glob).</summary>
        private bool IsGenericRangedKind =>
            Kind == EnemyKind.Gunner || Kind == EnemyKind.Launcher || Kind == EnemyKind.Turret ||
            (Kind == EnemyKind.Bolter && !IsMarksman);

        /// <summary>MV-1503: drop an in-progress ranged wind-up/shot back to Chase (it re-commits from zero
        /// once the lose-lock window ends) and give back its attack token.</summary>
        private void CancelRangedWindUp()
        {
            if (_holdsAttackToken) { LungeTokenPool.Release(); _holdsAttackToken = false; }
            Current = State.Chase;
            _stateTimer = 0f;
            SetTell(idleTell);
        }

        private void TickBody(float dt)
        {
            // MV-1278: re-evaluated every awake tick (not just on a discrete transition, unlike
            // SetTrapMarker/SetReplicatorMarker) because this tag's visibility has to track TEAM, which
            // can flip mid-life (a capture converts this robot to Team.Player) with no dedicated elite
            // call site of its own to hook. TickBody never runs for a Dormant/trapHeld robot (see Tick's
            // own early-returns), so the tag reads "shown while awake" for free, same as the ring
            // (VFX.GroundAnchorVfx) does via its own Dormant skip.
            // MV-1664: a robot that spawns or wakes while the world-wide EMP window is open is silenced for the time left.
            if (MaxWorlds.Pickups.EmpPulse.IsSilenced && !_empLook && Team == Team.Enemy)
                StunEmp(MaxWorlds.Pickups.EmpPulse.SilenceRemaining + dt);   // + dt: this same tick decrements it
            SyncEliteMarker();
            _forceFieldRamCooldownTimer = Mathf.Max(0f, _forceFieldRamCooldownTimer - dt);
            _corrodedTimer = CorrodedStatus.Tick(_corrodedTimer, dt);

            // MV-706: ticks regardless of state, same reasoning as the ram cooldown above — a robot
            // mid-Chase or mid-Lunge still has to shed its "just doubled" tag on schedule.
            if (_noReplicate && !_noReplicatePermanent)
            {
                _noReplicateTimer -= dt;
                if (_noReplicateTimer <= 0f) _noReplicate = false;
            }

            // MV-657: target can go null in ANY state, not only at spawn — Unity's fake-null makes a
            // destroyed target (a dead Sentinel this robot was retargeted to, MV-362) read as null here.
            // Re-acquire immediately, before the sight tick below, or the tick below stays permanently
            // skipped: _sight.HasSight freezes at whatever it last was, and a Dormant robot gated on it
            // (TickDormant/AmbushWake) can never wake again for the rest of its life.
            if (target == null) AcquireTarget();

            // MV-715: ticked regardless of state, same reasoning as the corroded timer above — an
            // Anglerfish-bot sitting Dormant/Chase/Telegraph must go visible/invisible on distance
            // alone, not on whatever state it happens to be in.
            if (target != null) ApplyReefStealthVisibility((transform.position - target.position).magnitude);

            // Look, once, before deciding anything. Everything below reads the memory, never the
            // transform — the robot no longer knows where Max is, only where it last saw him.
            if (target != null)
                _sight.Tick(LineOfSight.Between(transform, target), target.position, dt);

            // MV-1503: Max teleported - every ranged/targeted attack loses its lock for the window (the
            // Orbital/Arc Striker/Marksman weapons own their own follower; this one gates the generic
            // Telegraph->Lunge ranged kinds and the Dreadnought turrets). Ticked once per awake frame.
            _teleportLocked = _teleportLose.Tick(dt, out bool teleportedNow);
            if (teleportedNow && IsGenericRangedKind && (Current == State.Telegraph || Current == State.Lunge))
                CancelRangedWindUp();

            // MV-1217: the Dreadnought's two shoulder turrets tick every frame regardless of this body's
            // own Current state — each is an independent emitter with its own 2.5 s cycle, not a single
            // body-wide wind-up/commit the way every other ranged kind's ONE weapon is. Same "ticked
            // regardless of state" footing as the corroded timer/Reef stealth visibility above.
            if (!IsEmpStunned && Kind == EnemyKind.Dreadnought) TickDreadnoughtTurrets(dt);

            // MV-1344: ORBITAL's battery ticks every awake frame regardless of Current state, same
            // "independent emitter" footing as the Dreadnought turrets above; Team.Enemy-gated so a
            // captured ORBITAL stops firing (TryConvert pops its missiles).
            if (!IsEmpStunned && Kind == EnemyKind.Orbital && Team == Team.Enemy) TickOrbital(dt);

            // MV-1426: ARC STRIKER's mark/strike cycle ticks every awake frame regardless of Current state.
            if (!IsEmpStunned && Kind == EnemyKind.ArcStriker && Team == Team.Enemy) TickArcStrikerWeapon(dt);

            // MV-1429: the City marksman Bolter's aim/fire cycle ticks every awake frame regardless of state.
            if (!IsEmpStunned && IsMarksman && Kind == EnemyKind.Bolter && Team == Team.Enemy) TickMarksmanWeapon(dt);

            // MV-1281 point 3: a Shielded elite keeps turning to face Max regardless of Current state
            // (Telegraph/Recover/Search included, not just Chase) — see TickShieldedFacing's own doc
            // comment for the awake/lunge gate (which lives inside that method, not here) and why
            // Team.Enemy is checked here (a captured elite's own affix behaviour is suppressed).
            if (IsElite && Affix == EliteAffix.Shielded && Team == Team.Enemy) TickShieldedFacing(dt);

            // MV-1283 point 2: a Molten elite trails patches regardless of Current state (Telegraph/
            // Recover/Search included), same "ticked regardless of state" footing as the Shielded facing
            // tick immediately above — a captured Molten elite's own trail is suppressed (Team.Enemy).
            if (IsElite && Affix == EliteAffix.Molten && Team == Team.Enemy) TickMolten(dt);

            // MV-1285: a Linked elite's pairing/break/revenge bookkeeping ticks regardless of Current
            // state too, same "ticked regardless of state" footing as the Shielded facing/Molten trail
            // ticks immediately above — a captured Linked elite's own affix behaviour is suppressed
            // (Team.Enemy).
            if (IsElite && Affix == EliteAffix.Linked && Team == Team.Enemy) TickLinked(dt);

            // MV-1284 point 1: a live, un-captured Projector's own dome recentres regardless of
            // Current state, same "ticked regardless of state" footing as the Shielded facing/
            // Molten trail ticks immediately above — it never attacks, so Current here is
            // effectively always Chase/Search per TickProjectorHangBack's own doc comment, but this
            // has no coupling to that state switch below either way.
            if (Kind == EnemyKind.Projector && Team == Team.Enemy) TickProjectorDome(dt);

            // MV-1286 item 5: a live, un-captured Jammer's own static-ring field ticks regardless of
            // Current state too, same "ticked regardless of state" footing as the Projector dome
            // recompute immediately above — the Team.Enemy gate here matches AbilityJam.IsJammedAt's
            // own capture test exactly.
            if (Kind == EnemyKind.Jammer && Team == Team.Enemy) TickJammerField(dt);

            // MV-1016: a Splicer's own channel takes over this tick entirely while it's running —
            // "stops moving" per the spec table — so it must be decided before the ordinary state
            // machine below gets a chance to steer/attack this frame.
            bool splicerChanneling = TickSplicer(dt);

            // Water Balloon's halt (WV-231): a true freeze, not just a movement stop — the state
            // timer doesn't advance either, so a robot caught mid-telegraph resumes exactly where it
            // left off once the halt ends, rather than the wind-up quietly expiring while frozen.
            if (_haltTimer > 0f || _stunTimer > 0f)
            {
                if (_haltTimer > 0f) _haltTimer -= dt;
                if (_stunTimer > 0f) _stunTimer -= dt;
                TickFriedLook(dt);                              // MV-1605 (before the flag clears)
                if (_stunTimer <= 0f) { if (_zeroPointLook) SetTell(idleTell); _zeroPointLook = false; }   // MV-1604
                TickEmpLook(dt);
            }
            else if (!splicerChanneling)
            {
                _stateTimer += dt;
                switch (Current)
                {
                    case State.Emerging: TickEmerge(dt);   break;
                    case State.Mustering: TickMuster(dt);  break;
                    // MV-1244: the Welder never chases Max at all — once awake it repairs the nearest
                    // damaged Assembly Cradle in its own area instead, replacing Chase/Telegraph/Lunge
                    // entirely (there is nothing here to wind up or commit to, per the ticket's own
                    // "never attacks Max or sentinels"). See EnemyArchetype.Welder's own doc comment.
                    // MV-1279: the Shield Projector never chases Max either — it hangs back behind its
                    // own pack instead. See TickProjectorHangBack's own doc comment.
                    // MV-1280: the Jammer never chases Max either — it approaches to a standoff and
                    // circles instead. See TickJammerApproach's own doc comment.
                    case State.Chase:    if (Kind == EnemyKind.Welder) TickWelderRepair(dt);
                                         else if (Kind == EnemyKind.Projector) TickProjectorHangBack(dt);
                                         else if (Kind == EnemyKind.Jammer) TickJammerApproach(dt);
                                         else if (Kind == EnemyKind.ArcStriker) TickArcStrikerMove(dt);
                                         else if (IsMarksman) TickMarksmanMove(dt);
                                         else TickChase(dt); break;
                    case State.Search:   if (Kind == EnemyKind.ArcStriker) TickArcStrikerMove(dt);
                                         else if (IsMarksman) TickMarksmanMove(dt);
                                         else TickSearch(dt); break;
                    case State.Telegraph: TickTelegraph(dt); break;
                    case State.Lunge:    TickLunge(dt);    break;
                    case State.Recover:  TickRecover(dt);  break;
                    case State.Teleport: TickTeleport(dt); break;
                    // MV-980: State.Dormant never reaches this switch any more — Tick() returns before
                    // getting here (see its own comment). TickDormant lives on as CentralWakeCheck's body.
                    case State.Alert:    TickAlert(dt);    break;
                    case State.ReplicatorSeeking: TickReplicatorSeeking(dt); break;
                    case State.Submerged: TickLurkerSubmerged(dt); break;
                }
            }

            ApplyKnockback(dt);
            ApplyCurrentDrift(dt);
            ApplyAirlockPull(dt);

            // MV-1066: once the guaranteed-arrival glide has taken over (TickReplicatorSeeking, past
            // GuaranteedArrivalSeconds), gravity and the fall-recovery safety net (MV-946/MV-952) must
            // not fight it — the ticket's own spec calls this a "visible glide, collisions ignored", and
            // a robot gliding in hard off an authored garrison position is, by construction, nowhere
            // near solid ground along the way. Without this, gravity (ticked regardless of state) pulls
            // it below BelowFloorMargin mid-glide and fall-recovery teleports it back to whatever
            // position ResetState happened to seed _fallRecovery with when this instance was first
            // built (MV-966 CreateInstance's own CreatePrimitive-time origin, not its real spawn point)
            // — this ticket's own 60 s repro proved exactly that fight: a lured robot's distance to its
            // slot never closes because every recovery undoes the glide's own progress.
            bool inGuaranteedArrivalGlide = Current == State.ReplicatorSeeking
                && _seekElapsedSeconds >= GuaranteedArrivalSeconds;

            if (!inGuaranteedArrivalGlide && !_walkOutActive /* MV-1366: held walk writes position absolutely */)
            {
                FrameCost.BeginRobotSub(FrameCost.RobotSubPhase.Movement);
                ApplyGravity(dt);
                FrameCost.EndRobotSub(FrameCost.RobotSubPhase.Movement);

                // MV-952: below the floor or outside the world bounds for more than the grace window ->
                // back to solid ground, the same recovery MV-946 already gives Max and every Sentinel. No
                // damage, no death, and never counted as a kill -- this is recovery, not a hazard.
                Vector3? recoverTo = _fallRecovery.Tick(transform.position, EnemyNavigation.Map, _cc.isGrounded, dt);
                if (recoverTo.HasValue)
                {
                    // MV-955: evidence for a live fall that could never be reproduced in EditMode.
                    FallEventLog.Record("robot", EnemyNavigation.Map, _fallRecovery.FirstOutOfPlayPosition, recoverTo.Value, dt);
                    RecoverFromFall(recoverTo.Value);
                }
            }

            TickAreaContainment(dt);   // MV-1494

            // MV-697: applied after every state's own movement, regardless of state.
            FrameCost.BeginRobotSub(FrameCost.RobotSubPhase.Movement);
            HardDeOverlap(dt);   // MV-1466
            ClampToDeckFootprint(dt);
            FrameCost.EndRobotSub(FrameCost.RobotSubPhase.Movement);

            // MV-611: keeps this robot's own entry in the shared neighbour grid current every
            // tick, REGARDLESS of state — a Dormant/Telegraphing/Lunging robot must still be found
            // by another robot's separation query exactly as it was when _active was scanned
            // directly; only TickChase's own QUERY is state-gated (nothing but a chaser needs to
            // ask). O(1) amortized — see SeparationGrid.UpdatePosition's own doc comment.
            FrameCost.BeginRobotSub(FrameCost.RobotSubPhase.Separation);
            _separationGrid.UpdatePosition(Uid, transform.position);
            FrameCost.EndRobotSub(FrameCost.RobotSubPhase.Separation);
        }

        /// <summary>Spray knockback (YT-64): a shove that decays over ~0.2s. Applied on top of the
        /// state machine so being pushed doesn't cancel the chase/lunge, it just displaces.</summary>
        public void ApplyKnockback(Vector3 impulse)
        {
            if (Current == State.Dead) return;
            // MV-1217: "knockback moves it 0 m" — refused outright rather than merely decayed fast, so a
            // spray/ability hit still lands its damage but never nudges this 950 HP platform at all.
            // MV-1228: the Breaker refuses it the same way — "knockback refused on the Breaker itself".
            if (Kind == EnemyKind.Dreadnought || Kind == EnemyKind.Breaker) return;
            _knockback += impulse;
        }

        private float _hitHoldTimer;
        private void TickHitHold(float dt)
        {
            if (_hitHoldTimer > 0f) _hitHoldTimer = Mathf.Max(0f, _hitHoldTimer - dt);
            if (_lureLockoutTimer > 0f) _lureLockoutTimer = Mathf.Max(0f, _lureLockoutTimer - dt);   // MV-1501
            RobotProofCover.ApplyLowPropIgnores(_cc, ref _proofIgnoreVersion);   // MV-1501: low props never block a robot body
        }

        /// <summary>MV-1480: true while a player-weapon hit has this robot held in place (no walking, no
        /// chasing, no new melee lunge/charge). It can still turn, aim and fire.</summary>
        public bool IsHitHeld => _hitHoldTimer > 0f;

        /// <summary>MV-1480: a player-weapon hit. Starts/refreshes the <see cref="WeaponPush.HoldSeconds"/>
        /// hold (not on a Dreadnought/Breaker, and not mid-Lunge - a committed lunge/charge/ram carries on)
        /// and applies the tiny push through <see cref="ApplyPush"/>'s resistances.</summary>
        public void ApplyWeaponHit(Vector3 pushImpulse)
        {
            if (Current == State.Dead) return;
            if (Kind != EnemyKind.Dreadnought && Kind != EnemyKind.Breaker && Current != State.Lunge)
                _hitHoldTimer = WeaponPush.HoldSeconds;
            ApplyPush(pushImpulse);
        }

        /// <summary>MV-1476: a weapon push. Same resistances as <see cref="ApplyKnockback(Vector3)"/>
        /// (Dreadnought/Breaker refuse; per-archetype decay), but a push never STACKS on a live one - the
        /// stronger of the two wins - so a fast weapon's displacement stays linear in its per-hit size
        /// instead of compounding when hits overlap.</summary>
        public void ApplyPush(Vector3 impulse)
        {
            if (Current == State.Dead) return;
            if (Kind == EnemyKind.Dreadnought || Kind == EnemyKind.Breaker) return;
            if (impulse.sqrMagnitude > _knockback.sqrMagnitude) _knockback = impulse;
        }

        /// <summary>MV-1563: the XZ centre-to-centre distance Max's body may not close inside (the same
        /// figure <see cref="ClampBodySeparation"/> holds the robot to, so the two never fight).</summary>
        public float BodyContactDistance => MinBodyDistance;

        /// <summary>MV-1563: can Max shove this robot at all? Dreadnought/Breaker never move; a dead, captured
        /// (friendly) or fully submerged robot is not part of the contact at all.</summary>
        public bool IsShovable => Current != State.Dead && Kind != EnemyKind.Dreadnought && Kind != EnemyKind.Breaker;

        /// <summary>MV-1563: Max's shove. Displaces this robot by up to <paramref name="displacement"/> through its
        /// own CharacterController (so walls/cover stop it) and returns how far it actually moved.</summary>
        public float Shove(Vector3 displacement)
        {
            if (!IsShovable || _cc == null) return 0f;
            Vector3 before = transform.position;
            CharacterControllerMotion.SafeMove(_cc, displacement);
            Vector3 moved = transform.position - before;
            moved.y = 0f;
            return moved.magnitude;
        }

        /// <summary>UNDERTOW's cavitation implosion (MV-714): pulls this robot <paramref name="distance"/>
        /// metres toward <paramref name="point"/>, applied instantly rather than decayed like
        /// <see cref="ApplyKnockback(Vector3)"/> — the grouping is the point, so the moved robots need to
        /// land at their resolved final position the same tick the implosion lands, not ease there over
        /// several frames. Unlike <see cref="ApplyKnockback(Vector3)"/>'s impulse, this is a flat
        /// displacement regardless of how close the robot already is to <paramref name="point"/> — a
        /// robot seeded inside the pull distance ends up pulled straight through and past it, matching
        /// the ticket's own AC (a robot 1m out and one 3.9m out both end up exactly 2.5m closer). Same
        /// direct point-to-point <see cref="CharacterControllerMotion.SafeMove"/> idiom
        /// <see cref="TickReplicatorSeeking"/> already uses.</summary>
        public void ApplyPull(Vector3 point, float distance)
        {
            if (Current == State.Dead) return;
            Vector3 toPoint = point - transform.position;
            if (toPoint.sqrMagnitude < 1e-6f) return;
            CharacterControllerMotion.SafeMove(_cc, toPoint.normalized * distance);
        }

        private void ApplyKnockback(float dt)
        {
            if (_knockback.sqrMagnitude < 0.0004f) { _knockback = Vector3.zero; return; }
            CharacterControllerMotion.SafeMove(_cc, _knockback * dt); // MV-386: no oversized single Move()
            _knockback = Vector3.MoveTowards(_knockback, Vector3.zero, knockbackDecay * dt);
        }

        /// <summary>MV-1300: a current lane's additive drift (<see cref="MapCurrents"/>) — ticked
        /// regardless of state, same footing as <see cref="ApplyKnockback(float)"/> immediately above it
        /// in <see cref="TickBody"/>. Deliberately its own <see cref="CharacterControllerMotion.SafeMove"/>
        /// call rather than routed through <see cref="ApplyKnockback(Vector3)"/> — that method refuses
        /// the Dreadnought AND the Breaker, but the ticket exempts only the Dreadnought from a current
        /// (the Breaker must still drift). The ticket's own exemptions: a Dreadnought/Turret stand their
        /// ground against anything, and a Lurker fully submerged (not merely rattling/emerging/
        /// re-submerging — <see cref="_lurkerPhase"/>) is not really "on the ground" to be pushed. A
        /// boss is a separate class entirely and never reaches this method.</summary>
        private void ApplyCurrentDrift(float dt)
        {
            if (Kind == EnemyKind.Dreadnought || Kind == EnemyKind.Turret) return;
            if (Current == State.Submerged && _lurkerPhase == LurkerCycle.Phase.Submerged) return;

            Vector3 drift = MapCurrents.Instance.DriftAt(transform.position);
            if (drift.sqrMagnitude > 0f) CharacterControllerMotion.SafeMove(_cc, drift * dt);
        }

        /// <summary>MV-1305: a blowing airlock panel's pull on this robot — same exemptions as
        /// <see cref="ApplyCurrentDrift"/> immediately above (a Dreadnought/Turret stand their ground,
        /// a fully-submerged Lurker is not "on the ground" to be pushed), and its own
        /// <see cref="AirlockPanel.RobotPullAt"/>/<see cref="AirlockPanel.AnyKillZoneContains"/> queries
        /// rather than <see cref="MapCurrents"/> — the pull is a different speed for a robot than for Max
        /// (<see cref="AirlockPanel"/>'s own doc comment explains why that rules out one shared drift
        /// field). MV-1293 ruling: a PLAYER-triggered hazard (this one, set off by Max shooting the panel)
        /// is explicitly licensed to remove robots, unlike a world-run hazard — so a robot that closes
        /// within the panel's kill radius is blown out via <see cref="KillWithoutDrops"/> rather than
        /// merely damaged.</summary>
        private void ApplyAirlockPull(float dt)
        {
            if (Kind == EnemyKind.Dreadnought || Kind == EnemyKind.Turret) return;
            if (Current == State.Submerged && _lurkerPhase == LurkerCycle.Phase.Submerged) return;

            if (AirlockPanel.AnyKillZoneContains(transform.position))
            {
                AirlockPanel.PlaySuckVfx(transform.position);
                KillWithoutDrops();
                return;
            }

            Vector3 pull = AirlockPanel.RobotPullAt(transform.position);
            if (pull.sqrMagnitude > 0f) CharacterControllerMotion.SafeMove(_cc, pull * dt);
        }

        /// <summary>
        /// Walk out of the factory door before doing anything else (YT-100). The spawner puts the
        /// robot in the doorway and hands it the spot just outside; this is the walk between them.
        ///
        /// It is a state rather than a flag on Chase because chasing is exactly what it must not do
        /// yet: Chase steers at Max, and from inside a doorway that means turning immediately and
        /// scraping along the shed wall. The robot has one job for half a second — get clear of the
        /// building it came out of — and having it hold that beat is what makes the factory read as
        /// producing robots rather than as a place they appear.
        /// </summary>
        public void BeginEmergence(Vector3 exitPoint) => BeginEmergence(exitPoint, null);

        /// <summary>MV-998: <paramref name="musterPoint"/>, when given, is where this robot walks on to
        /// once it clears the doorway — <see cref="EnemySpawner.SpawnKind"/>'s own pre-computed spot,
        /// past its factory's exit zone (Change 1) — before it is allowed to rest. Null for every other
        /// caller (a direct test, or a twin that never goes through this state at all) preserves the
        /// exact old behaviour: hand off to <see cref="BeginDormant"/> the instant it clears the door.</summary>
        public void BeginEmergence(Vector3 exitPoint, Vector3? musterPoint)
        {
            if (Current == State.Dead) return;
            _emergeTarget = exitPoint;
            _musterTarget = musterPoint ?? exitPoint;
            _hasMusterTarget = musterPoint.HasValue;
            Current = State.Emerging;
            _stateTimer = 0f;
            SetTell(idleTell);
        }

        // MV-1366: a held, timed straight-line walk (Assembly Cradle bay centre -> out pad).
        private bool _walkOutActive;
        private Vector3 _walkOutFrom, _walkOutTo;
        private float _walkOutSeconds;

        /// <summary>MV-1366: the robot is already standing at <paramref name="from"/> (the Assembly Cradle's
        /// bay centre); for <paramref name="seconds"/> it is held — no AI, not engageable (State.Emerging)
        /// but collider on — and walks a straight line to <paramref name="to"/>, then drops into Chase.
        /// Position is written absolutely each tick (not CharacterController-swept) because the bay centre
        /// sits inside the cradle's own collider; the walk animation reads the resulting motion.</summary>
        public void BeginHeldWalkOut(Vector3 from, Vector3 to, float seconds)
        {
            if (Current == State.Dead) return;
            _walkOutActive = true;
            _walkOutFrom = from;
            _walkOutTo = to;
            _walkOutSeconds = Mathf.Max(0.01f, seconds);
            _emergeTarget = to;
            Current = State.Emerging;
            _stateTimer = 0f;
            SetTell(idleTell);
        }

        private void TickHeldWalkOut()
        {
            float t = Mathf.Clamp01(_stateTimer / _walkOutSeconds);
            Vector3 p = Vector3.Lerp(_walkOutFrom, _walkOutTo, t);
            Vector3 flat = _walkOutTo - _walkOutFrom; flat.y = 0f;
            if (flat.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(flat, Vector3.up);
            CharacterControllerSafety.SafeReposition(_cc, p, "RobotEnemy.TickHeldWalkOut");
            if (t >= 1f)
            {
                _walkOutActive = false;
                Current = State.Chase; // AI starts
                _stateTimer = 0f;
            }
        }

        private void TickEmerge(float dt)
        {
            if (_walkOutActive) { TickHeldWalkOut(); return; }
            Vector3 to = _emergeTarget - transform.position;
            to.y = 0f;

            // Out of the doorway, or it has taken long enough that something is in the way — a piece
            // of cover, another robot, a corner of the shed. Either way it stops pushing and moves on
            // to mustering (MV-998) rather than resting right here: a shed spawn that parks in its own
            // doorway blocks the next one out just as badly as one that stopped mid-walk.
            if (to.sqrMagnitude <= EmergeArriveRadius * EmergeArriveRadius || _stateTimer >= EmergeTimeout)
            {
                BeginMuster();
                return;
            }

            // Deliberately slower than a chase. It is heaving itself out of a shed, not sprinting;
            // the step up to full speed as it clears the door is what sells the hand-off.
            FaceAndMove(EnemySeparation.Steer(to.normalized, SeparationPush()), EffectiveMoveSpeed * emergeSpeedScale, dt);   // MV-1442
        }

        /// <summary>MV-998 (Change 1): the walk-out beat between clearing the doorway and actually
        /// resting — a spawned robot must not go Dormant AT the mouth it just emerged from, or the next
        /// robot out finds the doorway still occupied. Skips straight to <see cref="BeginDormant"/> when
        /// <see cref="BeginEmergence(Vector3, Vector3?)"/> was never given a muster point, so nothing
        /// outside <see cref="EnemySpawner"/>'s own spawn path changes behaviour.</summary>
        private void BeginMuster()
        {
            if (!_hasMusterTarget) { BeginDormant(); return; }
            Current = State.Mustering;
            _stateTimer = 0f;
        }

        private void TickMuster(float dt)
        {
            Vector3 to = _musterTarget - transform.position;
            to.y = 0f;

            // Same "close enough, or it's taken too long" arrival test as TickEmerge — a muster point
            // blocked by another robot/piece of cover must not strand this one mustering forever. Its
            // own, much longer MusterTimeout — see that constant's own doc comment.
            if (to.sqrMagnitude <= EmergeArriveRadius * EmergeArriveRadius || _stateTimer >= MusterTimeout)
            {
                BeginDormant();
                return;
            }

            // Full speed, not emergeSpeedScale: the deliberate "heaving itself out of a shed" pace is
            // for the doorway beat only (TickEmerge) — this robot has already cleared it and is just
            // relocating a further FactoryMouth.MusterDistance (4 m) clear, which the same EmergeTimeout
            // budget this shares with TickEmerge would not otherwise leave enough time to cover.
            FaceAndMove(EnemySeparation.Steer(to.normalized, SeparationPush()), EffectiveMoveSpeed, dt);   // MV-1442
        }

        /// <summary>Rebases this robot's health/damage to a fresh archetype (MV-514) WITHOUT the reset
        /// <see cref="Apply"/> always does — no state change, no position change, nothing else touched.
        /// For a pre-placed garrison member sitting <see cref="State.Dormant"/> since before its area's
        /// gate broke, whatever <see cref="DifficultyDirector.ToughnessMultiplier"/> was live back at
        /// placement time is stale by the time it wakes; this lets the caller re-stamp it with the
        /// multiplier live right now, immediately before <see cref="Activate"/>, without reverting it to
        /// a fresh Chase state the way <see cref="Apply"/>'s own <see cref="ResetState"/> call would.
        /// Full health, not a fraction carried over — a dormant robot has never been in a fight yet, so
        /// there is no damage to preserve.</summary>
        public void Retoughen(in EnemyArchetype a)
        {
            maxHealth = a.MaxHealth;
            // MV-1278: re-applied here too (point 5) — this robot's own IsElite, stamped once at spawn
            // by Apply and never touched since, not a.Elite (Retoughen's caller re-stamps a DORMANT
            // garrison robot's toughness from a fresh archetype; it never re-rolls elite status).
            // MV-1282 point 3: Hasted is exempt, same as Apply above.
            if (IsElite && Affix != EliteAffix.Hasted) maxHealth *= EliteRoll.MaxHealthMultiplier;
            contactDamage = a.ContactDamage;
            touchDamage = a.TouchDamage;
            _health = maxHealth;
        }

        /// <summary>Sets this robot's CURRENT health to a fraction of its already-stamped MaxHealth,
        /// leaving MaxHealth itself untouched (MV-705): a Sludger's split Rushers spawn already-damaged
        /// at 50%, not with a smaller ceiling, so a single follow-up hit finishes what the parent's
        /// death started. Call after <see cref="Apply"/>, which otherwise resets a fresh spawn to full
        /// health.</summary>
        public void SetHealthFraction(float fraction) => _health = maxHealth * Mathf.Clamp01(fraction);

        /// <summary>Puts this robot to sleep behind cover (MV-363): world-present and rendered from
        /// the moment it's placed — never spawned later at the moment a gate opens — but not yet
        /// chasing, firing or telegraphing. Called by the spawner right after placement, in place of
        /// the ordinary fresh-Chase state <see cref="ResetState"/> leaves it in.
        ///
        /// <paramref name="authoredSlot"/> (MV-1027) is true only for a garrison robot going straight
        /// into its own authored <c>Garrison.SeedPositions</c> slot
        /// (<see cref="AreaAccumulationDirector.PlacePendingGarrison"/>/<c>SeedGarrison</c>) — authored
        /// level data is authority, so that placement skips <see cref="TryMusterAwayFromExitZone"/>
        /// entirely rather than risk walking it off the spot Lee drew. Every other caller (a fresh
        /// spawn's own <see cref="BeginMuster"/>, a robot settling after being mustered away once
        /// already) uses the default <c>false</c> and keeps the ordinary MV-998 exit-zone check.</summary>
        public void BeginDormant(bool authoredSlot = false)
        {
            if (Current == State.Dead) return;
            // MV-688: a Grate Lurker has no ordinary Dormant->Chase life — every placement call site
            // (AreaAccumulationDirector's garrison seeding) calls this one method regardless of kind, so
            // this is the one place that has to branch rather than every call site needing its own.
            if (Kind == EnemyKind.Lurker) { BeginSubmerged(); return; }

            // MV-1027: an authored garrison slot never gets re-routed, even once, by the exit-zone rule
            // below — see this method's own doc comment and _authoredSlot's.
            _authoredSlot = authoredSlot;
            if (!authoredSlot)
            {
                // MV-998: no robot may come to rest inside a factory's exit zone — a hutch's own zone
                // follows the live player-facing mouth direction, so this can trip for a garrison
                // placement or a Replicator twin settling near its ramp, not only a fresh spawn (which
                // already carries its own pre-walked muster point via BeginMuster and won't normally
                // trip this).
                if (TryMusterAwayFromExitZone()) return;
            }

            _musterAttempts = 0;
            Current = State.Dormant;
            _stateTimer = 0f;
            SetTell(idleTell);
            // MV-980: no CharacterController.Move while asleep — Tick() already skips every frame's
            // gravity/knockback SafeMove for a Dormant robot. MV-983: the controller itself stays
            // ENABLED — disabling it made it (the robot's only collider since MV-966) invisible to
            // every OverlapSphere-based hit query (WaterBlaster, rockets, Sentinel bolts, ...), so a
            // sleeping robot could never be damaged or woken by a hit. GroundAnchorVfx now skips a
            // dormant actor directly via IDormant instead of relying on the collider being off.
            if (_cc == null) _cc = GetComponent<CharacterController>();
        }

        /// <summary>MV-998: the shared "don't rest inside a factory's exit zone" gate — consulted both
        /// when a robot is ABOUT to go Dormant (here) and, defensively, on every scheduler wake-tick for
        /// a robot already resting (<see cref="CentralWakeCheck"/>'s own Change 3 safety sweep), since a
        /// hutch's zone swings with the live player-facing mouth direction and can sweep back over a
        /// robot that rested safely a moment ago. Bounded to two consecutive musters
        /// (<see cref="_musterAttempts"/>) so a pathological/overlapping zone can never oscillate a
        /// robot forever. Cheap and allocation-free when nothing is registered or nothing claims this
        /// spot — the overwhelming common case, and the one MV-980's zero-cost pass depends on staying
        /// that way.</summary>
        private bool TryMusterAwayFromExitZone()
        {
            if (_musterAttempts >= 2) return false;
            if (!FactoryExitZones.TryMusterOut(transform.position, MusterSlot(), out Vector3 muster)) return false;

            _musterAttempts++;
            _musterTarget = muster;
            _hasMusterTarget = true;
            Current = State.Mustering;
            _stateTimer = 0f;
            SetTell(idleTell);
            return true;
        }

        /// <summary>A cheap, allocation-free, per-instance-stable lateral muster slot for callers (the
        /// safety sweep, a garrison placement) that have no spawn-order index of their own to spread
        /// against — see <see cref="FactoryMouth.MusterPoint"/>.</summary>
        private int MusterSlot() => (Uid & 0x7fffffff) % 3;

        /// <summary>Wires this Lurker to its home grate and every grate in its own area (MV-688) —
        /// called once at placement, before <see cref="BeginDormant"/>/<see cref="BeginSubmerged"/>.
        /// <paramref name="areaGrates"/> should include <paramref name="home"/> itself; re-submerging
        /// picks the nearest OTHER one within <see cref="LurkerCycle.ReappearRadius"/>.</summary>
        public void SetGrates(Vector3 home, IReadOnlyList<Vector3> areaGrates)
        {
            _grateHome = home;
            _areaGrates = areaGrates ?? Array.Empty<Vector3>();
        }

        /// <summary>A Grate Lurker's own "concealed until seen" state (MV-688) — SUBMERGED, ready to
        /// RATTLE the instant it is awake and Max is close (<see cref="TickLurkerSubmerged"/>). Unlike
        /// <see cref="BeginDormant"/>'s one-time wake into Chase, a Lurker cycles back to this exact
        /// state forever.</summary>
        private void BeginSubmerged()
        {
            Current = State.Submerged;
            _stateTimer = 0f;
            _lurkerPhase = LurkerCycle.Phase.Submerged;
            _lurkerPhaseElapsed = LurkerCycle.CooldownDuration;   // ready to rattle the instant it wakes
            _lurkerHitsThisEmergence = 0;
            _lurkerAwake = false;
            SetBodyVisible(false);
            SetLurkerCollisionSolid(false);
            _bar?.SetForceHidden(true);   // MV-757: nothing built the bar's own submerged term until now
        }

        /// <summary>Nothing: the whole point (AC2) is that a dormant robot does not path toward Max,
        /// does not fire, and does not telegraph its position. The only way out is <see cref="Activate"/>
        /// — called here the instant <see cref="AmbushWake"/> says both the camera and the sight-line
        /// agree (ticked unconditionally above, same as every other state). MV-603: this is the ONLY
        /// way a robot wakes now — the MV-363 group chain-wake that used to also call this on a
        /// groupmate's behalf is retired; each robot answers for its own sighting alone.
        ///
        /// MV-478: sight alone used to be the whole test, but <see cref="MaxWorlds.Arena.LineOfSight"/>
        /// is symmetric geometry — "this robot can see Max" and "Max can see this robot" are the same
        /// fact, so a sight-only gate woke every dormant robot the instant the player walked within
        /// raycast range, whether or not the player had ever looked at it. Requiring the camera
        /// frustum too is what makes waking mean "the player's own view fell on it".</summary>
        private void TickDormant()
        {
            // MV-944: a robot on the other combat level from Max never wakes to him at all — floor and
            // deck fight separately, so this is the same "invisible target" rule AcquireTarget/ARC/etc.
            // apply to firing, applied here to the wake decision itself (stays dormant/idle, per spec).
            if (_playerTarget != null &&
                !CombatLevel.SameLevel(EnemyNavigation.Map, transform.position, _playerTarget.position)) return;

            if (AmbushWake.ShouldWake(IsOnScreen(), _sight.HasSight)) Activate();
        }

        /// <summary>Called by <see cref="DormantWakeScheduler"/>'s own central, bounded (MV-980, at most
        /// 10 Hz) pass — the ONLY place a Dormant robot's wake test still runs from, now that
        /// <see cref="Tick"/> returns immediately for it every frame (see that method's own comment;
        /// MV-936's old per-instance round-robin throttle, which bounded only the wake CHECK while
        /// everything else in TickBody kept running every frame regardless, is retired). Refreshes this
        /// robot's own sight memory — the same <see cref="LineOfSight.Between"/> read <see cref="Tick"/>
        /// used to make every single frame, unconditionally — then runs the exact same wake test
        /// <see cref="TickDormant"/> always has. Re-acquires a null target first (MV-657: a destroyed
        /// reference, e.g. a respawned player or a dead MV-362 Sentinel, must not leave a Dormant robot
        /// stuck forever with no way to ever notice Max again).</summary>
        public void CentralWakeCheck(float dt)
        {
            if (Current != State.Dormant) return;
            if (target == null) AcquireTarget();
            if (target != null) _sight.Tick(LineOfSight.Between(transform, target), target.position, dt);
            TickDormant();

            // MV-998 Change 3 (the safety sweep): still Dormant after the wake test above? make sure
            // it isn't resting inside a factory's exit zone. Same central, bounded (<=10 Hz) pass
            // DormantWakeScheduler already runs this from — no extra per-frame cost, and
            // TryMusterAwayFromExitZone is itself a no-op the instant nothing claims this spot.
            // MV-1027: an authored garrison slot is exempt here too — the whole point is that it never
            // gets swept off the spot Lee drew, not just at the moment it was placed.
            if (Current == State.Dormant && !_authoredSlot) TryMusterAwayFromExitZone();
        }

        /// <summary>How many areas behind the player's own a robot's area must be before it counts as
        /// "well behind" (MV-611) — one area of slack for a robot standing near a just-crossed doorway,
        /// which the player could plausibly still glance back through.</summary>
        private const int WellBehindAreaSlack = 2;

        /// <summary>True when this robot's own area is <see cref="WellBehindAreaSlack"/> or more areas
        /// earlier than wherever the player is standing RIGHT NOW (MV-611) — read from live position on
        /// both sides, the same "not AreaAccumulationDirector.CurrentArea" idiom
        /// <c>WorldRunner.ResolveDeathArea</c> uses, since that tracker advances ahead of the player for
        /// population purposes and would gate this off a room the player hasn't actually reached yet.
        /// Fails CLOSED (false) whenever the area can't be resolved — no map, no player, an unrecognised
        /// zone — so a missing signal never freezes a robot that might otherwise need to wake. Public
        /// (MV-869) so the population/Replicator probe line's "behind" bucket can read it directly,
        /// unchanged, off the live <see cref="Active"/> registry.
        ///
        /// MV-966: no longer read anywhere on the tick hot path — <see cref="AreaAccumulationDirector.ParkByReach"/>
        /// replaced the throttle this used to drive (see <see cref="Tick"/>'s own doc comment) with
        /// full parking, which needs no per-tick "how far behind" measurement at all. Kept only for
        /// <c>PopulationReadout</c>'s diagnostic line, so no longer cached per-tick either — this is now
        /// a plain, uncached computation on every read.</summary>
        public bool IsWellBehindPlayer => ComputeIsWellBehindPlayer();

        private bool ComputeIsWellBehindPlayer()
        {
            MapData map = EnemyNavigation.Map;
            if (map == null || _playerTarget == null) return false;

            MapZone robotZone = map.ZoneAt(transform.position.x, transform.position.y, transform.position.z);
            MapZone playerZone = map.ZoneAt(_playerTarget.position.x, _playerTarget.position.y, _playerTarget.position.z);
            if (robotZone == null || playerZone == null) return false;

            int robotArea = robotZone.AreaIndex;
            int playerArea = playerZone.AreaIndex;
            if (robotArea <= 0 || playerArea <= 0) return false;

            return robotArea <= playerArea - WellBehindAreaSlack;
        }

        /// <summary>Reused every call (MV-527) — <see cref="GeometryUtility.CalculateFrustumPlanes(Camera)"/>
        /// allocates a fresh <c>Plane[6]</c> every time it's called, and this runs once per DORMANT
        /// robot per frame (<see cref="TickDormant"/>); MV-514 doubled the dormant population, which is
        /// what turned this from a rounding error into GC hitching. The non-allocating overload writes
        /// into this buffer instead.</summary>
        private static readonly Plane[] s_frustumPlanes = new Plane[6];

        /// <summary>MV-926: the rig that owns the live camera's zoom, cached once (same reasoning as
        /// <see cref="s_frustumPlanes"/> — this runs once per dormant robot per frame). Null in EditMode
        /// fixtures / a headless scene with no rig, which <see cref="IsOnScreen"/> treats as "fall back
        /// to the live camera" rather than an error.</summary>
        private static FixedAngleCameraRig s_cameraRig;

        /// <summary>MV-926: disabled scratch camera used only to compute a frustum at the rig's DEFAULT
        /// zoom (see <see cref="IsOnScreen"/>) — never rendered, never enabled, so it costs nothing
        /// beyond the transform/projection writes each call already needs. A real second <c>Camera</c>
        /// component is used (rather than hand-built view/projection matrices) so its FOV/aspect/clip
        /// planes stay copied exactly from <c>Camera.main</c> via <see cref="Camera.CopyFrom"/>, with no
        /// separate matrix-math path to get wrong.</summary>
        private static Camera s_defaultZoomProbeCamera;

        private static Camera DefaultZoomProbeCamera()
        {
            if (s_defaultZoomProbeCamera == null)
            {
                var go = new GameObject("RobotEnemy-DefaultZoomFrustumProbe") { hideFlags = HideFlags.HideAndDontSave };
                s_defaultZoomProbeCamera = go.AddComponent<Camera>();
                s_defaultZoomProbeCamera.enabled = false;
            }
            return s_defaultZoomProbeCamera;
        }

        /// <summary>Whether this robot's body centre sits inside the gameplay camera's frustum AT THE
        /// PLAY CAMERA'S DEFAULT ZOOM (MV-926) — not at whatever distance <see cref="Camera.main"/> is
        /// currently sitting at. Zooming the live camera out (the dev-mode nudge, or the player-facing
        /// zoom setting) widens what <c>Camera.main</c> can actually see without changing what the
        /// player has ACTUALLY looked at through the default framing, and <see cref="Activate"/> is
        /// one-way — so a wake test keyed to the live, zoomed-out frustum permanently woke every
        /// dormant robot the wider view newly covered (this ticket's own regression, MV-927 evidence:
        /// 16 → 93 robots awake after one zoom-out). The frustum is built at the SAME pitch/FOV/aspect
        /// as the live camera, anchored to the live follow target (the player) every tick — only the
        /// distance-along-the-view-ray is pinned to the default. Falls back to the plain live-camera
        /// frustum test (MV-478's original behaviour) when no rig or player target can be resolved
        /// (EditMode fixture, headless scene with no rig) — same fail-open contract as the `cam == null`
        /// case below. Fails OPEN (true) when no camera can be resolved at all — headless build, EditMode
        /// fixture — so a missing camera can never leave a level full of frozen robots (AC8). Same
        /// frustum-test idiom as <see cref="AreaAccumulationDirector"/>'s own on-screen check.</summary>
        private bool IsOnScreen()
        {
            _frustumTestCount++;   // MV-611 test instrumentation — see IsWellBehindPlayer's own doc comment
            Camera liveCam = Camera.main;
            if (liveCam == null) return true;

            if (s_cameraRig == null) s_cameraRig = FindFirstObjectByType<FixedAngleCameraRig>();

            if (s_cameraRig != null && _playerTarget != null)
            {
                Camera probe = DefaultZoomProbeCamera();
                probe.CopyFrom(liveCam);
                Vector3 offset = FixedAngleCameraRig.ComputeOffset(
                    FixedAngleCameraRig.DefaultDistanceForCurrentDevice, s_cameraRig.Pitch);
                probe.transform.SetPositionAndRotation(
                    _playerTarget.position + offset, Quaternion.Euler(s_cameraRig.Pitch, 0f, 0f));
                GeometryUtility.CalculateFrustumPlanes(probe, s_frustumPlanes);
            }
            else
            {
                GeometryUtility.CalculateFrustumPlanes(liveCam, s_frustumPlanes);
            }

            return GeometryUtility.TestPlanesAABB(s_frustumPlanes, new Bounds(transform.position, Vector3.one));
        }

        /// <summary>How many times THIS robot's own <see cref="IsOnScreen"/> has run — test-only
        /// instrumentation (MV-611) proving <see cref="TickDormant"/> skips the frustum test entirely
        /// for a robot well behind the player, rather than merely reading it as false.</summary>
        private int _frustumTestCount;

        /// <summary>Wakes a dormant robot into the short "waking up" beat (<see cref="TickAlert"/>)
        /// before it joins the chase for real. Idempotent — a robot no longer Dormant ignores a
        /// second call, which is what lets <see cref="AreaAccumulationDirector.ActivateGarrisonFor"/>
        /// call this unconditionally on every pre-placed garrison member when the area's own gate
        /// breaks, without first checking which ones are still asleep.</summary>
        public void Activate(bool wakeSquad = true)
        {
            if (Current != State.Dormant) return;

            // MV-1228: "at most 2 awake per area" — a Breaker still at the cap stays Dormant and
            // simply retries on the next wake check (CentralWakeCheck's own <=10 Hz pass, or the very
            // next TakeDamage), the same "held at zero until a slot frees" idiom AssemblyCradle's own
            // build cap already uses, rather than ever being force-woken past the limit.
            if (Kind == EnemyKind.Breaker && CountAwakeBreakersInArea(AreaIndex) >= BreakerMaxAwakePerArea)
                return;

            // MV-1238: the Tractor's own "at most 2 awake per area" — same held-at-cap idiom as the
            // Breaker's above.
            if (Kind == EnemyKind.Tractor && CountAwakeOfKindInArea(EnemyKind.Tractor, AreaIndex) >= TractorMaxAwakePerArea)
                return;

            // MV-1244: the Welder's own "at most 3 awake per area" — same held-at-cap idiom as the
            // Breaker/Tractor above.
            if (Kind == EnemyKind.Welder && CountAwakeOfKindInArea(EnemyKind.Welder, AreaIndex) >= WelderMaxAwakePerArea)
                return;

            Current = State.Alert;
            _stateTimer = 0f;
            SetTell(windupTell);

            // MV-1427: wake together - the whole squad wakes in the same call (Activate is idempotent).
            // MV-1658: a gate-break WAVE wake passes wakeSquad false - the squad's members each wake with their own tier's wave.
            if (wakeSquad && SquadOn) SquadTactics.WakeSquad(this);

            // MV-1228: the chain snaps the instant it actually wakes (never on a refused attempt above)
            // — the look ticket (MV-1231) owns the visual, this just fires the event.
            if (Kind == EnemyKind.Breaker) ChainSignals.EmitChainSnapped(this);
        }

        /// <summary>MV-1228: how many OTHER Breakers in <paramref name="areaIndex"/> are already awake
        /// right now — read by <see cref="Activate"/>'s own wake-limit gate. Walks the same field-wide
        /// <see cref="_active"/> registry <see cref="AwakeCount"/> already does, since there is no
        /// per-area robot registry to query instead.</summary>
        private static int CountAwakeBreakersInArea(int areaIndex)
        {
            int n = 0;
            for (int i = 0; i < _active.Count; i++)
            {
                RobotEnemy r = _active[i];
                if (r != null && r.Kind == EnemyKind.Breaker && r.IsAwake && r.AreaIndex == areaIndex) n++;
            }
            return n;
        }

        /// <summary>MV-1238: how many OTHER robots of <paramref name="kind"/> in <paramref name="areaIndex"/>
        /// are already awake right now — same registry walk as <see cref="CountAwakeBreakersInArea"/>,
        /// generalised since the Tractor is the second kind to need this (not folded into that one
        /// directly, to leave its own call site untouched).</summary>
        private static int CountAwakeOfKindInArea(EnemyKind kind, int areaIndex)
        {
            int n = 0;
            for (int i = 0; i < _active.Count; i++)
            {
                RobotEnemy r = _active[i];
                if (r != null && r.Kind == kind && r.IsAwake && r.AreaIndex == areaIndex) n++;
            }
            return n;
        }

        /// <summary>The beat itself: a pulsing tell (same idiom as <see cref="TickTelegraph"/>'s
        /// wind-up) so being spotted reads as legible rather than an instant switch, then straight
        /// into Chase — which reads <see cref="_sight"/> fresh on its very next tick, exactly as if
        /// it had walked into view instead of waking up already looking at him.</summary>
        private void TickAlert(float dt)
        {
            float t = Mathf.PingPong(_stateTimer * 6f, 1f);
            SetTell(Color.Lerp(idleTell, windupTell, t));

            if (_stateTimer >= alertTime)
            {
                Current = State.Chase;
                _stateTimer = 0f;
            }
        }

        /// <summary>A Grate Lurker's whole RATTLE/EMERGED/SUBMERGING cycle (MV-688) — timing owned by
        /// <see cref="LurkerCycle"/> (a pure static class, unit-tested directly); this only owns the
        /// one-time wake latch, sight/hit bookkeeping and the actual position warp on reappear. Runs
        /// unconditionally for <see cref="State.Submerged"/> — <see cref="_lurkerPhase"/> is what
        /// actually distinguishes the beat.</summary>
        private void TickLurkerSubmerged(float dt)
        {
            if (!_lurkerAwake)
            {
                // Same universal "dormant until seen" gate as TickDormant — the grate itself is this
                // Lurker's visible body while submerged, so seeing the grate is what wakes it. MV-966:
                // a Submerged Lurker outside Max's reach is parked (see TickDormant's own doc comment)
                // and this method never runs for it, so there is no separate "well behind" gate here
                // any more either.
                if (!AmbushWake.ShouldWake(IsOnScreen(), _sight.HasSight)) return;
                _lurkerAwake = true;
            }

            float dist = target != null ? Vector3.Distance(transform.position, target.position) : float.MaxValue;
            LurkerCycle.Phase before = _lurkerPhase;
            _lurkerPhase = LurkerCycle.Step(_lurkerPhase, ref _lurkerPhaseElapsed, dt,
                _lurkerAwake, dist, _lurkerHitsThisEmergence);

            if (_lurkerPhase != before) OnLurkerPhaseChanged(_lurkerPhase);
            if (_lurkerPhase == LurkerCycle.Phase.Emerged)
            {
                TickLurkerLunge(dt);
                TickLurkerContact(dt);
            }
        }

        /// <summary>The visible/audible beat at each cycle transition (MV-688) — visibility, the tell
        /// colour, and (arriving back at SUBMERGED) the actual reappear warp.</summary>
        private void OnLurkerPhaseChanged(LurkerCycle.Phase to)
        {
            // MV-757: the bar had no submerged term of its own — SetBodyVisible's Renderer sweep can
            // never reach it (it's a Canvas/CanvasRenderer), so it used to keep tracking an invisible
            // Lurker through every RATTLE/SUBMERGED beat. Tying it to IsDamageable is the same "only
            // EMERGED is a normal target" rule the body's own visibility already follows.
            _bar?.SetForceHidden(!IsDamageable);

            switch (to)
            {
                case LurkerCycle.Phase.Rattle:
                    SetTell(windupTell);
                    // MV-773: the grate's own bars shudder as this Lurker rises through them — the
                    // physical answer to TelegraphVfx's RATTLE ring, which already marks this ground.
                    GrateShudder.TriggerNear(transform.position);
                    break;

                case LurkerCycle.Phase.Emerged:
                    SetBodyVisible(true);
                    SetLurkerCollisionSolid(true);
                    _lurkerHitsThisEmergence = 0;
                    SetTell(idleTell);
                    break;

                case LurkerCycle.Phase.Submerged:
                    // Instant reposition, same idiom as TickTeleport's own reappear (MV-293) — the
                    // Blinker's flank MATHS don't apply to a fixed authored grate, but the mechanism
                    // (disable the controller, set the position, re-enable it) is the same one reused.
                    CharacterControllerSafety.SafeReposition(_cc,
                        RobotProofCover.ClampDestination(_cc, LurkerCycle.PickReappearGrate(_grateHome, _areaGrates, LurkerCycle.ReappearRadius)),   // MV-1501
                        "RobotEnemy.OnLurkerPhaseChanged");
                    _grateHome = transform.position;
                    SetBodyVisible(false);
                    SetLurkerCollisionSolid(false);
                    _lurkerHitsThisEmergence = 0;
                    break;
            }
        }

        /// <summary>MV-757: the ambush strike itself. <see cref="EnemyArchetype.MoveSpeed"/> was
        /// authored for the Lurker from the start but never read — this kind stayed put through its
        /// whole EMERGED window, which is what made it read as "does nothing". Closes on Max at that
        /// same authored speed, stopping just outside <see cref="contactRadius"/> so it arrives close
        /// enough for <see cref="TickLurkerContact"/> to land rather than walking through him. This is
        /// the one beat it ever moves in — it still never chases, and re-submerging (see
        /// <see cref="OnLurkerPhaseChanged"/>'s <see cref="LurkerCycle.Phase.Submerged"/> case) warps it
        /// straight back to its grate, so nothing here is a patrol.</summary>
        private void TickLurkerLunge(float dt)
        {
            if (target == null) return;

            Vector3 to = target.position - transform.position; to.y = 0f;
            float dist = to.magnitude;
            if (dist <= contactRadius) return;

            Vector3 dir = to / dist;
            float step = Mathf.Min(EffectiveMoveSpeed * dt, dist - contactRadius);
            if (step <= 0f) return;

            RotateToward(dir, dt);
            CharacterControllerMotion.SafeMove(_cc, dir * step); // MV-386
        }

        /// <summary>The Lurker's own "lunge-less quick melee" while EMERGED (MV-688) — same per-hit-
        /// cooldown idiom as <see cref="TickContactTouch"/>, but spends the archetype's own
        /// <see cref="contactDamage"/> (11, per the ticket) rather than <see cref="touchDamage"/>, and
        /// counts landed hits into <see cref="_lurkerHitsThisEmergence"/> — <see cref="LurkerCycle"/>'s
        /// own "up to 2 hits" early re-submerge cap. Named "contact" rather than "melee" because it is
        /// still a range check, not a swing — <see cref="TickLurkerLunge"/> (MV-757) is what closes the
        /// distance now, this just lands the hit once Max is inside it.</summary>
        private void TickLurkerContact(float dt)
        {
            _contactCooldownTimer -= dt;
            if (target == null || _contactCooldownTimer > 0f) return;

            Vector3 to = target.position - transform.position; to.y = 0f;
            if (to.magnitude > contactRadius) return;

            _contactCooldownTimer = EffectiveContactCooldown;
            _targetDamageable ??= target.GetComponent<IDamageable>();
            if (_targetDamageable != null && _targetDamageable.IsAlive)
            {
                _targetDamageable.TakeDamage(new DamageInfo(contactDamage, transform.position, to.normalized, _team));
                _lurkerHitsThisEmergence++;
            }
        }

        /// <summary>This robot's own intrinsic visibility intent (MV-688) — a Lurker is invisible while
        /// SUBMERGED/RATTLE (the grate itself stands in as its body) and visible while
        /// EMERGED/SUBMERGING; an Anglerfish fades by range. Defaults true for every kind that never
        /// calls <see cref="SetBodyVisible"/> at all.</summary>
        private bool _intrinsicBodyVisible = true;

        /// <summary>Shows/hides every renderer under this robot's body (MV-688). Cached on first use
        /// rather than in <see cref="Apply"/>/<see cref="ResetState"/>, since the body isn't built by
        /// <see cref="MaxWorlds.VFX.RobotRig"/> until after those run.
        ///
        /// MV-972: this is now the intrinsic HALF of this robot's own visibility — combined with the
        /// area gate's own verdict (<see cref="_zoneGateVisible"/>, set by <see cref="MapStaticBatchRoot.ApplyAreaGate"/>
        /// via <see cref="IZoneGatedActor.SetZoneGateVisible"/>) by <see cref="RefreshBodyVisibility"/>,
        /// rather than writing straight to <c>Renderer.enabled</c> here. Without this split, the area
        /// gate re-enabling this robot's renderers the moment its zone comes active would un-submerge a
        /// Lurker that gameplay had deliberately hidden, or restore an Anglerfish past its own fade
        /// range — the gate winning a fight neither side knows it's in.</summary>
        private void SetBodyVisible(bool visible)
        {
            _intrinsicBodyVisible = visible;
            RefreshBodyVisibility();
        }

        /// <summary>MV-972: the single point that actually writes <c>Renderer.enabled</c> for this
        /// robot's body — always <see cref="_intrinsicBodyVisible"/> AND <see cref="_zoneGateVisible"/>,
        /// so neither side of the split above can force a renderer on that the other wants off.</summary>
        private void RefreshBodyVisibility()
        {
            if (_bodyRenderers == null) _bodyRenderers = GetComponentsInChildren<Renderer>(includeInactive: true);
            bool visible = _intrinsicBodyVisible && _zoneGateVisible;
            for (int i = 0; i < _bodyRenderers.Length; i++)
                if (_bodyRenderers[i] != null) _bodyRenderers[i].enabled = visible;
        }

        private void TickChase(float dt)
        {
            if (target == null) { AcquireTarget(); return; }

            RetargetIfNeeded();

            TickBlockedByDestructibleCover(dt);

            // The destination is MEMORY, not Max. While it can see him the two are the same thing;
            // the moment it can't, this is where cover starts paying — it commits to a stale spot.
            Vector3 goal = _sight.Destination(target.position);
            Vector3 to = goal - transform.position;
            to.y = 0f;
            float dist = to.magnitude;   // to the GOAL — what "arrived" and "close enough to lunge" mean

            // MV-1427: squad goals - bodyguard (Bruiser/Heavy cover a shooter) outranks hold-for-the-volley.
            bool squadHold = false, squadGuard = false;
            if (SquadOn && _sight.HasSight)
            {
                if (SquadTactics.IsBodyguard(Kind))
                {
                    _bodyguardOf = SquadTactics.PickCharge(this, _bodyguardOf, target.position);
                    if (_bodyguardOf != null)
                    {
                        goal = SquadTactics.BodyguardPoint(_bodyguardOf.transform.position, target.position);
                        squadGuard = true;
                    }
                }
                if (!squadGuard && SquadTactics.IsChaser(Kind) && !SquadVolleyFired && SquadTactics.HasLiveRangedMate(this))
                {
                    _squadHoldTimer += dt;
                    if (_squadHoldTimer >= SquadTactics.HoldReleaseSeconds) SquadVolleyFired = true;
                    else
                    {
                        goal = SquadTactics.HoldGoal(transform.position, target.position, Uid);
                        squadHold = true;
                    }
                }
                if (squadHold || squadGuard)
                {
                    to = goal - transform.position; to.y = 0f;
                    dist = to.magnitude;
                }
            }

            // Blinker (MV-293): the one kind that cheats the distance instead of closing it. Checked
            // here, ahead of the ordinary chase, so a Blinker still out of melee range blinks rather
            // than plodding the rest of the way like a rusher.
            if (Kind == EnemyKind.Blinker && !squadHold)
            {
                _teleportTimer -= dt;
                if (_teleportTimer <= 0f && _sight.HasSight && dist > lungeRange)
                {
                    float sign = UnityEngine.Random.value < 0.5f ? 1f : -1f;
                    _teleportTarget = SquadOn
                        ? SquadTactics.BlinkBehindPoint(EnemyNavigation.Map, target.position, target.forward,
                            _cc != null ? _cc.radius : 0.5f)   // MV-1427: land 2.5 m behind Max
                        : BlinkerTeleport.FlankPoint(
                        target.position, transform.position, lungeRange * 0.85f, sign);
                    _teleportTarget = KeepLandingInArea(_teleportTarget);   // MV-1638
                    _teleportTarget = RobotProofCover.ClampDestination(_cc, _teleportTarget);   // MV-1542: resolve once, warn + land at the same point
                    Current = State.Teleport;
                    _stateTimer = 0f;
                    SetTell(windupTell);
                    SyncLandingWarning();   // MV-1542
                    return;
                }
            }

            // Skitter (MV-1224): a tiny phase-hopper, not a flanker — reuses Blinker's own
            // charge/teleport/land plumbing (TickTeleport doesn't know or care which kind set
            // _teleportTarget) but computes its landing with SkitterHop's own map-aware maths instead
            // of BlinkerTeleport's, and stops hopping once within lungeRange (1.2 m, the ticket's own
            // bite range) rather than Blinker's own lungeRange gate being about MELEE range generally —
            // the two just happen to be the same field for the same reason.
            else if (Kind == EnemyKind.Skitter)
            {
                _teleportTimer -= dt;
                if (_teleportTimer <= 0f && _sight.HasSight && dist > lungeRange)
                {
                    _skitterHopSign = -_skitterHopSign;
                    if (SkitterHop.TryResolveLanding(EnemyNavigation.Map, transform.position, target.position,
                            _skitterHopSign, _cc.radius, out Vector3 landing))
                    {
                        _teleportTarget = KeepLandingInArea(landing);   // MV-1638
                        Current = State.Teleport;
                        _stateTimer = 0f;
                        SetTell(windupTell);
                        return;
                    }

                    // No valid spot anywhere along the zig-zag (the ticket's own "skips the hop") —
                    // try again next cadence rather than stalling forever on this one failed attempt.
                    _teleportTimer = teleportCooldown;
                }
            }

            // Ask the level the way (YT-93). In the same room this is the goal itself and the chase is
            // the beeline it always was; from another room it is the next doorway, so a robot leaving
            // the shed walks out of the shed instead of into the side of it. The route is computed to
            // the goal it BELIEVES in, never to Max — a robot that could be routed to a player it
            // cannot see would be omniscient again, and cover would stop working (YT-83).
            // MV-447 cause 3: ask the map which room this robot's raw position is in, but route from
            // the hysteresis-settled answer, not the raw one — a robot straddling a zone boundary
            // flips the raw answer frame to frame, and the two rooms it flips between can route to
            // materially different waypoints.
            MapZone rawZone = EnemyNavigation.Map?.ZoneAt(transform.position.x, transform.position.z);
            string routedZoneId = _zoneHysteresis.Resolve(rawZone?.id, dt);
            Vector3 waypoint = EnemyNavigation.Waypoint(transform.position, goal, routedZoneId,
                UsesGridRoute(Kind), _zoneRouteBudget, dt);

            // MV-477 AC3: the un-fanned route point, so "reached the waypoint" means reached the
            // actual doorway/goal the level routed at, not wherever EnemyFormation happened to fan this
            // one robot toward.
            Vector3 routeWaypoint = waypoint;

            // Its own lane, so a pack arrives as a fan rather than a queue. The last leg is the
            // wide, flanker-aware fan onto the real goal; an earlier leg is a doorway, which gets
            // its own narrower fan (MV-449) — wide enough to break up the queue on approach,
            // narrow enough (and everyone, flankers included) to still funnel through the gap.
            // MV-493: compare rooms, not the waypoint position — with useZoneRoute on, ZoneRouteGrid
            // may substitute a cell-centre step even on the final leg (cover between here and the
            // goal, in the goal's own room), and a position comparison against `waypoint` reads that
            // as "not the last leg" and hands back the narrow doorway fan instead of the wide one.
            MapZone routedZone = EnemyNavigation.Map?.Zone(routedZoneId);
            MapZone goalZone = EnemyNavigation.Map?.ZoneAt(goal.x, goal.z);
            bool lastLeg = routedZone == null || goalZone == null || routedZone.id == goalZone.id;
            waypoint = lastLeg
                ? EnemyFormation.ApproachPoint(goal, transform.position, Uid)
                : EnemyFormation.ApproachPoint(waypoint, transform.position, Uid,
                    EnemyFormation.DoorwaySpread, EnemyFormation.DoorwayFullSpreadAt);

            Vector3 step = waypoint - transform.position;
            step.y = 0f;

            Vector3 dir = step.normalized;

            // MV-321: lean away from anything crowding this robot right now. EnemyFormation's fan
            // above only biases the GOAL each robot walks toward and collapses to zero on arrival —
            // it never looks at where the pack actually is, so robots sharing a lane bias still ended
            // up pressed shoulder-to-shoulder. This reacts to real neighbours instead.
            //
            // Computed and blended BEFORE the wall-slide below (MV-402), not after: a neighbour push
            // knows nothing about the wall, so blending it in last could hand back a direction with a
            // component into the wall the robot is currently rounding — and at a barrier several
            // robots converge on together, that is exactly what queued neighbours pushing back along
            // the wall face produced: every robot's along-wall progress cancelled by the one behind
            // it, the whole line reading as stuck against the barrier instead of routing around it.
            // MV-611: the old copy here was unconditional — every chaser copied the WHOLE field-wide
            // roster (residue included: concealed knots, garrison never looked at, stragglers run
            // past), then Push() ran its own magnitude pass a second time over that same full copy to
            // find the few that were actually close — O(n) work per chaser, O(n^2) total across the
            // field. _separationGrid is maintained incrementally (every active robot's own Update, not
            // just chasers) so this query only ever visits the 3x3 cell block around this robot — both
            // the scan AND Push()'s more expensive per-neighbour work below are bounded by local
            // density, not by how large the level's accumulated population has grown.
            Vector3 separation = SeparationPush();   // MV-1442: shared with every other moving state
            dir = EnemySeparation.Steer(dir, separation);

            // The lawn has cover in it (YT-68). Beelining (or being shoved by a crowded neighbour)
            // into a prop just presses against it, so while a wall is latched, walk along it and
            // round the corner instead — the last word on direction, so nothing steered in above it
            // can ever send this robot back into the wall it's already rounding. MV-447 causes 1/2:
            // see WallLatch's own doc comment for the limit cycle and same-frame race this replaced.
            dir = _wallLatch.Tick(dir, transform.position, dt, _preferSign);

            // MV-477: bound how often the route decision itself may flip. None of WallLatch,
            // ObstacleSteering or ZoneHysteresis above puts a commit window on their combined RESULT,
            // only on their own inputs — a hedge (collider, but deliberately off the Cover layer,
            // MV-400) slips through every one of those guards and flips `dir` outright as sight
            // flickers through the gap. Bypassed the instant this frame is a genuinely new decision
            // rather than a re-litigation of the current one: the route waypoint was just reached, or
            // a gate change/level reset invalidated the route since the last tick.
            int routeEpoch = EnemyNavigation.RouteEpoch;
            bool routeInvalidated = routeEpoch != _routeEpoch;
            _routeEpoch = routeEpoch;
            bool waypointReached = (routeWaypoint - transform.position).sqrMagnitude <= arriveRadius * arriveRadius;
            dir = _routeDwell.Resolve(dir, dt, forceImmediate: waypointReached || routeInvalidated);

            // Gunner/Launcher (MV-293): the answer to a ranged kind must never be "walk at it" — inside
            // its standoff band it backs off along the same line it was closing on, rather than
            // committing to melee range like everything else in the swarm.
            //
            // MV-447 cause 4: a bare `dist < standoffRange` threshold flipped `dir` by a full 180
            // degrees the instant dist crossed it, so a robot sitting exactly at standoffRange
            // alternated advance/retreat every frame by construction. Replaced with a band: back off
            // below the inner edge, close in above the outer edge, and inside the band hold position
            // (speed 0, still facing Max via `to`) — no distance now produces a frame-to-frame flip.
            // MV-1217: the Dreadnought holds its own 8 m standoff the same way, but never follows this
            // into Telegraph below — its threat is two independent shoulder turrets, ticked every frame
            // regardless of this body's own state (see TickBody's TickDreadnoughtTurrets), not a single
            // body-wide wind-up/commit cycle the way every other ranged kind's single weapon is.
            bool ranged = Kind == EnemyKind.Gunner || Kind == EnemyKind.Launcher || Kind == EnemyKind.Bolter
                          || Kind == EnemyKind.Dreadnought || Kind == EnemyKind.Orbital;
            bool inStandoffBand = false;
            bool retreating = false;
            if (ranged && standoffRange > 0f && _sight.HasSight)
            {
                if (dist < standoffRange * StandoffBackOffFraction)
                {
                    // MV-1504: the Bolter never retreats - inside its standoff it holds and fires like in the band.
                    if (Kind == EnemyKind.Bolter) { dir = to.normalized; inStandoffBand = true; }
                    else { dir = -dir; retreating = true; }
                }
                else if (dist <= standoffRange * StandoffCloseInFraction) { dir = to.normalized; inStandoffBand = true; }
            }

            // MV-715: Scrap Eel's shallow S-curve — a perpendicular wobble laid over the steered
            // direction, harder to lance through in a straight line. Applied after every steering
            // input above (formation, separation, wall latch, route dwell, standoff) so it never fights
            // any of them, and before FaceAndMove so it actually reaches movement/facing.
            if (Kind == EnemyKind.Rusher && Skin == ReefSkinTag)
            {
                Vector3 perp = new Vector3(-dir.z, 0f, dir.x);
                float wobble = Mathf.Sin((Time.time + Uid * 0.173f) * ScrapEelWobbleFrequency)
                               * ScrapEelWobbleAmplitude;
                dir = (dir + perp * wobble).normalized;
            }
            // MV-715: Salvage Crab's sideways approach — a fixed per-instance lateral bias standing in
            // for the "charges sideways" tell, since MV-428 already removed the Bruiser's lunge (see
            // SalvageCrabSidewaysBias's own doc comment for why there is no dash left to redirect).
            else if (Kind == EnemyKind.Bruiser && Skin == ReefSkinTag)
            {
                Vector3 perp = new Vector3(-dir.z, 0f, dir.x);
                float sign = (Uid & 1) == 0 ? 1f : -1f;
                dir = (dir + perp * sign * SalvageCrabSidewaysBias).normalized;
            }

            bool hunting = !_sight.HasSight;
            float speed = EffectiveMoveSpeed;

            // MV-434: a non-lunging kind (Bruiser/Heavy/Brute/Sludger) presses against its engaged
            // target rather than pushing through it — stop closing once already at the body-
            // separation distance, but keep facing it (FaceAndMove below still runs) and keep
            // TickContactTouch running so its cooldown keeps ticking while it stands in contact.
            // MV-1105: capped at contactRadius too — MinBodyDistance is pure collider geometry
            // (ColliderRadius + PlayerRadius + margin) with no idea what this kind's own contactRadius
            // is, and for the Sludger (contactRadius 1.0 m, MinBodyDistance ~1.1 m) that let it halt
            // just OUTSIDE the range TickContactTouch needs to ever land a hit — parked a few
            // centimetres short of its own attack, forever. Every other touch kind already authors
            // contactRadius above its own MinBodyDistance, so this is a no-op change for them.
            if (!LungesAsKind(Kind) && dist <= Mathf.Min(MinBodyDistance, contactRadius)) speed = 0f;

            // MV-447 cause 4: holding in the standoff band means standing still, not creeping — `dir`
            // is already the face-Max direction set above, so this only zeroes the move.
            if (inStandoffBand)
            {
                if (Kind == EnemyKind.Orbital)
                {
                    // MV-1344: ORBITAL "circles slowly" inside its 7-9 m standoff band instead of
                    // standing still: a tangent around Max at a fraction of its walk speed.
                    Vector3 radial = to.normalized;
                    float sign = (Uid & 1) == 0 ? 1f : -1f;
                    dir = new Vector3(-radial.z, 0f, radial.x) * sign;
                    speed *= OrbitalCircleSpeedFraction;
                }
                else speed = 0f;
            }

            // MV-1427: hold the post (MV-1504: a Bolter never backs off) and stop on the
            // bodyguard point rather than shuffling off it.
            if (SquadOn && _hasPost)
            {
                TickPostHold(ref dir, ref speed, ref retreating);
                if (speed > 0.01f) dir = EnemySeparation.Steer(dir, separation);   // MV-1442: walking back to the post
            }
            if (squadGuard) speed = dist <= 0.3f ? 0f : EffectiveMoveSpeed;   // keep walking in past the touch-kind stop

            bool standingStill = speed <= 0.01f;
            FaceAndMove(dir, hunting ? speed * searchSpeedScale : speed, dt);

            // MV-1442: a robot standing in its standoff band or on its post is shoved clear of a crowd (the
            // post by at most 1.0 m; it walks back once clear). A touch kind pressed against Max is left to
            // ClampBodySeparation below, so it does not jitter off its contact.
            if (standingStill && (inStandoffBand || (SquadOn && _hasPost)))
                NudgeApart(dt, separation, SquadOn && _hasPost ? _postPos : (Vector3?)null, 1.0f);

            // MV-434: whatever FaceAndMove just did, this robot's centre may never end the tick
            // closer to Max's CURRENT position than MinBodyDistance — Physics.IgnoreCollision (see
            // EnemySpawner.LetThePlayerThrough) leaves nothing else to stop it. Measuring against
            // Max's live position, not the stale goal above, is what lets a robot standing its
            // ground get shoved aside as Max walks into it, rather than ever pinning him.
            ClampBodySeparation();

            // MV-1427: a chaser holding for the volley never commits - it only circles.
            if (squadHold) return;

            // Is it getting anywhere? Seeing Max is a new spot to walk to, so the clock starts again.
            //
            // It reached the spot, or it has stopped getting closer to it. Either way it is now
            // standing somewhere Max isn't, and it has to admit that.
            //
            // "Stopped getting closer" — not "hasn't seen him for a while", which is what this used to
            // ask (YT-93). Every robot is now born out of sight of Max, in a shed on the other side of
            // the yard, so it had never seen him and the clock was already running: it gave up two and
            // a half seconds into a thirty-second walk, every time, and stood there spinning in the
            // shed. That is the pile-up the playtest found. A robot that is still closing has not lost
            // anything and does not stop; one grinding on a fence gets nowhere and does.
            // MV-1115: a touch kind standing IN CONTACT needs no line of sight to keep hitting — the
            // sight-driven give-up below is a decision about CHASING, and there is nothing left to
            // chase once it has already arrived. Measured against the real target position (same
            // calc TickContactTouch itself uses), not `dist`, which is to the sight-memory GOAL and
            // can read "arrived" or "stalled" for reasons that have nothing to do with touching Max —
            // a bush between the two eye points, or the other Brute's own body, fails the sight test
            // every frame while both stand pressed against him. Without this, PursuitStall.TickHunting
            // (searchTime past minHuntTime, neither of which cares about range) flips the robot to
            // State.Search, which never calls TickContactTouch again — so a robot that never stopped
            // touching Max stands there landing nothing until sight clears.
            Vector3 toTargetNow = target.position - transform.position; toTargetNow.y = 0f;
            bool touchKind = !LungesAsKind(Kind);
            bool inContactNow = touchKind && toTargetNow.magnitude <= contactRadius;

            if (_sight.HasSight)
            {
                _pursuitStall.NoteSightHeld();
            }
            else if (!inContactNow && _pursuitStall.TickHunting(dist, dt, arriveRadius, searchTime, minHuntTime))
            {
                Current = State.Search;
                _stateTimer = 0f;
                SetTell(idleTell);
                return;
            }

            // MV-428 Change 1: Bruiser/Heavy/Brute never wind up at all any more — "a wardrobe should
            // not leap". They just keep walking and hit on a cooldown the instant they're in touch
            // range, checked every Chase tick rather than through a Telegraph/Lunge/Recover cycle
            // that no longer has a tell worth keeping for this kind.
            if (touchKind)
            {
                TickContactTouch(dt);
                return;
            }

            // Only wind up at something you can actually SEE. Without this a robot lunges at the
            // tree Max is standing behind, which looks broken and is free damage for the player.
            //
            // A ranged kind also withholds the wind-up until it has actually opened its standoff gap
            // (MV-293) — without this check it "retreats" for exactly one frame and then fires from
            // point-blank anyway, since Telegraph holds position and dist <= lungeRange was already
            // true before it took that one step back.
            // MV-707: the Cart Charger's own "cannot charge while in sludge" — checked only for this
            // kind, since it's the only one this rule was ever authored for.
            if (Kind == EnemyKind.Charger && MapSlowZones.Instance.SpeedMultiplierAtMover(transform.position, _pivotAboveFeet) < 1f)
                return;

            // MV-1480: a hit-held robot may not START a melee lunge/charge/ram until the hold ends.
            if (IsHitHeld && (Kind == EnemyKind.Rusher || Kind == EnemyKind.Blinker
                || Kind == EnemyKind.Charger || Kind == EnemyKind.Breaker)) return;

            // MV-1228: the Breaker picks one of its two attacks by range, chosen here rather than
            // falling into the generic single-attack gate below. Punch (close, <= 2.2 m) and ram
            // (6-12 m band) are mutually exclusive by range, so distance alone decides; both still need
            // clear sight, same as every other kind's commit. dist is measured to the GOAL (see this
            // method's own opening comment), same quantity every other commit check below reads.
            if (Kind == EnemyKind.Breaker)
            {
                if (_sight.HasSight && dist <= BreakerPunchRange)
                {
                    _breakerIsRam = false;
                    Current = State.Telegraph;
                    _stateTimer = 0f;
                    SetTell(windupTell);
                }
                else if (_sight.HasSight && dist >= BreakerRamMinRange && dist <= lungeRange)
                {
                    _breakerIsRam = true;
                    Current = State.Telegraph;
                    _stateTimer = 0f;
                    SetTell(windupTell);
                }
                return;
            }

            // MV-1217: the Dreadnought never enters Telegraph/Lunge at all — its turrets fire
            // independently of this body's own state (see TickBody's TickDreadnoughtTurrets), so there
            // is no single body-wide commit for it to walk into here the way every other ranged kind
            // (whose ONE weapon IS the body's commit) does.
            if (Kind != EnemyKind.Dreadnought && Kind != EnemyKind.Orbital && _sight.HasSight && dist <= lungeRange && !retreating
                && !(_teleportLocked && IsGenericRangedKind))   // MV-1503: no new ranged wind-up during the lose-lock
            {
                // MV-428 Change 2: Rusher/Blinker must hold an attack token to commit. Without one, a
                // robot just keeps closing and pressuring at normal move speed (exactly what the
                // FaceAndMove call above this frame already did) and tries again next tick — it takes
                // a token the instant one frees rather than queueing for a specific turn.
                bool needsToken = NeedsAttackToken(Kind);
                if (needsToken && !LungeTokenPool.TryAcquire(EffectiveLungeTokenCap)) return;

                _holdsAttackToken = needsToken;
                Current = State.Telegraph;
                _stateTimer = 0f;
                SetTell(windupTell);   // visual tell: dodge window opens
            }
        }

        /// <summary>MV-1427 "hold the post": with sight of Max the robot stays within 1.5 m of its post (walks
        /// back if it drifts past 1 m, stands and faces Max otherwise); without sight it chases normally
        /// until it regains sight, and walks home once Max is beyond its weapon range.</summary>
        private void TickPostHold(ref Vector3 dir, ref float speed, ref bool retreating)
        {
            if (!_postSet) { _postPos = transform.position; _postSet = true; }
            Vector3 toMax = target.position - transform.position; toMax.y = 0f;

            Vector3 toPost = _postPos - transform.position; toPost.y = 0f;
            float d = toPost.magnitude;
            if (_sight.HasSight)
            {
                retreating = false;
                if (d > SquadTactics.PostSettleMeters) dir = toPost / d;
                else { dir = toMax.sqrMagnitude > 1e-4f ? toMax.normalized : dir; speed = 0f; }
            }
            else if (toMax.magnitude > lungeRange && d > 0.3f)
            {
                dir = toPost / d;
            }
        }

        /// <summary>Whether <paramref name="kind"/> still telegraphs and commits to a Lunge (MV-428).
        /// False for Bruiser/Heavy/Brute, which lose the state entirely — see <see cref="TickChase"/>
        /// and <see cref="TickContactTouch"/>. MV-705's Sludger joins them — "melee on a timer, no
        /// lunge" per its own ticket.</summary>
        private static bool LungesAsKind(EnemyKind kind) =>
            kind != EnemyKind.Bruiser && kind != EnemyKind.Heavy && kind != EnemyKind.Brute
                                       && kind != EnemyKind.Sludger;

        /// <summary>Whether <paramref name="kind"/> routes around this zone's own cover instead of
        /// beelining across it (MV-476) — the touch-damage archetypes only: Rusher, Bruiser, Heavy,
        /// Brute. Gunner and Launcher keep their standoff steering and Blinker keeps its teleport-flank
        /// steering unchanged — the ticket's scope names all three "ranged" and explicitly excludes
        /// them, even though Blinker eventually melees once it lands.</summary>
        private static bool UsesGridRoute(EnemyKind kind) =>
            kind == EnemyKind.Rusher || kind == EnemyKind.Bruiser
                                      || kind == EnemyKind.Heavy || kind == EnemyKind.Brute;

        /// <summary>Whether <paramref name="kind"/> is gated by <see cref="LungeTokenPool"/> (MV-428
        /// Change 2) — only the two kinds that keep the raw dash: Rusher and Blinker. Gunner/Launcher
        /// also reach <see cref="State.Telegraph"/>/<see cref="State.Lunge"/> but are explicitly out
        /// of scope ("they never lunged" — the ticket means never committed a melee dash) and stay
        /// uncapped.</summary>
        private static bool NeedsAttackToken(EnemyKind kind) =>
            kind == EnemyKind.Rusher || kind == EnemyKind.Blinker;

        /// <summary>MV-1379: a melee (grid-routed touch) robot chasing Max whose path is blocked by a
        /// destructible cover piece hits that piece with its normal attack until it breaks, then resumes
        /// the chase. Applies ONLY when all three hold: the piece intersects the straight segment
        /// robot -&gt; Max; the robot is within <see cref="CoverBreakRange"/> of the piece; and the
        /// robot's distance to Max has not decreased for <see cref="CoverBreakStallSeconds"/>. Never
        /// targets cover in any other case. Called from both <see cref="TickChase"/> and
        /// <see cref="TickSearch"/> — a piece that breaks Max's sight sends the robot to Search, and the
        /// hit must keep landing there; once the piece is gone <see cref="TickSearch"/>'s own sight
        /// check returns it to Chase.</summary>
        private void TickBlockedByDestructibleCover(float dt)
        {
            if (!UsesGridRoute(Kind) || target == null) return;

            _coverBreakHitTimer -= dt;

            Vector3 to = target.position - transform.position; to.y = 0f;
            float dist = to.magnitude;
            if (dist < _coverBreakBestDist - CoverBreakProgressEpsilon)
            {
                _coverBreakBestDist = dist;
                _coverBreakStallTimer = 0f;
                return;
            }

            _coverBreakStallTimer += dt;
            if (_coverBreakStallTimer < CoverBreakStallSeconds || _coverBreakHitTimer > 0f) return;

            DestructibleCover piece = DestructibleCover.FindBlocking(transform.position, target.position, CoverBreakRange);
            if (piece == null) return;

            _coverBreakHitTimer = EffectiveContactCooldown;
            piece.TakeDamage(new DamageInfo(touchDamage, transform.position, to.sqrMagnitude > 1e-6f ? to.normalized : transform.forward, _team));

            if (!piece.IsAlive)
            {
                // The way is open: forget the stall so the chase gets a fresh 1 s of grace.
                _coverBreakBestDist = float.MaxValue;
                _coverBreakStallTimer = 0f;
            }
        }

        /// <summary>Bruiser/Heavy/Brute's whole attack (MV-428 Change 1): no wind-up, no commit — just
        /// <see cref="touchDamage"/> on <see cref="EffectiveContactCooldown"/> while standing within
        /// <see cref="contactRadius"/> of Max, ticked every Chase frame regardless of range so the
        /// cooldown keeps counting down while it's still closing.</summary>
        private void TickContactTouch(float dt)
        {
            _contactCooldownTimer -= dt;
            if (target == null || _contactCooldownTimer > 0f) return;

            Vector3 to = target.position - transform.position; to.y = 0f;
            if (to.magnitude > contactRadius) return;

            _contactCooldownTimer = EffectiveContactCooldown;
            _targetDamageable ??= target.GetComponent<IDamageable>();
            if (_targetDamageable != null && _targetDamageable.IsAlive)
            {
                _targetDamageable.TakeDamage(
                    new DamageInfo(touchDamage, transform.position, to.normalized, _team));
            }
        }

        /// <summary>
        /// It has lost him. It stands where it last had him and casts about, and it does NOT get to
        /// walk to wherever he really is — that would be the omniscience this ticket removed, wearing
        /// a different name. Contact is broken until Max shows himself again.
        ///
        /// This is the beat the loop was missing. Duck behind the tree, the pack commits to an empty
        /// patch of lawn, your health starts trickling back (YT-80's out-of-combat regen), and you
        /// choose when to re-engage. Pressure, relief, pressure.
        /// </summary>
        private void TickSearch(float dt)
        {
            if (target == null) { AcquireTarget(); return; }

            TickBlockedByDestructibleCover(dt);

            if (_sight.HasSight)
            {
                Current = State.Chase;     // there he is
                _stateTimer = 0f;
                return;
            }

            // MV-1115: contact needs no line of sight in Search either — same rule as TickChase's own
            // comment. The Chase-side fix keeps a touch kind from ever being routed into Search while
            // already in contact, but this covers it belt-and-suspenders if Search is ever reached by
            // some other path while still touching him.
            if (!LungesAsKind(Kind))
            {
                Vector3 to = target.position - transform.position; to.y = 0f;
                if (to.magnitude <= contactRadius) TickContactTouch(dt);
            }

            // Scan: turn on the spot so it reads as looking rather than as a statue someone left.
            // Gravity is applied for every state at the end of Update — don't do it twice here.
            transform.Rotate(Vector3.up, 70f * dt, Space.World);
        }

        private void TickTelegraph(float dt)
        {
            // Wind-up: hold, face the target, do not move — this is the dodge window.
            //
            // Only re-aim while it can still SEE him. Duck behind the tree mid-wind-up and the robot
            // keeps the angle it committed to, rather than tracking you through solid timber — which
            // is what it did before, and which quietly made cover useless in the one moment it
            // mattered most.
            if (target != null && _sight.HasSight)
            {
                Vector3 to = target.position - transform.position; to.y = 0f;
                if (to.sqrMagnitude > 0.001f)
                    RotateToward(to.normalized, dt);
            }
            // Pulse the tell so the wind-up reads.
            float t = Mathf.PingPong(_stateTimer * 6f, 1f);
            SetTell(Color.Lerp(idleTell, windupTell, t));

            // MV-1228: the Breaker's punch tells for 0.6 s, its ram for the shared telegraphTime (0.9 s,
            // the same field the ram reuses from the Charger's own mechanism) — every other kind reads
            // telegraphTime unconditionally, since _breakerIsRam is meaningless for them.
            float effectiveTelegraphTime =
                (Kind == EnemyKind.Breaker && !_breakerIsRam) ? BreakerPunchTelegraphSeconds : telegraphTime;

            if (_stateTimer >= effectiveTelegraphTime)
            {
                _lungeDir = transform.forward;
                _dealtThisLunge = false;
                _breakerRamSentinelsHit.Clear();
                if (SquadOn) SquadTactics.NotifyFired(this);   // MV-1427: a ranged robot's commit IS its shot
                Current = State.Lunge;
                _stateTimer = 0f;
                SetTell(windupTell);
            }
        }

        /// <summary>What "commit to the attack" means for this kind (MV-293) — a melee dash for
        /// everything that closes to contact range, or the Gunner/Launcher's ranged payoff for the two
        /// kinds that don't. Same state, same Telegraph→Lunge→Recover shape; only the middle beat
        /// differs, which is what keeps a second and third ranged kind cheap to add later.</summary>
        private void TickLunge(float dt)
        {
            switch (Kind)
            {
                case EnemyKind.Gunner: TickBeam(dt); break;
                case EnemyKind.Launcher: TickMissileFire(dt); break;
                case EnemyKind.Bolter: TickBolt(dt); break;
                case EnemyKind.Turret: TickGlobFire(dt); break;
                case EnemyKind.Charger: TickCharge(dt); break;
                case EnemyKind.Tractor: TickPull(dt); break;
                // MV-1228: the Breaker's ram reuses the Charger's own TickCharge wholesale; its punch is
                // its own, separate one-tick strike (TickBreakerPunch), never a moving lunge.
                case EnemyKind.Breaker: if (_breakerIsRam) TickCharge(dt); else TickBreakerPunch(dt); break;
                default:               TickMeleeLunge(dt); break;
            }
        }

        private void TickMeleeLunge(float dt)
        {
            CharacterControllerMotion.SafeMove(_cc, _lungeDir * lungeSpeed * dt); // MV-386
            if (!_dealtThisLunge) TryContactDamage();
            // MV-434: contact damage above reads the real, possibly-overlapping position the dash
            // just reached — the clamp only settles where the robot ends the TICK, so a lunge's
            // hit is never lost to it. Same clamp as TickChase, so a lunge ends against Max's body
            // rather than inside it.
            ClampBodySeparation();
            if (_stateTimer >= lungeTime) EnterRecover();
        }

        /// <summary>The Cart Charger's ram (MV-707): straight-line at <see cref="lungeSpeed"/> along
        /// <see cref="_lungeDir"/> — locked at the end of the telegraph and never re-aimed, same as
        /// every other melee kind's commit. Two ways this differs from <see cref="TickMeleeLunge"/>:
        /// landing the hit on Max STOPS the charge right there (<see cref="EnterRecover"/> immediately,
        /// rather than riding out the rest of <see cref="lungeTime"/>), and a wall/cover/deck-column hit
        /// ends it differently too — <see cref="HandleWallContact"/> already left <see cref="Current"/>
        /// pointed at <see cref="State.Recover"/> and started the stun by the time <see cref="SafeMove"/>
        /// returns, so the early-return below is what stops this tick from also processing a Lunge that
        /// has already ended underneath it.</summary>
        private void TickCharge(float dt)
        {
            CharacterControllerMotion.SafeMove(_cc, _lungeDir * lungeSpeed * dt); // MV-386
            if (Current != State.Lunge) return;   // a wall/cover hit already ended the charge, mid-move

            if (!_dealtThisLunge)
            {
                TryContactDamage();
                if (_dealtThisLunge) { EnterRecover(); return; }  // hit Max -- stop right there
            }

            ClampBodySeparation();
            if (_stateTimer >= lungeTime) EnterRecover();   // travelled the full committed distance
        }

        /// <summary>The Breaker's press-punch (MV-1228): a stationary one-tick strike — nothing moves
        /// here, unlike <see cref="TickCharge"/>; the body already held position throughout Telegraph.
        /// Always resolves exactly once (there is nothing left to re-check next tick), then straight to
        /// Recover — the punch's own "at most once every 1.8 s" cadence is the whole
        /// Telegraph+Lunge+Recover cycle (0.6 + ~0 + 1.2 = 1.8 s), not a separate cooldown timer.</summary>
        private void TickBreakerPunch(float dt)
        {
            ResolveBreakerPunchHit();
            EnterRecover();
        }

        /// <summary>The punch's own 2.5 m-radius, 90 deg arc in front of the robot's CURRENT facing
        /// (<see cref="BreakerPunchArcRadius"/>/<see cref="BreakerPunchArcHalfAngleDegrees"/>) — against
        /// Max (damage + a forced-move shove) and every live <see cref="Sentinel"/> standing in it
        /// (damage only, no knockback), same "Max and every live Sentinel are checked" idiom
        /// <see cref="CorrosiveGlob"/>'s own area-of-effect landing already uses.</summary>
        private void ResolveBreakerPunchHit()
        {
            Vector3 forward = transform.forward;

            if (target != null)
            {
                Vector3 to = target.position - transform.position; to.y = 0f;
                if (to.magnitude <= BreakerPunchArcRadius &&
                    Vector3.Angle(forward, to) <= BreakerPunchArcHalfAngleDegrees)
                {
                    _targetDamageable ??= target.GetComponent<IDamageable>();
                    if (_targetDamageable != null && _targetDamageable.IsAlive)
                    {
                        _targetDamageable.TakeDamage(
                            new DamageInfo(BreakerPunchDamage, transform.position, to.normalized, _team));
                        ApplyBreakerKnockbackToPlayer(target, to.normalized, BreakerPunchKnockbackDistance);
                    }
                }
            }

            IReadOnlyList<Sentinel> sentinels = Sentinel.Active;
            for (int i = 0; i < sentinels.Count; i++)
            {
                Sentinel s = sentinels[i];
                if (s == null || !s.IsAlive) continue;
                Vector3 toSentinel = s.transform.position - transform.position; toSentinel.y = 0f;
                if (toSentinel.magnitude > BreakerPunchArcRadius ||
                    Vector3.Angle(forward, toSentinel) > BreakerPunchArcHalfAngleDegrees) continue;
                s.TakeDamage(new DamageInfo(BreakerPunchDamage, transform.position, toSentinel.normalized, _team));
            }
        }

        /// <summary>Leave Telegraph/Lunge for Recover, handing back this robot's attack token
        /// (MV-428) if it's holding one — the release side of <see cref="LungeTokenPool"/>'s
        /// acquire in <see cref="TickChase"/>. A no-op for every kind that never needed a token
        /// (<see cref="_holdsAttackToken"/> is false for them), so this is safe to call from every
        /// Lunge variant unconditionally.</summary>
        private void EnterRecover()
        {
            if (_holdsAttackToken)
            {
                LungeTokenPool.Release();
                _holdsAttackToken = false;
            }
            Current = State.Recover;
            _stateTimer = 0f;
            SetTell(idleTell);
        }

        /// <summary>Gunner's laser (MV-293): <see cref="_lungeDir"/> was locked the instant the
        /// telegraph ended (<see cref="TickTelegraph"/> re-aims live only up to that point) — this
        /// state never re-aims, it only checks whether the target is still standing in the beam it
        /// already committed to, and whether anything now blocks it. <see cref="contactDamage"/> is
        /// applied as damage PER SECOND while both hold, not as a single hit.</summary>
        private void TickBeam(float dt)
        {
            if (target != null && _sight.HasSight &&
                CombatLevel.SameLevel(EnemyNavigation.Map, transform.position, target.position) &&
                BeamGeometry.Hits(transform.position, _lungeDir, lungeRange, contactRadius, target.position))
            {
                _targetDamageable ??= target.GetComponent<IDamageable>();
                if (_targetDamageable != null && _targetDamageable.IsAlive)
                {
                    // MV-1601: Max takes a percentage of his max health per second; Sentinels/allies keep the fixed DPS.
                    float dps = _targetDamageable is PlayerHealth ph
                        ? ph.Max * EnemyArchetype.GunnerBeamPercentOfMaxPerSecond
                        : contactDamage;
                    _targetDamageable.TakeDamage(new DamageInfo(
                        dps * RangedDamageMultiplier * dt, transform.position, _lungeDir, _team));
                }
            }

            if (_stateTimer >= lungeTime) EnterRecover();
        }

        /// <summary>Launcher's homing missile (MV-293): fired once, on the first tick of the state —
        /// <see cref="_dealtThisLunge"/> is the same "already acted this cycle" flag the melee lunge
        /// uses to gate its contact damage to a single hit, reused here to gate the launch to one shot.
        /// The rest of the state is just the release beat before Recover.</summary>
        private void TickMissileFire(float dt)
        {
            if (!_dealtThisLunge)
            {
                _dealtThisLunge = true;
                // MV-944: a Launcher on the other combat level from its own target never fires at all —
                // the missile only ever homes on the target it launched at, so refusing to launch is the
                // whole fix.
                _salvoSecondFired = false;
                if (target != null && CombatLevel.SameLevel(EnemyNavigation.Map, transform.position, target.position))
                    HomingMissile.Fire(transform.position, target, lungeSpeed, contactDamage * RangedDamageMultiplier, contactRadius, BrightShots);
            }
            // MV-1428: City salvo — from area 10 a Launcher follows its first missile with a second 0.25 s later.
            else if (!_salvoSecondFired && HostileShotLook.SalvoApplies(BrightShots, AreaIndex) &&
                     _stateTimer >= HostileShotLook.SalvoGapSeconds)
            {
                _salvoSecondFired = true;
                if (target != null && CombatLevel.SameLevel(EnemyNavigation.Map, transform.position, target.position))
                    HomingMissile.Fire(transform.position, target, lungeSpeed, contactDamage * RangedDamageMultiplier, contactRadius, true);
            }

            if (_stateTimer >= lungeTime) EnterRecover();
        }

        /// <summary>Bolter's straight-line bolt (MV-539, retargeting fixed MV-622): fired once, on the
        /// first tick of the state — the same "already acted this cycle" gate <see cref="TickMissileFire"/>
        /// uses to gate its own launch to one shot. Aimed at <see cref="target"/>, the MV-362 retargeting
        /// rule's own current answer — the engaged Sentinel or captured robot while
        /// <see cref="_engagedSentinel"/>/<see cref="_engagedCapturedRobot"/> is set, Max otherwise —
        /// exactly like every other kind's ranged fire already follows it.</summary>
        private void TickBolt(float dt)
        {
            if (!_dealtThisLunge)
            {
                _dealtThisLunge = true;
                // MV-944: same rule as TickMissileFire — a Bolter never fires at a target on the other
                // combat level.
                if (target != null && CombatLevel.SameLevel(EnemyNavigation.Map, transform.position, target.position))
                    BolterBolt.Fire(transform.position, target, lungeSpeed, lungeRange, contactRadius);
            }

            if (_stateTimer >= lungeTime) EnterRecover();
        }

        /// <summary>The Pipe Turret's corrosive lob (MV-691): fired once, on the first tick of the
        /// state — the same "already acted this cycle" gate <see cref="TickMissileFire"/>/<see cref="TickBolt"/>
        /// use to gate their own launch to one shot. <see cref="lungeSpeed"/> doubles as the glob's
        /// flight speed and <see cref="contactRadius"/> as its splash radius (same idiom
        /// <see cref="TickMissileFire"/> already uses); the puddle size/lifetime are the ticket's own
        /// authored 1.5 m / 3 s, not read off the archetype since nothing else needs them.</summary>
        private void TickGlobFire(float dt)
        {
            if (!_dealtThisLunge)
            {
                _dealtThisLunge = true;
                // MV-944: same rule as TickMissileFire/TickBolt — a Turret never lobs at a target on the
                // other combat level.
                if (target != null && CombatLevel.SameLevel(EnemyNavigation.Map, transform.position, target.position))
                {
                    CorrosiveGlob.Fire(transform.position, target, lungeSpeed, (contactDamage <= 0f ? GlobDamage : contactDamage) * RangedDamageMultiplier,
                        contactRadius, GlobPuddleRadius, GlobPuddleDuration, BrightShots);
                }
            }

            if (_stateTimer >= lungeTime) EnterRecover();
        }

        /// <summary>The glob's splash damage (MV-691's authored 10) — kept off the archetype table
        /// (unlike <see cref="Launcher"/>'s splash, which reuses <see cref="contactDamage"/>) since the
        /// Turret's own <see cref="EnemyArchetype.ContactDamage"/> is deliberately 0 ("no contact
        /// damage" — it never gets close enough to touch Max), so <see cref="TickGlobFire"/> falls back
        /// to this authored constant instead of firing a harmless 0-damage glob.</summary>
        private const float GlobDamage = 10f;

        private const float GlobPuddleRadius = 1.5f;
        private const float GlobPuddleDuration = 3f;

        /// <summary>The Tractor's haul (MV-1238): re-applies <see cref="MaxWorlds.Player.PlayerController.ApplyForcedMove"/>
        /// toward this robot's OWN live position every single tick, rather than firing one committed
        /// move the way <see cref="ApplyBreakerKnockbackToPlayer"/> does — the ticket's own "re-applied
        /// each tick toward the Tractor". <see cref="_sight"/> is a fresh per-tick
        /// <see cref="MaxWorlds.Arena.LineOfSight"/> read (<see cref="Perception.Tick"/> sets
        /// <c>HasSight</c> unconditionally every call, no debounce), so a wall/solid cover stepping into
        /// the line stops the pull on the very tick it breaks — the ticket's own "snaps the line at
        /// once" — rather than riding out the rest of <see cref="lungeTime"/>. Glass is never on
        /// <see cref="MaxWorlds.Arena.CoverLayer"/> (<see cref="MaxWorlds.Arena.Map.MapRuntime"/>'s own
        /// <c>SeeThrough</c> exemption), so it never breaks sight and never breaks the pull either —
        /// the ticket's own "do not re-raise". A Sentinel is never pulled: it carries no
        /// <see cref="MaxWorlds.Player.PlayerController"/>, so the <c>TryGetComponent</c> below simply
        /// never finds one to move.</summary>
        private void TickPull(float dt)
        {
            if (target != null && target.TryGetComponent(out PlayerController player))
            {
                bool canPull = _sight.HasSight &&
                    CombatLevel.SameLevel(EnemyNavigation.Map, transform.position, target.position);

                if (canPull)
                {
                    Vector3 towardSelf = transform.position - target.position; towardSelf.y = 0f;
                    if (towardSelf.sqrMagnitude > 0.0001f)
                    {
                        player.ApplyForcedMove(towardSelf.normalized * lungeSpeed, dt, ForcedMoveSource.Pull);
                    }
                }
                else
                {
                    player.ClearForcedMove();
                }
            }

            if (_stateTimer >= lungeTime) EnterRecover();
        }

        // --- MV-1244: Welder repair -----------------------------------------------------------

        /// <summary>The Welder's own cradle, right now — null while idle (nothing in range needs it).
        /// Last-set value only, same "meaningless outside the relevant state" footing as
        /// <see cref="ReplicatorSeekTarget"/>; read by <see cref="MaxWorlds.VFX.RobotRig"/> to draw the
        /// repair beam.</summary>
        public AssemblyCradle WelderRepairTarget { get; private set; }

        /// <summary>The Welder's own airlock, right now (MV-1312) — null whenever it isn't mid-cut.
        /// Last-set value only, same "meaningless outside the relevant state" footing as
        /// <see cref="WelderRepairTarget"/>; read by <see cref="MaxWorlds.VFX.RobotRig"/> to draw the
        /// (reused) beam.</summary>
        public AirlockPanel WelderCutTarget { get; private set; }

        /// <summary>MV-1312: how close Max must be to a READY airlock for a cradle-less Welder to start
        /// cutting it — the ticket's own "when Max is within 12 m of a READY airlock".</summary>
        private const float WelderCutMaxRangeFromMax = 12f;

        /// <summary>MV-1312: how close the Welder itself must close to the airlock before the 2 s beam
        /// starts counting — the ticket's own "walks to within 3 m of that airlock".</summary>
        private const float WelderCutArriveRange = 3f;

        /// <summary>MV-1312: the ticket's own beam duration, "beams it for 2 s".</summary>
        private const float WelderCutSeconds = 2f;

        /// <summary>Seconds into the current <see cref="WelderCutTarget"/>'s beam so far — only counts
        /// once the Welder is within <see cref="WelderCutArriveRange"/>, reset whenever a cut starts,
        /// finishes or is abandoned.</summary>
        private float _welderCutElapsed;

        /// <summary>The Welder's own destroyed pylon mid-rebuild, right now (MV-1311) — null whenever it
        /// isn't mid-channel. Same "meaningless outside the relevant state" footing as
        /// <see cref="WelderRepairTarget"/>/<see cref="WelderCutTarget"/>; read by
        /// <see cref="MaxWorlds.VFX.RobotRig"/> to draw the (reused) beam.</summary>
        public Pylon WelderRebuildTarget { get; private set; }

        /// <summary>MV-1311: how close the Welder must close to a DOWN pylon before the 6 s rebuild beam
        /// starts counting — the ticket's own "walks to within 2 m".</summary>
        private const float WelderPylonRebuildArriveRange = 2f;

        /// <summary>MV-1311: the ticket's own beam duration, "beams it for 6 s".</summary>
        private const float WelderPylonRebuildSeconds = 6f;

        /// <summary>Seconds into the current <see cref="WelderRebuildTarget"/>'s beam so far — only
        /// counts once the Welder is within <see cref="WelderPylonRebuildArriveRange"/>, reset whenever a
        /// rebuild starts, finishes or the target changes.</summary>
        private float _welderPylonRebuildElapsed;

        /// <summary>Replaces the whole Chase/Telegraph/Lunge pipeline for <see cref="EnemyKind.Welder"/>
        /// (dispatched from <see cref="TickBody"/>'s own switch instead of <see cref="TickChase"/>) —
        /// this kind never attacks Max or a Sentinel, so there is nothing here to wind up or commit to.
        /// Finds the nearest <see cref="IRepairable"/> in this robot's own <see cref="AreaIndex"/> within
        /// <see cref="lungeRange"/> (the archetype's own "one field, several doors" detection/repair
        /// range, see <see cref="EnemyArchetype.Welder"/>'s doc comment) via
        /// <see cref="RepairableRegistry.NearestDamagedInArea"/> — MV-1311's generalization of what used
        /// to be a hard-wired <c>AssemblyCradle.NearestDamagedInArea</c> call.
        ///
        /// A DOWN <see cref="Pylon"/> (<see cref="IRepairable.IsDown"/>) is handed to
        /// <see cref="TickWelderPylonRebuild"/> — the ticket's own walk-up-and-beam-for-6s-then-revive
        /// flow, nothing like the continuous trickle below. Anything else found is treated the exact same
        /// way Mothership always has (unchanged — AC1 ticks this with the Welder merely "within 20 m",
        /// with no extra arrival distance to cross first, so the heal is unconditional on range alone, not
        /// on having closed the gap): heals it at <see cref="WelderRepairPerSecond"/> HP/s for every tick
        /// it stays in range while flying straight at it (the ticket's own "flies to ... and repairs it"),
        /// gliding rather than routing around cover (<see cref="TickChase"/>'s own waypoint/wall-latch
        /// machinery is built around chasing Max room to room; a Welder's own cradle sits in the same room
        /// it was garrisoned in, per the ticket's own placements). <see cref="WelderRepairTarget"/> is only
        /// ever set to an <see cref="AssemblyCradle"/> (the sole type Mothership ever registers), kept
        /// exactly as before so <see cref="MaxWorlds.VFX.RobotRig"/>'s own beam draw needs no change for
        /// that path. MV-1312: nothing found at all — falls through to
        /// <see cref="TickWelderAirlockCut"/> instead of sitting idle.</summary>
        private void TickWelderRepair(float dt)
        {
            IRepairable found = RepairableRegistry.NearestDamagedInArea(transform.position, AreaIndex, lungeRange);

            if (found is Pylon downPylon && downPylon.IsDown)
            {
                WelderRepairTarget = null;
                WelderCutTarget = null;
                _welderCutElapsed = 0f;
                TickWelderPylonRebuild(dt, downPylon);
                return;
            }

            WelderRebuildTarget = null;
            _welderPylonRebuildElapsed = 0f;

            AssemblyCradle cradle = found as AssemblyCradle;
            WelderRepairTarget = cradle;
            if (cradle == null)
            {
                TickWelderAirlockCut(dt);
                return;
            }

            // Repairing takes priority — abandon any in-progress cut rather than running both at once.
            WelderCutTarget = null;
            _welderCutElapsed = 0f;

            cradle.Heal(WelderRepairPerSecond * dt);

            Vector3 to = cradle.transform.position - transform.position;
            to.y = 0f;
            float dist = to.magnitude;
            if (dist <= 0.001f) return;

            Vector3 dir = to / dist;
            RotateToward(dir, dt);
            float step = Mathf.Min(EffectiveMoveSpeed * dt, dist);
            CharacterControllerMotion.SafeMove(_cc, dir * step);
        }

        /// <summary>MV-1311: a Welder's own pylon-rebuild beam, reached when <see cref="TickWelderRepair"/>'s
        /// generalized lookup finds a DESTROYED <see cref="Pylon"/> in range instead of a damaged
        /// <see cref="AssemblyCradle"/>. Same approach-then-beam shape as
        /// <see cref="TickWelderAirlockCut"/>: walks straight at it until within
        /// <see cref="WelderPylonRebuildArriveRange"/>, then beams for
        /// <see cref="WelderPylonRebuildSeconds"/> before reviving it in one shot
        /// (<see cref="Pylon.Heal"/>) — the ticket's own "at the end the pylon stands again at full
        /// health", not a continuous HP/s trickle. Killing the Welder mid-beam cancels the rebuild for
        /// free: a dead Welder's <see cref="Tick"/> never runs again, so this method simply stops being
        /// called and <see cref="_welderPylonRebuildElapsed"/> never reaches
        /// <see cref="WelderPylonRebuildSeconds"/>.</summary>
        private void TickWelderPylonRebuild(float dt, Pylon pylon)
        {
            if (WelderRebuildTarget != pylon)
            {
                WelderRebuildTarget = pylon;
                _welderPylonRebuildElapsed = 0f;
            }

            Vector3 to = pylon.transform.position - transform.position;
            to.y = 0f;
            float dist = to.magnitude;

            if (dist > WelderPylonRebuildArriveRange)
            {
                if (dist > 0.001f)
                {
                    Vector3 dir = to / dist;
                    RotateToward(dir, dt);
                    float step = Mathf.Min(EffectiveMoveSpeed * dt, dist - WelderPylonRebuildArriveRange);
                    CharacterControllerMotion.SafeMove(_cc, dir * step);
                }
                return; // still closing the gap — the 6 s beam only counts once arrived
            }

            _welderPylonRebuildElapsed += dt;
            if (_welderPylonRebuildElapsed >= WelderPylonRebuildSeconds)
            {
                pylon.Heal(1f); // any positive amount — Pylon.Heal revives outright while IsDown
                WelderRebuildTarget = null;
                _welderPylonRebuildElapsed = 0f;
            }
        }

        /// <summary>MV-1312 — "Mothership twist: Welders cut airlocks open on Max". Reached only when
        /// <see cref="TickWelderRepair"/> finds nothing damaged to repair. Picks the nearest READY
        /// airlock in this robot's own <see cref="AreaIndex"/> that Max currently sits within
        /// <see cref="WelderCutMaxRangeFromMax"/> of (<see cref="AirlockPanel.NearestReadyForWelderCut"/>)
        /// and commits to it — once picked, the cut is NOT re-evaluated against Max's live position
        /// every frame (only "killing the Welder during the 2 s cancels it" is specified), so a cut
        /// already under way keeps running even if Max retreats out of range mid-beam. Walks straight at
        /// it (same gliding-not-routing footing as <see cref="TickWelderRepair"/>'s own cradle approach)
        /// until within <see cref="WelderCutArriveRange"/>, then beams it — marking it
        /// (<see cref="AirlockPanel.MarkBeingCut"/>) for the ticket's own "panel light flickers orange
        /// during the cut" — for <see cref="WelderCutSeconds"/> before blowing it exactly as a player hit
        /// would (<see cref="AirlockPanel.Hit"/>, MV-1305), which is what then pulls Max in while he's in
        /// range. <c>target</c> is guaranteed non-null here — <see cref="TickBody"/> re-acquires it,
        /// unconditionally, before dispatching into this state's switch.</summary>
        private void TickWelderAirlockCut(float dt)
        {
            if (WelderCutTarget == null)
            {
                WelderCutTarget = AirlockPanel.NearestReadyForWelderCut(
                    transform.position, target.position, AreaIndex, WelderCutMaxRangeFromMax);
                _welderCutElapsed = 0f;
                if (WelderCutTarget == null) return;
            }

            AirlockPanel airlock = WelderCutTarget;
            if (airlock.State != AirlockPanel.PanelState.Ready)
            {
                // Something else changed it mid-cut (never expected in practice, since only a
                // player-side hit or this same method ever blows a panel) — abandon cleanly rather than
                // beaming a panel that can't blow.
                WelderCutTarget = null;
                _welderCutElapsed = 0f;
                return;
            }

            Vector3 to = airlock.transform.position - transform.position;
            to.y = 0f;
            float dist = to.magnitude;

            if (dist > WelderCutArriveRange)
            {
                if (dist > 0.001f)
                {
                    Vector3 dir = to / dist;
                    RotateToward(dir, dt);
                    float step = Mathf.Min(EffectiveMoveSpeed * dt, dist - WelderCutArriveRange);
                    CharacterControllerMotion.SafeMove(_cc, dir * step);
                }
                return; // still closing the gap — the 2 s beam only counts once arrived
            }

            airlock.MarkBeingCut();
            _welderCutElapsed += dt;
            if (_welderCutElapsed >= WelderCutSeconds)
            {
                airlock.Hit();
                WelderCutTarget = null;
                _welderCutElapsed = 0f;
            }
        }

        // --- MV-1279: Shield Projector hang-back movement --------------------------------------

        /// <summary>How often <see cref="TickProjectorHangBack"/> re-picks its goal — the ticket's own
        /// "each 0.25 s".</summary>
        private const float ProjectorRetargetInterval = 0.25f;

        /// <summary>How far from itself a Projector looks for allies to hang back behind — the
        /// ticket's own "within 10 m".</summary>
        private const float ProjectorPackSearchRadius = 10f;

        /// <summary>How far past the pack's own centroid the goal sits, along the Max-to-centroid line
        /// — the ticket's own "pushed 3 m further from Max".</summary>
        private const float ProjectorPushDistance = 3f;

        private const float ProjectorMinStandoff = 7f;
        private const float ProjectorMaxStandoff = 9f;

        /// <summary>The ticket's own "with no robots in range, hold 8 m from Max".</summary>
        private const float ProjectorDefaultStandoff = 8f;

        private float _projectorRetargetTimer;
        private Vector3 _projectorGoal;

        /// <summary>Replaces the whole Chase/Telegraph/Lunge pipeline for <see cref="EnemyKind.Projector"/>
        /// (dispatched from <see cref="TickBody"/>'s own switch, same footing as
        /// <see cref="TickWelderRepair"/>) — this kind never attacks Max or a Sentinel either, per
        /// <see cref="EnemyArchetype.Projector"/>'s own doc comment, so there is nothing here to wind up
        /// or commit to. Re-picks its goal every <see cref="ProjectorRetargetInterval"/> (the ticket's
        /// own "each 0.25 s") rather than every tick, the same throttled-decision idiom
        /// <see cref="ZoneRouteBudget"/> already uses elsewhere, so a pack drifting mid-frame doesn't
        /// make the goal chatter. Paths to that goal with the existing A*
        /// (<see cref="EnemyNavigation.Waypoint"/>, no zone routing/formation/separation layered on top
        /// — the ticket's own "no new pathing", and a hang-back drone has no crowd of its own kind to
        /// jostle through the way a chasing pack does) and moves the same direct
        /// RotateToward+<see cref="CharacterControllerMotion.SafeMove"/> step every other simple mover
        /// in this file uses (<see cref="TickWelderRepair"/>/<see cref="TickPull"/>). Reads Max's LIVE
        /// position, not <see cref="_sight"/>'s remembered one — unlike <see cref="TickChase"/>, this
        /// kind is never routing toward a player it has to have seen to find; it is reacting to its own
        /// allies' positions (always known, the same way <see cref="EnemySeparation"/>'s neighbour query
        /// already is), so there is no omniscience to guard against here.</summary>
        private void TickProjectorHangBack(float dt)
        {
            if (target == null) { AcquireTarget(); return; }

            _projectorRetargetTimer -= dt;
            if (_projectorRetargetTimer <= 0f)
            {
                _projectorRetargetTimer = ProjectorRetargetInterval;
                _projectorGoal = ComputeProjectorGoal();
            }

            Vector3 waypoint = EnemyNavigation.Waypoint(transform.position, _projectorGoal);
            Vector3 step = waypoint - transform.position;
            step.y = 0f;
            float dist = step.magnitude;
            if (dist <= 0.001f) return;

            Vector3 dir = step / dist;
            RotateToward(dir, dt);
            float moveStep = Mathf.Min(EffectiveMoveSpeed * dt, dist);
            CharacterControllerMotion.SafeMove(_cc, dir * moveStep);
        }

        /// <summary>The ticket's own goal maths: the centroid of awake, non-Projector robots in this
        /// robot's own <see cref="AreaIndex"/> within <see cref="ProjectorPackSearchRadius"/>, pushed
        /// <see cref="ProjectorPushDistance"/> further from Max along the Max-to-centroid line, then
        /// clamped to <see cref="ProjectorMinStandoff"/>-<see cref="ProjectorMaxStandoff"/> m from Max —
        /// walking it to the far side of its own pack, using the pack as a shield between itself and
        /// Max. Falls back to holding <see cref="ProjectorDefaultStandoff"/> m from Max, along this
        /// robot's own current bearing, when nothing is in range.</summary>
        private Vector3 ComputeProjectorGoal()
        {
            Vector3 maxPos = target.position; maxPos.y = 0f;
            Vector3 here = transform.position; here.y = 0f;

            Vector3 sum = Vector3.zero;
            int count = 0;
            for (int i = 0; i < _active.Count; i++)
            {
                RobotEnemy r = _active[i];
                if (r == null || r == this || r.Kind == EnemyKind.Projector) continue;
                if (!r.IsAwake || r.AreaIndex != AreaIndex) continue;
                Vector3 rp = r.transform.position; rp.y = 0f;
                if ((rp - here).sqrMagnitude > ProjectorPackSearchRadius * ProjectorPackSearchRadius) continue;
                sum += rp;
                count++;
            }

            if (count == 0)
            {
                Vector3 bearing = ProjectorAwayDirection(here, maxPos);
                return maxPos + bearing * ProjectorDefaultStandoff;
            }

            Vector3 centroid = sum / count;
            Vector3 away = ProjectorAwayDirection(centroid, maxPos);
            Vector3 pushed = centroid + away * ProjectorPushDistance;
            float standoff = Mathf.Clamp(Vector3.Distance(pushed, maxPos), ProjectorMinStandoff, ProjectorMaxStandoff);
            return maxPos + away * standoff;
        }

        /// <summary>The unit direction from <paramref name="maxPos"/> toward <paramref name="from"/> —
        /// falls back to this robot's own current facing when the two coincide (both XZ-flattened
        /// already by the caller), so a degenerate "Max standing exactly on the pack centroid" input
        /// never hands back a zero vector.</summary>
        private Vector3 ProjectorAwayDirection(Vector3 from, Vector3 maxPos)
        {
            Vector3 away = from - maxPos;
            float dist = away.magnitude;
            if (dist > 0.001f) return away / dist;
            Vector3 fwd = transform.forward; fwd.y = 0f;
            return fwd.sqrMagnitude > 0.001f ? fwd.normalized : Vector3.forward;
        }

        // --- MV-1284: Shield Projector protective dome -------------------------------------------

        /// <summary>How far from itself a Projector looks for allies to form its dome's centroid
        /// from — the ticket's own "within 8 m of it". Deliberately its own constant, not
        /// <see cref="ProjectorPackSearchRadius"/> (10 m): the dome's own search radius and the
        /// hang-back goal's pack search radius are two different numbers the ticket specifies
        /// separately, even though both happen to recompute on the same 4x/s cadence.</summary>
        private const float ProjectorDomeSearchRadius = 8f;

        /// <summary>The ticket's own dome radius: a robot within this many metres (XZ, same level)
        /// of a live dome's centre takes x0 damage from a player-side hit. Also the dome visual's
        /// own sphere radius.</summary>
        public const float ProjectorDomeRadius = 4f;

        /// <summary>How often <see cref="TickProjectorDome"/> recomputes the dome centre — the
        /// ticket's own "recomputed 4x/s". Shares its value with <see cref="ProjectorRetargetInterval"/>
        /// only by coincidence (both are the project's standard throttled-decision cadence); they
        /// are two independent timers over two different search radii and purposes.</summary>
        private const float ProjectorDomeRecomputeInterval = 0.25f;

        /// <summary>How much of the gap between the dome's last centre and a freshly recomputed raw
        /// centroid closes on each recompute — the ticket's own "(smoothed)", so a pack member
        /// stepping in or out of the 8 m search radius shifts the dome gradually rather than
        /// snapping it there.</summary>
        private const float ProjectorDomeSmoothing = 0.5f;

        /// <summary>The Shield Projector's own dish height, world-space-relative to its feet —
        /// <see cref="MaxWorlds.VFX.RobotBodies"/>'s BuildProjector places its dish at ~2.3 m (its
        /// own <c>dishBaseY</c>); duplicated here only as the dome beam's visual origin, kept in
        /// sync by convention like every other cross-file mesh constant in this roster.</summary>
        private const float ProjectorDishHeight = 2.3f;

        private float _domeRetargetTimer;
        private Vector3 _domeCenter;
        private bool _hasDomeCenter;
        private ProjectorDome _domeVisual;

        /// <summary>True while this robot is a live, awake, un-captured Projector actively
        /// projecting a dome (point 1: "with no such robots, no dome"). The gate every other
        /// robot's <see cref="TakeDamage"/> dome check reads via <see cref="IsProtectedByAnyDome"/>.
        /// This robot's own death/capture path (<see cref="Die"/>/<see cref="TryConvert"/>, which
        /// both ultimately pull it out of <see cref="_active"/> via <see cref="OnDisable"/>, and
        /// which also call <see cref="CollapseDomeVisual"/> directly) drops it "at once" — a captured
        /// Projector reads <c>Team != Team.Enemy</c> here the instant <see cref="TryConvert"/> flips
        /// <see cref="_team"/>, same footing <see cref="ShieldedFrontArcMultiplier"/>'s own capture
        /// suppression already stands on.</summary>
        public bool HasDome => _hasDomeCenter && IsAwake && Team == Team.Enemy && Kind == EnemyKind.Projector;

        /// <summary>The dome's own smoothed centre (XZ; Y is always 0) — meaningless unless
        /// <see cref="HasDome"/> is true.</summary>
        public Vector3 DomeCenter => _domeCenter;

        /// <summary>Recomputes this Projector's own dome centroid every
        /// <see cref="ProjectorDomeRecomputeInterval"/> and keeps its visual
        /// (<see cref="ProjectorDome"/>) in sync. Ticked unconditionally for a live, un-captured
        /// Projector — see the call site's own doc comment for why.</summary>
        private void TickProjectorDome(float dt)
        {
            _domeRetargetTimer -= dt;
            if (_domeRetargetTimer > 0f) return;
            _domeRetargetTimer = ProjectorDomeRecomputeInterval;

            if (TryComputeDomeCentroid(out Vector3 raw))
            {
                _domeCenter = _hasDomeCenter ? Vector3.Lerp(_domeCenter, raw, ProjectorDomeSmoothing) : raw;
                _hasDomeCenter = true;
                ShowDomeVisual();
            }
            else
            {
                _hasDomeCenter = false;
                HideDomeVisual();
            }
        }

        /// <summary>Point 1's own goal maths: the centroid of awake, non-Projector robots in this
        /// robot's own <see cref="AreaIndex"/> within <see cref="ProjectorDomeSearchRadius"/> — same
        /// registry-walk shape as <see cref="ComputeProjectorGoal"/>, a different (smaller) radius
        /// and no "push away from Max" step, since this is the dome's own centre, not a movement
        /// goal.</summary>
        private bool TryComputeDomeCentroid(out Vector3 centroid)
        {
            Vector3 here = transform.position; here.y = 0f;
            Vector3 sum = Vector3.zero;
            int count = 0;
            for (int i = 0; i < _active.Count; i++)
            {
                RobotEnemy r = _active[i];
                if (r == null || r == this || r.Kind == EnemyKind.Projector) continue;
                if (!r.IsAwake || r.AreaIndex != AreaIndex) continue;
                Vector3 rp = r.transform.position; rp.y = 0f;
                if ((rp - here).sqrMagnitude > ProjectorDomeSearchRadius * ProjectorDomeSearchRadius) continue;
                sum += rp;
                count++;
            }
            if (count == 0) { centroid = Vector3.zero; return false; }
            centroid = sum / count;
            return true;
        }

        private void ShowDomeVisual()
        {
            Vector3 beamOrigin = transform.position + Vector3.up * ProjectorDishHeight;
            if (_domeVisual == null) _domeVisual = ProjectorDome.Spawn(_domeCenter, ProjectorDomeRadius, beamOrigin);
            else _domeVisual.Reposition(_domeCenter, beamOrigin);
        }

        private void HideDomeVisual() => _domeVisual?.HideImmediate();

        /// <summary>Point 4's "drops at once (0.3 s collapse VFX)" — called from <see cref="Die"/>
        /// and <see cref="TryConvert"/>. Detaches the visual's reference and lets it play its own
        /// fade-and-self-destroy independently (same "VFX prop outlives a pooled owner's reset"
        /// footing as <see cref="MoltenPatch"/>) — this robot may be pooled and <see cref="Apply"/>-
        /// reset the very same frame it dies, and the fade must keep playing regardless.</summary>
        private void CollapseDomeVisual()
        {
            _hasDomeCenter = false;
            if (_domeVisual == null) return;
            _domeVisual.Collapse();
            _domeVisual = null;
        }

        /// <summary>A pooled instance must not carry a previous Projector life's dome visual into
        /// this one — same "pooled robot, last life leaks forward" footing as
        /// <see cref="ClearMoltenPatches"/>. No fade here (this is a pooling reset, not a gameplay
        /// death) — destroyed immediately.</summary>
        private void DropDomeVisualImmediate()
        {
            _domeRetargetTimer = 0f;
            _hasDomeCenter = false;
            if (_domeVisual == null) return;
            _domeVisual.DestroyImmediateSelf();
            _domeVisual = null;
        }

        /// <summary>Point 3's own exclusion list ("never protected: any Projector ... bosses,
        /// captured/converted allies") plus the ticket's own "every player-side source" gate,
        /// applied from <see cref="TakeDamage"/>. A boss needs no special case here: every boss
        /// implements <see cref="IDamageable.TakeDamage"/> on its own class entirely, never this
        /// one, so a boss's own hit simply never reaches this check at all.</summary>
        private float ProjectorDomeMultiplier(Team attacker)
        {
            if (attacker != Team.Player) return 1f;
            if (Kind == EnemyKind.Projector || Team != Team.Enemy) return 1f;
            return IsProtectedByAnyDome() ? 0f : 1f;
        }

        /// <summary>MV-1374: true while a player-side hit on this robot would be deflected by a dome
        /// (x0) - the exact gate <see cref="ProjectorDomeMultiplier"/> applies, exposed so the Light
        /// Missile's targeting can steer around protected robots. Never true for a Projector, a
        /// captured ally, or a dead robot.</summary>
        public bool IsDomeProtected =>
            IsAlive && Kind != EnemyKind.Projector && Team == Team.Enemy && IsProtectedByAnyDome();

        /// <summary>MV-1374: true while <paramref name="worldPos"/> (XZ) lies inside any live dome - lets a
        /// homing ball ripple the dome surface as it crosses it.</summary>
        public static bool IsPointInsideAnyDome(Vector3 worldPos)
        {
            worldPos.y = 0f;
            for (int i = 0; i < _active.Count; i++)
            {
                RobotEnemy r = _active[i];
                if (r == null || r.Kind != EnemyKind.Projector || !r.HasDome) continue;
                Vector3 center = r.DomeCenter; center.y = 0f;
                if ((worldPos - center).sqrMagnitude <= ProjectorDomeRadius * ProjectorDomeRadius) return true;
            }
            return false;
        }

        /// <summary>Point 2: true while this robot's own XZ position sits within
        /// <see cref="ProjectorDomeRadius"/> of ANY live <see cref="HasDome"/> Projector in its own
        /// <see cref="AreaIndex"/> — a robot can be shielded by a neighbour's dome, not only its own
        /// pack's Projector. Same <see cref="_active"/> registry-walk idiom as
        /// <see cref="CountAwakeOfKindInArea"/>.</summary>
        private bool IsProtectedByAnyDome()
        {
            Vector3 here = transform.position; here.y = 0f;
            for (int i = 0; i < _active.Count; i++)
            {
                RobotEnemy r = _active[i];
                if (r == null || r.Kind != EnemyKind.Projector || !r.HasDome || r.AreaIndex != AreaIndex) continue;
                Vector3 center = r.DomeCenter; center.y = 0f;
                if ((here - center).sqrMagnitude <= ProjectorDomeRadius * ProjectorDomeRadius) return true;
            }
            return false;
        }

        // --- MV-1280: Jammer approach-then-circle movement --------------------------------------

        /// <summary>The ticket's own "approach Max to 4 m" standoff radius — both the distance the
        /// Jammer closes to before it starts circling, and the radius it then holds while circling.</summary>
        private const float JammerStandoffRadius = 4f;

        // --- MV-1286: the Jammer's own static-ring field visual ----------------------------------

        /// <summary>MV-1286 item 5: "pulsing once per second" — a full brighten/dim cycle every this
        /// many seconds, alpha only (never radius), so the ring's visible edge always reads as the
        /// real <see cref="AbilityJam.JamRadius"/> gate.</summary>
        private const float JammerFieldPulsePeriodSeconds = 1f;
        private const float JammerFieldAlphaMin = 0.35f;
        private const float JammerFieldAlphaMax = 0.9f;
        private static readonly Color JammerFieldColor = new Color(0.95f, 0.97f, 1f);

        private GroundRing _jammerFieldRing;
        private float _jammerFieldPulseT;

        /// <summary>The ticket's own "(&#8804; 30&#176;/s)" circling CEILING — not the rate the goal is
        /// actually advanced by. At <see cref="JammerStandoffRadius"/>, 30&#176;/s needs ~2.1 m/s
        /// tangential, which exceeds the Jammer's own 1.0 m/s <see cref="EnemyArchetype.MoveSpeed"/> —
        /// forcing the full 30&#176;/s onto the goal regardless would make the Jammer chronically chase a
        /// point it can never reach, which is exactly a pure-pursuit spiral: it cuts every corner and
        /// settles orbiting at <c>EffectiveMoveSpeed / angularRateInRadians</c> (measured: forcing a flat
        /// 30&#176;/s here converged the AC1 test to ~1.9 m, not the ticket's own 3.5-4.5 m band). See
        /// <see cref="TickJammerApproach"/>'s own doc comment for the fix.</summary>
        private const float JammerCircleSpeedCapDegPerSec = 30f;

        /// <summary>How often <see cref="TickJammerApproach"/> re-picks its goal — same throttled-decision
        /// idiom as <see cref="ProjectorRetargetInterval"/>, so the goal doesn't recompute every frame.</summary>
        private const float JammerRetargetInterval = 0.25f;

        private float _jammerRetargetTimer;

        /// <summary>The Jammer's own live goal bearing around Max, degrees, 0 along +Z (same convention
        /// as <see cref="BearingDegrees"/>) — recomputed FRESH from the Jammer's own actual live bearing
        /// every retarget (see <see cref="TickJammerApproach"/>'s own doc comment for why it is never
        /// carried forward as an independent accumulator), then held steady between retargets so the
        /// waypoint/movement below has a stable goal to walk toward.</summary>
        private float _jammerAngleDeg;

        /// <summary>Replaces the whole Chase/Telegraph/Lunge pipeline for <see cref="EnemyKind.Jammer"/>
        /// (dispatched from <see cref="TickBody"/>'s own switch, same footing as
        /// <see cref="TickWelderRepair"/>/<see cref="TickProjectorHangBack"/>) — this kind never attacks
        /// Max or a Sentinel either, per <see cref="EnemyArchetype.Jammer"/>'s own doc comment, so there
        /// is nothing here to wind up or commit to. Re-picks its goal every
        /// <see cref="JammerRetargetInterval"/>, the same throttled idiom <see cref="TickProjectorHangBack"/>
        /// already uses. The goal is always a point exactly <see cref="JammerStandoffRadius"/> from Max:
        /// while further out than that radius its bearing is the Jammer's own CURRENT live bearing (a
        /// straight approach); once inside, its bearing is the Jammer's own CURRENT live bearing PLUS one
        /// retarget's worth of angular advance — deliberately re-measured from the Jammer's actual
        /// position every single retarget, NEVER accumulated independently of it, because an
        /// independently-accumulated angle that outruns what <see cref="EnemyArchetype.MoveSpeed"/> can
        /// physically close against compounds every cycle into an ever-growing lead, which is exactly a
        /// pure-pursuit spiral (see <see cref="JammerCircleSpeedCapDegPerSec"/>'s own doc comment for the
        /// measured defect this replaced). The angular advance itself is whatever
        /// <see cref="EnemyArchetype.MoveSpeed"/> can actually sustain tangentially at this radius
        /// (<c>EffectiveMoveSpeed / radius</c>, converted to degrees), capped at the ticket's own
        /// "&#8804; 30&#176;/s" — so the goal's tangential chord each retarget is within one retarget's
        /// own walkable distance of the Jammer's current position, and the orbit holds its radius instead
        /// of cutting corners inward. The same single formula naturally covers both the ticket's own
        /// "approach to 4 m" and "then circle" phases, with no separate state machine between them. Paths
        /// to that goal with the existing A* (<see cref="EnemyNavigation.Waypoint"/>, no new pathing —
        /// the ticket's own "pathing with EnemyNavigation.Waypoint") and moves with the same direct
        /// RotateToward+<see cref="CharacterControllerMotion.SafeMove"/> step every other simple mover in
        /// this file uses (<see cref="TickWelderRepair"/>/<see cref="TickProjectorHangBack"/>).</summary>
        private void TickJammerApproach(float dt)
        {
            if (target == null) { AcquireTarget(); return; }

            Vector3 maxPos = target.position; maxPos.y = 0f;
            Vector3 here = transform.position; here.y = 0f;

            _jammerRetargetTimer -= dt;
            if (_jammerRetargetTimer <= 0f)
            {
                _jammerRetargetTimer = JammerRetargetInterval;
                float dist = Vector3.Distance(here, maxPos);
                float liveBearing = BearingDegrees(maxPos, here);
                if (dist > JammerStandoffRadius)
                {
                    _jammerAngleDeg = liveBearing;
                }
                else
                {
                    float achievableDegPerSec = Mathf.Min(JammerCircleSpeedCapDegPerSec,
                        (EffectiveMoveSpeed / JammerStandoffRadius) * Mathf.Rad2Deg);
                    _jammerAngleDeg = liveBearing + achievableDegPerSec * JammerRetargetInterval;
                }
            }

            float rad = _jammerAngleDeg * Mathf.Deg2Rad;
            Vector3 dirFromMax = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
            Vector3 goal = maxPos + dirFromMax * JammerStandoffRadius;

            Vector3 waypoint = EnemyNavigation.Waypoint(here, goal);
            Vector3 step = waypoint - here; step.y = 0f;
            float stepDist = step.magnitude;
            if (stepDist <= 0.001f) return;

            Vector3 dir = step / stepDist;
            RotateToward(dir, dt);
            float moveStep = Mathf.Min(EffectiveMoveSpeed * dt, stepDist);
            CharacterControllerMotion.SafeMove(_cc, dir * moveStep);
        }

        /// <summary>MV-1286 item 5: the Jammer's own "crackling white static ring" — a flat
        /// ground-hugging <see cref="GroundRing"/> at <see cref="AbilityJam.JamRadius"/> (6 m), the
        /// same quad-plus-ring-texture danger-telegraph idiom every other ground mark in this project
        /// uses, pulsed via alpha only once per second. Built lazily on this Jammer's first tick (its
        /// own TickBody call site gates this on <c>Team == Team.Enemy</c>, matching
        /// <see cref="AbilityJam.IsJammedAt"/>'s own capture test) rather than in <see cref="BuildBody"/>
        /// — most robots are never a Jammer, so most never pay for the quad at all.</summary>
        private void TickJammerField(float dt)
        {
            _jammerFieldRing ??= GroundRing.Create("Jammer Field Ring");

            _jammerFieldPulseT += dt;
            float phase = (_jammerFieldPulseT / JammerFieldPulsePeriodSeconds) * Mathf.PI * 2f;
            float pulse = 0.5f - 0.5f * Mathf.Cos(phase);
            Color c = JammerFieldColor;
            c.a = Mathf.Lerp(JammerFieldAlphaMin, JammerFieldAlphaMax, pulse);

            _jammerFieldRing.Show(transform.position, AbilityJam.JamRadius, c);
        }

        /// <summary>MV-1286: this Jammer died or was captured — same "drops at once" footing
        /// <see cref="CollapseDomeVisual"/> gives the Shield Projector's dome, called from the same two
        /// sites (<see cref="Die"/>/<see cref="TryConvert"/>) rather than waiting for a next tick that,
        /// post-capture/death, may never come for this robot.</summary>
        private void HideJammerFieldImmediate() => _jammerFieldRing?.Hide();

        // --- MV-1217: Dreadnought twin shoulder turrets -----------------------------------------

        /// <summary>One shoulder turret's own independent cycle (MV-1217) — tracked yaw (world-space
        /// degrees, same convention as <see cref="BearingDegrees"/>, capped at
        /// <see cref="DreadnoughtTurretTurnRateDegPerSec"/>), a 2.5 s cycle timer that wraps, and how
        /// many of this cycle's 3 bolts have already fired.</summary>
        private struct DreadnoughtTurretState
        {
            public float AimYawDeg;
            public float CycleTimer;
            public int ShotsFiredThisCycle;
        }

        private DreadnoughtTurretState _dreadnoughtTurretA;
        private DreadnoughtTurretState _dreadnoughtTurretB;
        private bool _dreadnoughtTurretsInitialised;

        private const float DreadnoughtTurretTurnRateDegPerSec = 60f;
        private const float DreadnoughtTurretCycleSeconds = 2.5f;
        private const float DreadnoughtTurretOffsetSeconds = 1.25f;  // half the cycle — bursts land ~1.25s apart
        private const float DreadnoughtTurretWarnSeconds = 0.4f;
        private const int DreadnoughtBurstBolts = 3;
        private const float DreadnoughtBurstBoltInterval = 0.15f;
        private const float DreadnoughtTurretRangeMeters = 12f;

        /// <summary>How far off its own tracked aim <see cref="target"/>'s live bearing may sit and
        /// still count as "locked on" for a shot (MV-1217's own "strafing around it must be able to
        /// out-turn it") — generous enough that ordinary chase movement never denies a shot, tight
        /// enough that circling faster than <see cref="DreadnoughtTurretTurnRateDegPerSec"/> reliably
        /// does. A shot that fails this check is skipped outright, not redirected onto him anyway.</summary>
        private const float DreadnoughtAimToleranceDeg = 22f;

        /// <summary>Shoulder mount offsets (MV-1217), in local METRES relative to this robot's own
        /// <see cref="transform"/>.position (the CharacterController's centre, already half the 3 m
        /// collider height — 1.5 m — above the feet; +0.65 lands a shoulder at ~2.15 m, near the top of
        /// the body <see cref="MaxWorlds.VFX.RobotBodies.BuildDreadnought"/> builds, feet-relative, for
        /// the same point). Applied via the unit <c>right/up/forward</c> axes, not
        /// <see cref="Transform.TransformPoint"/> — this robot's own transform carries a non-uniform
        /// <see cref="EnemyArchetype.BodyScale"/>, which <c>TransformPoint</c> would fold into the
        /// offset and distort it; a bolt's origin must work identically with no rig attached at all
        /// (<see cref="MaxWorlds.VFX.RobotRig"/>'s own "delete this file and the game plays identically"
        /// contract), so this never reads anything the rig built.</summary>
        private static readonly Vector3 DreadnoughtTurretALocalOffset = new Vector3(0.95f, 0.65f, 0.2f);
        private static readonly Vector3 DreadnoughtTurretBLocalOffset = new Vector3(-0.95f, 0.65f, 0.2f);

        /// <summary>How far through its own pre-burst warn window either turret currently is, 0..1 (0
        /// outside both turrets' warn windows) — folded into <see cref="TelegraphProgress"/> so the
        /// existing body/eye heat-to-orange tell (<see cref="MaxWorlds.VFX.CharacterSkin"/>) reads as
        /// the ticket's own "barrel tips glow orange for 0.4 s as a warning" with no second tell
        /// system.</summary>
        private float DreadnoughtTurretWarnProgress =>
            Mathf.Max(TurretWarnProgress(_dreadnoughtTurretA), TurretWarnProgress(_dreadnoughtTurretB));

        private static float TurretWarnProgress(in DreadnoughtTurretState s) =>
            s.CycleTimer < DreadnoughtTurretWarnSeconds
                ? Mathf.Clamp01(s.CycleTimer / DreadnoughtTurretWarnSeconds)
                : 0f;

        /// <summary>Ticks both shoulder turrets every frame regardless of this body's own Current state
        /// (MV-1217, called from <see cref="TickBody"/>) — aim tracking always runs; firing is gated
        /// per shot in <see cref="TryFireDreadnoughtTurret"/>.</summary>
        private void TickDreadnoughtTurrets(float dt)
        {
            if (!_dreadnoughtTurretsInitialised)
            {
                // Start the second turret half a cycle ahead so a burst comes roughly every 1.25 s
                // between the two, per the ticket's own "offset by 1.25s" — not a race with whichever
                // order Awake/Apply happened to run in.
                _dreadnoughtTurretB.CycleTimer = DreadnoughtTurretOffsetSeconds;
                _dreadnoughtTurretsInitialised = true;
            }

            TickOneDreadnoughtTurret(ref _dreadnoughtTurretA, dt, DreadnoughtTurretALocalOffset);
            TickOneDreadnoughtTurret(ref _dreadnoughtTurretB, dt, DreadnoughtTurretBLocalOffset);
        }

        private void TickOneDreadnoughtTurret(ref DreadnoughtTurretState s, float dt, Vector3 localOffset)
        {
            Vector3 origin = transform.position + transform.right * localOffset.x
                                                 + transform.up * localOffset.y
                                                 + transform.forward * localOffset.z;

            if (target != null)
            {
                float bearing = BearingDegrees(origin, target.position);
                s.AimYawDeg = Mathf.MoveTowardsAngle(s.AimYawDeg, bearing, DreadnoughtTurretTurnRateDegPerSec * dt);
            }

            s.CycleTimer += dt;
            if (s.CycleTimer >= DreadnoughtTurretCycleSeconds)
            {
                s.CycleTimer -= DreadnoughtTurretCycleSeconds;
                s.ShotsFiredThisCycle = 0;
            }

            while (s.ShotsFiredThisCycle < DreadnoughtBurstBolts)
            {
                float boltTime = DreadnoughtTurretWarnSeconds + s.ShotsFiredThisCycle * DreadnoughtBurstBoltInterval;
                if (s.CycleTimer < boltTime) break;

                s.ShotsFiredThisCycle++;
                TryFireDreadnoughtTurret(s, origin);
            }
        }

        /// <summary>One shoulder turret's single bolt attempt (MV-1217) — gated on line of sight and
        /// range exactly like every other ranged kind's own fire check (<see cref="TickBolt"/>/
        /// <see cref="TickGlobFire"/>), plus this kind's own "must still be aimed at him" check: a shot
        /// whose tracked aim has drifted too far off <see cref="target"/>'s live bearing (he strafed
        /// faster than this turret can turn) is skipped outright rather than snapping onto him anyway —
        /// the ticket's own "strafing around it must be able to out-turn it", made a real mechanic
        /// rather than a cosmetic-only wind-up. Reuses the Bolter's own bolt speed/hit radius directly
        /// (the ticket's own "using the Bolter's existing bolt projectile, speed and damage") — this
        /// kind's own range (12 m), not the Bolter's.</summary>
        private void TryFireDreadnoughtTurret(in DreadnoughtTurretState s, Vector3 origin)
        {
            if (target == null || !_sight.HasSight || _teleportLocked) return;   // MV-1503
            if (!CombatLevel.SameLevel(EnemyNavigation.Map, transform.position, target.position)) return;

            Vector3 toTarget = target.position - origin; toTarget.y = 0f;
            if (toTarget.magnitude > DreadnoughtTurretRangeMeters) return;

            float liveBearing = BearingDegrees(origin, target.position);
            if (Mathf.Abs(Mathf.DeltaAngle(s.AimYawDeg, liveBearing)) > DreadnoughtAimToleranceDeg) return;

            BolterBolt.Fire(origin, target, EnemyArchetype.Bolter.LungeSpeed,
                DreadnoughtTurretRangeMeters, EnemyArchetype.Bolter.ContactRadius);
        }

        // --- MV-1344: ORBITAL semi-spiral light-missile battery ---------------------------------

        private OrbitalBattery _orbital;

        /// <summary>MV-1345: the battery driving this ORBITAL's crown, read by <see cref="MaxWorlds.VFX.RobotRig"/>
        /// (null until it first ticks).</summary>
        public OrbitalBattery Orbital => _orbital;

        /// <summary>MV-1345: set by <see cref="MaxWorlds.VFX.RobotRig"/> — world position of a crown tube's mouth.</summary>
        public System.Func<int, Vector3?> OrbitalTubeMouth { get; set; }
        private float _orbitalHpApplied = OrbitalTuning.DefaultRobotHp;

        /// <summary>Fraction of its walk speed ORBITAL moves at while circling inside its standoff band.</summary>
        private const float OrbitalCircleSpeedFraction = 0.5f;

        /// <summary>Ticks ORBITAL's HP slider scaling and its battery every awake frame. A line of
        /// sight is NOT required (the missiles fly over cover at 1.7 m); a target on another combat
        /// level never gets fired at, same MV-944 rule as every other ranged kind.</summary>
        private void TickOrbital(float dt)
        {
            _orbital ??= new OrbitalBattery();
            _orbital.TubeMouth = OrbitalTubeMouth;
            _orbital.Bright = BrightShots;
            _orbital.DamageMultiplier = RangedDamageMultiplier;   // MV-1430

            // "Robot HP" slider (10-200), live: scale max and current health by the change since last tick.
            float hp = OrbitalTuning.RobotHp;
            if (!Mathf.Approximately(hp, _orbitalHpApplied) && _orbitalHpApplied > 0f)
            {
                float ratio = hp / _orbitalHpApplied;
                maxHealth *= ratio;
                _health *= ratio;
                _orbitalHpApplied = hp;
            }

            if (target == null || !CombatLevel.SameLevel(EnemyNavigation.Map, transform.position, target.position))
                return;

            Vector3 feet = transform.position - Vector3.up * (_cc != null ? _cc.height * 0.5f : 0.725f);
            _orbital.Tick(dt, feet, target, AreaIndex);
        }

        // --- MV-1429: City MARKSMAN Bolter -----------------------------------------------------

        /// <summary>True for a Bolter stamped by a world's <c>marksman</c> override (the City). Cleared by
        /// <see cref="Apply"/> for every other spawn, so a pooled robot never carries it forward.</summary>
        public bool IsMarksman { get; private set; }

        private MarksmanRifle _rifle;

        /// <summary>The aim/fire weapon (null until the first awake tick) — read by the rig and tests.</summary>
        public MarksmanRifle Rifle => _rifle;

        private void TickMarksmanWeapon(float dt)
        {
            _rifle ??= new MarksmanRifle();
            bool sameLevel = target != null && CombatLevel.SameLevel(EnemyNavigation.Map, transform.position, target.position);
            Vector3 feet = transform.position - Vector3.up * (_cc != null ? _cc.height * 0.5f : 0.8f);
            bool fired = _rifle.Tick(dt, feet, sameLevel ? target : null, _sight.HasSight, sameLevel, contactRadius);
            if (SquadOn && (fired || _rifle.IsAiming)) SquadTactics.NotifyFired(this);   // MV-1427
        }

        /// <summary>Approach to 9-13 m with line of sight (walking at Max until it has it), hold and face him
        /// while aiming or in range (MV-1504: it never backs away, however close he walks). Replaces Chase/Search, so a marksman never telegraphs, lunges or touches.</summary>
        private void TickMarksmanMove(float dt)
        {
            if (target == null) { AcquireTarget(); return; }
            Vector3 here = transform.position; here.y = 0f;
            Vector3 maxPos = target.position; maxPos.y = 0f;
            Vector3 away = here - maxPos;
            float dist = away.magnitude;
            Vector3 toMax = dist > 1e-3f ? -away / dist : Vector3.forward;

            Vector3 sepPush = SeparationPush();   // MV-1442

            bool aiming = _rifle != null && _rifle.IsAiming;
            bool inBand = dist <= MarksmanRifle.BandMax && _sight.HasSight;
            if (aiming || inBand)
            {
                RotateToward(toMax, dt);   // stands and faces Max
                NudgeApart(dt, sepPush);   // MV-1442
                return;
            }

            // Approach: straight at Max (or his last-seen spot when out of sight) until in the band with sight.
            Vector3 goal = _sight.HasSight || !_sight.HasTrail ? maxPos : _sight.LastKnown;
            MapZone rawZone = EnemyNavigation.Map?.ZoneAt(transform.position.x, transform.position.z);
            string routedZoneId = _zoneHysteresis.Resolve(rawZone?.id, dt);
            Vector3 waypoint = EnemyNavigation.Waypoint(transform.position, goal, routedZoneId,
                false, _zoneRouteBudget, dt);
            Vector3 d = waypoint - transform.position; d.y = 0f;
            if (d.sqrMagnitude < 1e-4f) { RotateToward(toMax, dt); NudgeApart(dt, sepPush); return; }
            Vector3 dirToGoal = EnemySeparation.Steer(d.normalized, sepPush);   // MV-1442
            RotateToward(dirToGoal, dt);
            CharacterControllerMotion.SafeMove(_cc, dirToGoal * (EffectiveMoveSpeed * dt));
        }

        // --- MV-1426/MV-1433: ARC STRIKER advance / hold / mark -----------------------------------------

        private ArcStrikerBattery _arcStriker;

        /// <summary>The mark/strike weapon (null until the first awake tick) — read by the rig and tests.</summary>
        public ArcStrikerBattery ArcStrike => _arcStriker;

        /// <summary>MV-1434: the rig sets this to the orb's world position so the mark arcs and strike bolt start there.</summary>
        public System.Func<Vector3?> ArcOrb;

        private Vector3 _arcHome;
        private bool _arcHomeSet;

        /// <summary>MV-1433: holds (stands, faces Max) within this distance while it has sight of him.</summary>
        public const float ArcStrikerHoldWithinMeters = 14f;

        /// <summary>Marks Max when he is within 18 m and in sight and the 4 s cooldown is ready. The strike
        /// ignores cover (it comes from above) so only the mark needs sight; once placed it lands regardless.
        /// A target on another combat level is never marked (MV-944 rule).</summary>
        private void TickArcStrikerWeapon(float dt)
        {
            _arcStriker ??= new ArcStrikerBattery();
            _arcStriker.OrbSource = ArcOrb;
            if (!_arcHomeSet) { _arcHome = transform.position; _arcHomeSet = true; }

            bool sameLevel = target != null && CombatLevel.SameLevel(EnemyNavigation.Map, transform.position, target.position);
            Vector3 feet = transform.position - Vector3.up * (_cc != null ? _cc.height * 0.5f : 0.8f);
            _arcStriker.Tick(dt, feet, sameLevel ? target : null, _sight.HasSight);
            if (SquadOn && _arcStriker.IsMarking) SquadTactics.NotifyFired(this);   // MV-1427
        }

        /// <summary>MV-1433: ADVANCE toward Max (the same zone-routed path a marksman uses) while he is more
        /// than 14 m away or out of its sight; HOLD (stand and face him) while he is within 14 m and in
        /// sight. Never retreats, ignores post/squad holds. Replaces Chase/Search, so it never telegraphs
        /// or lunges.</summary>
        private void TickArcStrikerMove(float dt)
        {
            if (target == null) { AcquireTarget(); return; }

            Vector3 here = transform.position; here.y = 0f;
            Vector3 maxPos = target.position; maxPos.y = 0f;
            float dist = (maxPos - here).magnitude;

            Vector3 sepPush = SeparationPush();   // MV-1442
            if (dist <= ArcStrikerHoldWithinMeters && _sight.HasSight) { FaceMax(dt, maxPos, here); NudgeApart(dt, sepPush); return; }

            Vector3 goal = _sight.HasSight || !_sight.HasTrail ? maxPos : _sight.LastKnown;
            MapZone rawZone = EnemyNavigation.Map?.ZoneAt(transform.position.x, transform.position.z);
            string routedZoneId = _zoneHysteresis.Resolve(rawZone?.id, dt);
            Vector3 waypoint = EnemyNavigation.Waypoint(transform.position, goal, routedZoneId,
                false, _zoneRouteBudget, dt);
            Vector3 d = waypoint - transform.position; d.y = 0f;
            if (d.sqrMagnitude < 1e-4f) { FaceMax(dt, maxPos, here); NudgeApart(dt, sepPush); return; }
            Vector3 dir = EnemySeparation.Steer(d.normalized, sepPush);   // MV-1442
            RotateToward(dir, dt);
            CharacterControllerMotion.SafeMove(_cc, dir * (EffectiveMoveSpeed * dt));
        }

        private void FaceMax(float dt, Vector3 maxPos, Vector3 here)
        {
            Vector3 to = maxPos - here;
            if (to.sqrMagnitude > 1e-4f) RotateToward(to.normalized, dt);
        }

        /// <summary>World-space bearing in degrees from <paramref name="from"/> to <paramref name="to"/>,
        /// 0 along +Z, matching <see cref="Quaternion.LookRotation(Vector3)"/>'s own convention — the
        /// same angle a body facing that direction reads on its own <c>transform.eulerAngles.y</c>.</summary>
        private static float BearingDegrees(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from; d.y = 0f;
            if (d.sqrMagnitude < 1e-6f) return 0f;
            return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        private void TickRecover(float dt)
        {
            // MV-1228: the Breaker's punch recovers in its own, shorter beat (1.2 s) than its ram
            // (the shared recoverTime, 1.4 s, reused from the Charger's mechanism) — every other kind
            // reads recoverTime unconditionally, since _breakerIsRam is meaningless for them.
            float effectiveRecoverTime =
                (Kind == EnemyKind.Breaker && !_breakerIsRam) ? BreakerPunchRecoverSeconds : recoverTime;

            if (_stateTimer >= effectiveRecoverTime)
            {
                // MV-820 Change 1: a robot that was assigned to a Replicator mid-Telegraph/Lunge
                // finishes that attack first (this Recover beat is the tail of it) — now that it's
                // over, hand off into the seek it was tagged for instead of resuming Chase.
                if (_hasPendingReplicatorSeek)
                {
                    _hasPendingReplicatorSeek = false;
                    Vector3 target = _pendingReplicatorSeekTarget;
                    Current = State.ReplicatorSeeking;
                    _stateTimer = 0f;
                    _seekStallTimer = 0f;
                    _seekLastProgressDist = -1f;
                    _seekElapsedSeconds = 0f;
                    _bar?.SetReplicatorMarker(true);
                    ReplicatorSeekTarget = target;
                    return;
                }
                Current = State.Chase;
                _stateTimer = 0f;
            }
        }

        /// <summary>Whether <see cref="BlinkerSquadDirector"/> may draft this robot into a coordinated
        /// group jump (MV-366) right now: a Blinker, currently chasing (not mid-attack, mid-teleport,
        /// dead, or still walking out of its factory), that can actually see Max and is still outside
        /// melee range — the same fairness/range gate the solo blink in <see cref="TickChase"/> uses,
        /// so a squad jump never warps onto a player it has no business knowing the location of.</summary>
        public bool IsEligibleForGroupTeleport(Vector3 targetPos)
        {
            if (Kind != EnemyKind.Blinker || Current != State.Chase || !_sight.HasSight) return false;
            Vector3 to = targetPos - transform.position; to.y = 0f;
            return to.magnitude > lungeRange;
        }

        /// <summary>Drafts this robot into a squad jump (MV-366): the same charge-up/teleport/land
        /// beat as a solo blink (<see cref="TickTeleport"/> doesn't know or care which triggered it),
        /// just aimed at a shared destination the squad's coordinator already computed instead of this
        /// robot's own flank point. Returns false without side effects if it's no longer eligible —
        /// the coordinator checks first, but state can change between that check and this call.</summary>
        public bool TryBeginGroupTeleport(Vector3 destination)
        {
            if (Kind != EnemyKind.Blinker || Current != State.Chase) return false;

            _teleportTarget = RobotProofCover.ClampDestination(_cc, KeepLandingInArea(destination));   // MV-1542 / MV-1638: resolve once, warn + land at the same point
            Current = State.Teleport;
            _stateTimer = 0f;
            SetTell(windupTell);
            SyncLandingWarning();   // MV-1542
            return true;
        }

        /// <summary>The Blinker's blink (MV-293): a held charge-up (<see cref="telegraphTime"/> doing
        /// double duty as the teleport's own tell, since this kind is never mid-lunge and mid-teleport
        /// at once) then an instant reposition to the flank point <see cref="TickChase"/> already
        /// computed (or the shared point a squad jump drafted this robot toward — <see cref="TryBeginGroupTeleport"/>).
        /// Lands back in Chase, not straight into a lunge — it's now close enough that the very next
        /// tick reads the range and telegraphs normally, same as if it had walked there.</summary>
        private void TickTeleport(float dt)
        {
            if (_stateTimer < telegraphTime) return;

            Vector3 from = transform.position;

            // CharacterController owns its own internal position state; setting the transform directly
            // while it's enabled fights that on the next Move(). Disable around the jump so the
            // controller re-reads the new spot instead of resisting it. MV-1021: routed through the
            // guard — a refused jump leaves this robot at `from` rather than feeding PhysX a bad desc.
            ReleaseLandingWarning();   // MV-1542: gone on the frame the Blinker appears
            // MV-1501: never lands inside robot-proof cover. A Blinker's target was already clamped when the
            // wind-up began (MV-1542) so the warning and the landing are the same point.
            Vector3 landAt = Kind == EnemyKind.Blinker ? _teleportTarget : RobotProofCover.ClampDestination(_cc, _teleportTarget);
            CharacterControllerSafety.SafeReposition(_cc, landAt, "RobotEnemy.TickTeleport");

            // The reposition above is instant with nothing to see (MV-330) — HudSignals carries both
            // points so the VFX layer (CombatVfx) can play the surge/vanish/reappear beat without this
            // state machine knowing or caring what that beat looks like.
            HudSignals.EmitBlinkerTeleported(from, _teleportTarget);

            _teleportTimer = teleportCooldown;
            Current = State.Chase;
            _stateTimer = 0f;
            SetTell(idleTell);
        }

        private void TryContactDamage()
        {
            if (target == null) return;
            // MV-944: a melee lunge that closed the horizontal (XZ) gap to a target standing on the
            // other combat level — directly below/above this robot — must still not land.
            if (!CombatLevel.SameLevel(EnemyNavigation.Map, transform.position, target.position)) return;
            Vector3 to = target.position - transform.position; to.y = 0f;
            if (to.magnitude <= contactRadius)
            {
                _dealtThisLunge = true;
                _targetDamageable ??= target.GetComponent<IDamageable>();
                if (_targetDamageable != null && _targetDamageable.IsAlive)
                {
                    _targetDamageable.TakeDamage(
                        new DamageInfo(contactDamage, transform.position, _lungeDir, _team));
                    // MV-1228/MV-1222: the Breaker's ram also shoves Max back on the hit that ends it.
                    if (Kind == EnemyKind.Breaker)
                        ApplyBreakerKnockbackToPlayer(target, _lungeDir, BreakerRamKnockbackDistance);
                }
            }

            // MV-1228: "punch and ram hit sentinels too" — the ram (TickCharge is this method's only
            // other caller) also damages every live Sentinel it passes through, each at most once per
            // charge (_breakerRamSentinelsHit), with no knockback on them — same "no knockback on them"
            // idiom CorrosiveGlob.DetonateAreaOfEffect already uses for Sentinel.Active. A no-op for
            // every other kind that calls this method.
            if (Kind == EnemyKind.Breaker) TryBreakerRamHitSentinels();
        }

        private void TryBreakerRamHitSentinels()
        {
            IReadOnlyList<Sentinel> sentinels = Sentinel.Active;
            for (int i = 0; i < sentinels.Count; i++)
            {
                Sentinel s = sentinels[i];
                if (s == null || !s.IsAlive || _breakerRamSentinelsHit.Contains(s)) continue;
                Vector3 toSentinel = s.transform.position - transform.position; toSentinel.y = 0f;
                if (toSentinel.magnitude > contactRadius) continue;
                _breakerRamSentinelsHit.Add(s);
                s.TakeDamage(new DamageInfo(contactDamage, transform.position, _lungeDir, _team));
            }
        }

        /// <summary>MV-1228/MV-1222: shoves Max away from this robot via
        /// <see cref="PlayerController.ApplyForcedMove"/> — the Breaker's punch and ram are this
        /// mechanism's first production caller (MV-1222 only built and tested it directly). Speed is
        /// shared (<see cref="BreakerForcedMoveSpeed"/>); duration is derived from the per-move
        /// <paramref name="distance"/> so each move's own authored knockback distance
        /// (speed * duration) lands exactly. A no-op if <paramref name="targetTransform"/> carries no
        /// <see cref="PlayerController"/> (a Sentinel never does — Sentinels are handled separately,
        /// with no knockback, by <see cref="TryBreakerRamHitSentinels"/>/<see cref="ResolveBreakerPunchHit"/>).</summary>
        private static void ApplyBreakerKnockbackToPlayer(Transform targetTransform, Vector3 direction, float distance)
        {
            if (!targetTransform.TryGetComponent(out PlayerController player)) return;
            player.ApplyForcedMove(direction * BreakerForcedMoveSpeed, distance / BreakerForcedMoveSpeed,
                ForcedMoveSource.Knockback);
        }

        /// <summary>MV-1442: the neighbour push-apart (MV-321) for THIS robot right now, from the shared
        /// grid at <see cref="EffectiveMinSeparation"/>. Every state that moves the robot itself reads it,
        /// not only <see cref="TickChase"/>. Every robot is in the grid whatever its state (Telegraph, Lunge
        /// and Recover included), so none is ever exempt as a neighbour.</summary>
        private Vector3 SeparationPush()
        {
            _separationGrid.CollectNearby(Uid, transform.position, EffectiveMinSeparation, _separationScratch);
            return EnemySeparation.Push(transform.position, _separationScratch, EffectiveMinSeparation, Uid) * SeparationGain;
        }

        /// <summary>MV-1442: weight of the push against a robot's own heading. The raw push is at most
        /// (min distance - distance) per neighbour, which a slow body (Bruiser, 0.46 m/s) on a unit heading
        /// could not outrun from a heap; quadrupled, an overlapped robot sidesteps instead of shuffling forward.</summary>
        private const float SeparationGain = 4f;

        /// <summary>MV-1442: a robot that is standing (holding a band, a post or an Arc Striker hold) is still
        /// shoved clear of whoever crowds it — a slide along the push at up to move speed, without turning it
        /// away from Max. <paramref name="anchor"/>/<paramref name="maxOffset"/>: a robot holding a post is
        /// never pushed more than <paramref name="maxOffset"/> from it (the outward part of the push is dropped
        /// at the limit), and walks back once clear.</summary>
        private void NudgeApart(float dt, Vector3 push, Vector3? anchor = null, float maxOffset = 0f)
        {
            push.y = 0f;
            if (anchor.HasValue)
            {
                Vector3 off = transform.position - anchor.Value; off.y = 0f;
                if (off.magnitude >= maxOffset && off.sqrMagnitude > 1e-6f)
                {
                    Vector3 outward = off.normalized;
                    float along = Vector3.Dot(push, outward);
                    if (along > 0f) push -= outward * along;
                }
            }
            if (push.sqrMagnitude < 1e-6f) return;
            float mag = Mathf.Min(1f, push.magnitude);
            CharacterControllerMotion.SafeMove(_cc, push.normalized * (EffectiveMoveSpeed * mag * dt));
        }

        private void FaceAndMove(Vector3 dir, float speed, float dt)
        {
            if (dir.sqrMagnitude > 0.001f)
            {
                RotateToward(dir, dt);
                CharacterControllerMotion.SafeMove(_cc, dir * speed * dt); // MV-386
            }
        }

        /// <summary>Turns toward <paramref name="dir"/> at a capped rate (MV-434) instead of
        /// snapping instantly via <c>Quaternion.LookRotation</c> — the snap is what read as a rapid
        /// spin once a robot pinned against Max made <paramref name="dir"/> numerically unstable
        /// frame to frame. Capping the RATE means an unreliable direction still reads as a fast
        /// turn, however often it flips, rather than a strobe.</summary>
        public void RotateToward(Vector3 dir, float dt)
        {
            Quaternion target = Quaternion.LookRotation(dir, Vector3.up);
            float maxDeg = EnemyBodySeparation.DefaultMaxTurnDegreesPerSecond * dt;
            if (IsShieldedTurnCapped) // MV-1358: share the facing tick's per-frame yaw budget
            {
                maxDeg = Mathf.Min(maxDeg, Mathf.Max(0f, _shieldedYawBudget));
                Quaternion before = transform.rotation;
                transform.rotation = Quaternion.RotateTowards(before, target, maxDeg);
                _shieldedYawBudget -= Quaternion.Angle(before, transform.rotation);
                return;
            }
            transform.rotation = Quaternion.RotateTowards(transform.rotation, target, maxDeg);
        }

        /// <summary>Enforces <see cref="MinBodyDistance"/> against Max's CURRENT position (MV-434)
        /// — never against wherever this robot was chasing toward, which may already be stale.
        /// Disables the <see cref="CharacterController"/> around the correction, same idiom as
        /// <see cref="TickTeleport"/>'s reposition, so it doesn't fight the controller's own
        /// internal position state on the next <c>Move()</c>.</summary>
        private void ClampBodySeparation()
        {
            if (_playerTarget == null) return;
            Vector3 corrected = EnemyBodySeparation.Clamp(transform.position, _playerTarget.position, MinBodyDistance);
            if (corrected == transform.position) return;
            CharacterControllerSafety.SafeReposition(_cc, ProofClamp(corrected), "RobotEnemy.ClampBodySeparation");   // MV-1501
        }

        /// <summary>Remember the last piece of world geometry we walked into, so the chase can steer
        /// along it (YT-68). Ground contacts are ignored (they're not in the way), and so is anything
        /// with a CharacterController — Max, the boss and other robots are things to walk INTO, not
        /// around.</summary>
        private void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (Mathf.Abs(hit.normal.y) >= 0.5f) return;                       // floor/ramp, not a wall
            if (hit.collider.TryGetComponent<CharacterController>(out _)) return; // a character
            HandleWallContact(hit.collider, hit.normal);
        }

        /// <summary>The actual wall-contact reaction, split out from <see cref="OnControllerColliderHit"/>
        /// so an EditMode test can drive it directly with a bare <see cref="Collider"/> — Unity's
        /// <see cref="ControllerColliderHit"/> has no public constructor. MV-586: a robot's body blocked
        /// by the active Force Field bubble never reaches Max's contact radius, so it never drains the
        /// shield through the ordinary damage path — the bubble is the wall, so this is the only seam
        /// that ever sees the ram. Rate-limited to this robot's own attack cadence
        /// (<see cref="_forceFieldRamCooldownTimer"/>) so a robot pressed against the bubble ticks it
        /// down at that pace, not per frame. Steering (<see cref="_wallLatch"/>) is unaffected either
        /// way — the bubble keeps physically blocking exactly as before.</summary>
        private void HandleWallContact(Collider collider, Vector3 normal)
        {
            if (_forceFieldRamCooldownTimer <= 0f &&
                collider.TryGetComponent<ForceFieldBubble>(out var bubble))
            {
                bubble.ReportRam(contactDamage);
                _forceFieldRamCooldownTimer = Mathf.Max(recoverTime, MinForceFieldRamInterval);
            }
            _wallLatch.NoteHit(normal);

            // MV-707: a Cart Charger mid-charge that rams a wall/cover/deck-column is stunned rather
            // than simply steering along it like every other kind's ordinary wall contact — scoped to
            // Kind == Charger && Current == State.Lunge so an idle Charger merely walking into a wall
            // (or any other kind ramming the same wall) is completely unaffected.
            if (Kind == EnemyKind.Charger && Current == State.Lunge)
            {
                EnterRecover();
                Stun(ChargerWallStunSeconds, ChargerWallStunDamageMultiplier);
            }
            // MV-1228: the Breaker's own ram reuses the Charger's TickCharge wholesale (see TickLunge's
            // dispatch) but stuns for its own, longer duration (1.5 s vs the Charger's 1.2 s) at the same
            // damage-taken penalty — gated on _breakerIsRam so a mid-cycle punch (which never reaches
            // Lunge via a wall) can never trip this.
            else if (Kind == EnemyKind.Breaker && Current == State.Lunge && _breakerIsRam)
            {
                EnterRecover();
                Stun(BreakerWallStunSeconds, BreakerWallStunDamageMultiplier);
            }
        }

        private const float ChargerWallStunSeconds = 1.2f;
        private const float ChargerWallStunDamageMultiplier = 1.5f;

        // --- MV-1228: the Breaker ----------------------------------------------------------------
        // All of the Breaker's own attack-specific numbers live here as plain constants rather than on
        // EnemyArchetype, the same "single-kind mechanic, not a shared stat" footing ChargerWallStunSeconds
        // above already uses — only the fields every kind shares (body/collider, moveSpeed, maxHealth,
        // and the ram's own telegraph/lunge/recover/contact numbers, which the Breaker reuses from the
        // Charger's exact mechanism) live on EnemyArchetype.Breaker.
        private const float BreakerRamMinRange = 6f;    // the ram's engage floor; lungeRange (12 m) is the ceiling
        private const float BreakerWallStunSeconds = 1.5f;
        private const float BreakerWallStunDamageMultiplier = 1.5f;

        private const float BreakerPunchRange = 2.2f;
        private const float BreakerPunchTelegraphSeconds = 0.6f;
        private const float BreakerPunchRecoverSeconds = 1.2f;   // telegraph(0.6) + strike(~0) + this = 1.8 s cadence
        private const float BreakerPunchDamage = 28f;
        private const float BreakerPunchArcRadius = 2.5f;
        private const float BreakerPunchArcHalfAngleDegrees = 45f;   // a 90 deg arc, 45 deg either side of facing

        // MV-1222's shared push speed for both of the Breaker's knockbacks — only the duration differs,
        // so distance (speed * duration) lands on each move's own authored number.
        private const float BreakerForcedMoveSpeed = 10f;
        private const float BreakerPunchKnockbackDistance = 3f;
        private const float BreakerRamKnockbackDistance = 4f;

        private const int BreakerMaxAwakePerArea = 2;

        /// <summary>MV-1238: "at most 2 awake per area" — the ticket's own cap.</summary>
        private const int TractorMaxAwakePerArea = 2;

        /// <summary>MV-1244: "at most 3 awake per area" — the ticket's own cap.</summary>
        private const int WelderMaxAwakePerArea = 3;

        /// <summary>MV-1244: how much HP/s a Welder restores to the cradle it is currently repairing —
        /// the ticket's own authored rate.</summary>
        private const float WelderRepairPerSecond = 15f;

        private void ApplyGravity(float dt)
        {
            if (_cc.isGrounded && _verticalVel < 0f) _verticalVel = -2f;
            _verticalVel -= gravity * dt;
            CharacterControllerMotion.SafeMove(_cc, Vector3.up * _verticalVel * dt); // MV-386
        }

        /// <summary>MV-952: teleports this robot back to solid ground once <see cref="_fallRecovery"/>
        /// trips — same disable/set/enable shape <see cref="MaxWorlds.Player.PlayerController"/> and
        /// <see cref="Sentinel"/> already use so <see cref="_cc"/>'s cached internal state doesn't fight
        /// the jump. Clears the accumulated fall speed too, so the very next tick doesn't read as still
        /// falling and immediately start re-accumulating gravity from a large negative <see cref="_verticalVel"/>.
        /// Named distinctly from <see cref="State.Recover"/>/<see cref="TickRecover"/> above — that state
        /// is this robot's post-attack wind-down, an unrelated mechanic that happens to share the word.</summary>
        private int _spawnAreaIndex;   // MV-1638: last non-zero AreaIndex, survives nothing but this life
        private float _areaNetTimer;
        private bool _areaNetLogged;

        /// <summary>MV-1494: the safety net. Every <see cref="AreaContainment.CheckInterval"/> s a live robot
        /// that stands more than <see cref="AreaContainment.EscapeSlack"/> beyond its own area's inner wall face
        /// (and not in a zone linked to it) is moved to the nearest free interior point, logged once per life.</summary>
        private void TickAreaContainment(float dt)
        {
            _areaNetTimer += dt;
            if (_areaNetTimer < AreaContainment.CheckInterval) return;
            _areaNetTimer = 0f;
            RescueIfEscaped();
        }

        /// <summary>MV-1638: the 1 s net's body, also run by the Parts Cache census. Rescues an escaped robot whatever its
        /// state - only a dead robot or one being drawn in / held by a trap is excluded. A disabled controller is bypassed by
        /// moving the transform directly; an unstamped <see cref="AreaIndex"/> falls back to the zone the robot spawned in.</summary>
        public bool RescueIfEscaped()
        {
            if (!IsAlive || IsBeingDrawnIn || _trapHeld) return false;
            MapData map = EnemyNavigation.Map;
            int area = AreaIndex > 0 ? AreaIndex : _spawnAreaIndex;
            MapZone zone = AreaContainment.ZoneOfArea(map, area);
            Vector3 p = transform.position;
            if (zone == null || !AreaContainment.IsEscaped(map, zone, p)) return false;

            Vector3 to = AreaContainment.NearestFreeInterior(map, zone, p);
            if (!_areaNetLogged)
            {
                _areaNetLogged = true;
                string cause = _seekElapsedSeconds >= GuaranteedArrivalSeconds && Current == State.ReplicatorSeeking
                    ? "replicator guaranteed-arrival glide"
                    : Current == State.ReplicatorSeeking ? "replicator seek" : IsHitHeld ? "weapon push" : "unknown";
                Debug.LogWarning($"[AreaContainment] {Kind} of area {area} escaped to {p} (state {Current}, cause {cause}); moved to {to}");
            }
            _walkOutActive = false;
            if (_cc != null && _cc.enabled)
                CharacterControllerSafety.SafeReposition(_cc, RobotProofCover.ClampDestination(_cc, to), "RobotEnemy.AreaContainment");   // MV-1501; MV-1642: a rescue is a jump - the walk-style ProofClamp refused to cross the wall it was rescuing the robot from
            else
                transform.position = to;
            _verticalVel = 0f;
            return true;
        }

        /// <summary>MV-1642: true when this live robot stands outside its own area's interior (in a wall's volume or the
        /// void included; a void point is never a zone). Doorway-linked zones do not count as outside.</summary>
        public bool IsOutsideOwnArea
        {
            get
            {
                MapData map = EnemyNavigation.Map;
                MapZone zone = AreaContainment.ZoneOfArea(map, AreaIndex > 0 ? AreaIndex : _spawnAreaIndex);
                return zone != null && AreaContainment.IsEscaped(map, zone, transform.position);
            }
        }

        /// <summary>MV-1638: a teleport/blink destination is always inside this robot's own area interior.</summary>
        private Vector3 KeepLandingInArea(Vector3 dest)
        {
            MapData map = EnemyNavigation.Map;
            MapZone zone = AreaContainment.ZoneOfArea(map, AreaIndex > 0 ? AreaIndex : _spawnAreaIndex);
            if (zone == null || AreaContainment.FitsInterior(map, zone, dest)) return dest;
            Vector3 q = AreaContainment.NearestFreeInterior(map, zone, dest);
            q.y = dest.y;
            return q;
        }

        private void RecoverFromFall(Vector3 position)
        {
            CharacterControllerSafety.SafeReposition(_cc, RobotProofCover.ClampDestination(_cc, position), "RobotEnemy.RecoverFromFall");   // MV-1501
            _verticalVel = 0f;
        }

        // --- IDamageable ---
        public void TakeDamage(in DamageInfo info)
        {
            if (!IsAlive) return;
            if (_cutsceneFrozen) return;   // MV-1081: untouchable while a cutscene holds this robot
            if (!IsDamageable) return;   // MV-688: a submerged/rattling/re-submerging Lurker is invulnerable
            // Friendly-fire rejection: an enemy never damages another enemy, whatever
            // path delivered the hit. Logged so any same-team source is visible.
            if (!DamageRules.Applies(info.Attacker, Team))
            {
                Debug.Log($"[RobotEnemy] rejected same-team damage from {info.Attacker} at {info.Point}");
                return;
            }
            // MV-980: a hit wakes a sleeping garrison robot immediately — DormantWakeScheduler's own
            // <=10 Hz pass is a wake-by-SIGHT bound only; taking damage has never waited on it.
            if (IsDormant) Activate();
            // MV-1016: any real (non-friendly-fire) hit interrupts a Splicer's channel, per the
            // ticket's own change spec ("damage to the Splicer during the channel cancels it"). A
            // lethal hit still reaches Die() below, whose own CancelSpliceChannel call is then a no-op
            // (already cancelled here).
            if (IsChannelingSplice) CancelSpliceChannel();
            // MV-1281: a Shielded elite's front-arc plate deflects a front hit entirely (x0, never
            // merely reduced) — checked and handled BEFORE the amount/health maths below, since a
            // deflected hit never reduces health at all and shows its own spark instead of the ordinary
            // hit flash. See ShieldedFrontArcMultiplier's own doc comment.
            if (ShieldedFrontArcMultiplier(info.Direction) <= 0f)
            {
                // MV-1457: the plate has its own HP; a front hit damages it, never the body. Overflow is
                // not carried to the body. At 0 the plate falls off and this becomes a plain elite.
                float plateHit = Mathf.Min(PlateHealthCurrent, info.Amount * DamageTakenMultiplier);
                PlateHealthCurrent -= plateHit;
                HudSignals.EmitDamage(transform.position, plateHit);
                HudSignals.EmitShieldDeflected(transform.position, info.Direction); // spark + clang
                if (PlateHealthCurrent <= 0f)
                {
                    PlateHealthCurrent = 0f;
                    Affix = EliteAffix.None; // drops "SHIELDED" label, plate visual and the turn cap
                }
                return;
            }
            // MV-1284: a Shield Projector's dome deflects a player-side hit entirely (x0, never
            // merely reduced) for anything standing inside it — checked after Shielded's own
            // front-arc plate (a different robot's own elite affix) and before the amount/health
            // maths below, same "handled before health maths, own VFX instead of the ordinary hit
            // flash" shape. See ProjectorDomeMultiplier's own doc comment for the exclusion list.
            if (ProjectorDomeMultiplier(info.Attacker) <= 0f)
            {
                HudSignals.EmitDomeBlocked(info.Point);
                return;
            }
            // MV-691: CORRODED amplifies the incoming hit itself, same rule PlayerHealth.TakeDamage
            // applies (20 -> 25 at the ticket's own 1.25x). MV-715: the Dredge Hulk's front-arc armour
            // multiplies it back down for a hit that arrived from in front — see
            // DredgeHulkFrontArcMultiplier's own doc comment.
            float amount = info.Amount * DamageTakenMultiplier * DredgeHulkFrontArcMultiplier(info.Direction);
            // MV-1285 point 3: a live Linked elite splits every hit it takes 50/50 with its partner —
            // half stays on THIS robot through the rest of this normal path (the multipliers above
            // already applied), half forwarded directly to the partner's health via
            // ApplyLinkedDamageShare, which never re-enters TakeDamage (point 3's own "without
            // re-splitting — no recursion"). A captured elite's own Team flips off Enemy, which
            // suppresses this the same way it already suppresses every other affix behaviour.
            if (IsElite && Affix == EliteAffix.Linked && Team == Team.Enemy &&
                LinkedPartner != null && LinkedPartner.IsAlive)
            {
                amount *= 0.5f;
                LinkedPartner.ApplyLinkedDamageShare(amount);
            }
            _health -= amount;
            // Floating damage number (YT-30 HUD). No-op if nothing is listening (tests).
            HudSignals.EmitDamage(transform.position, amount);
            if (_health <= 0f) Die(info.Direction);
            else SetTell(Color.white); // brief hit flash; next state tick restores
        }

        /// <summary>MV-1285 point 3: applies this robot's HALF of its Linked partner's hit directly to
        /// health — no Shielded/dome gating, no further multipliers, and (critically) no re-entry into
        /// <see cref="TakeDamage"/>'s own Linked-split check, so a shared hit can never recurse into a
        /// third share. Called only by the other half of the pair, from its own <see cref="TakeDamage"/>.</summary>
        private void ApplyLinkedDamageShare(float amount)
        {
            if (!IsAlive) return;
            _health -= amount;
            HudSignals.EmitDamage(transform.position, amount);
            if (_health <= 0f) Die(Vector3.forward);
            else SetTell(Color.white);
        }

        private void Die(Vector3 fromDir, bool grantsDrops = true)
        {
            // MV-428: death mid-Telegraph/Lunge must not leak the attack token — nothing else on
            // this path ever visits Recover to release it.
            if (_holdsAttackToken) { LungeTokenPool.Release(); _holdsAttackToken = false; }
            // MV-716: a Splicer killed mid-channel must cancel it (releasing the world-wide splice lock)
            // rather than let TickSpliceChannel discover it next tick — AC1's "killing the Splicer at
            // 2.0s leaves the Sentinel on Max's team" needs this to take effect the instant death lands,
            // not on the next tick that may never come once this robot is deactivated below. A robot
            // that dies while converted (e.g. to lethal burnout AoE from another conversion) frees its
            // slot the same way.
            if (IsChannelingSplice) CancelSpliceChannel();
            if (IsConverted) { _converted.Remove(this); IsConverted = false; }
            // MV-1283 point 2: a Molten elite's trail dies with it.
            ClearMoltenPatches();
            // MV-1284 point 4: this robot's own dome (if any) drops at once.
            CollapseDomeVisual();
            // MV-1286: this robot's own Jammer field (if any) drops at once.
            HideJammerFieldImmediate();
            // MV-1344: an ORBITAL's missiles pop within 0.3 s of its death.
            _orbital?.PopAll();
            _arcStriker?.Cancel();   // MV-1426: a dead ARC STRIKER's live mark drops with no strike.
            _rifle?.Cancel();        // MV-1429: ... and a dead marksman's aim line.
            // MV-1285 point 4: this robot's death snaps the Linked tether and starts its live
            // partner's own revenge-heal countdown — read LinkedPartner BEFORE BreakLink clears it.
            if (IsElite && Affix == EliteAffix.Linked && LinkedPartner != null && LinkedPartner.IsAlive)
                LinkedPartner.BeginLinkRevengeCountdown();
            BreakLink();
            Current = State.Dead;
            ReleaseLandingWarning();   // MV-1542
            // Kill → HUD converts to XP + a SPARKS pickup and advances arena/boss (YT-30).
            // The death VFX also hangs off this signal (CombatVfx, YT-48).
            HudSignals.EmitEnemyKilled(transform.position);
            // Announce the death to the drop system (YT-131); it decides whether loot falls out of
            // this kind. The enemy stays ignorant of pickups — the policy lives in PickupDirector.
            // MV-1122: grantsDrops is false for a clean-up safety-net kill (KillWithoutDrops) — the
            // player never fought this robot, so it must not pay out either.
            // MV-1396: a relay-added robot (or the first twin of a drop-less input) pays out nothing.
            if (grantsDrops && !NoDrops) MaxWorlds.Pickups.DropSignals.EmitRobotDied(transform.position, Kind);
            // MV-1278: an elite's bonus drop — exactly one Supercell, in ADDITION to whatever the
            // ordinary drop signal above already grants, never on a clean-up/safety-net kill
            // (grantsDrops false) — a robot the player never fought must not pay out extra either.
            if (grantsDrops && !NoDrops && IsElite)
                MaxWorlds.Pickups.PickupDirector.EnsureInstalled()
                    .PlaceEliteSupercell(transform.position);   // MV-1384: counts against the area's one Supercell
            // MV-1321: the KEY elite's VaultKey drops on ANY kill path through Die — a genuine kill OR a
            // clean-up safety-net kill (grantsDrops false) — never gated on grantsDrops the way the
            // elite Supercell bonus above is: the ticket calls this out by name ("if it is removed
            // without a kill (despawn, finale clean-up), the key still drops"), so a KEY elite must never
            // be the one robot whose loot a safety net can silently swallow. Despawn() below carries the
            // identical call for the one removal path that never reaches Die at all.
            if (CarriesKey) DropVaultKey();
            // MV-705: a Sludger's whole gimmick — killing it isn't the end. Gated on grantsDrops too
            // (MV-1122): a forced clean-up kill splitting into MORE robots would fight the exact thing
            // the thinning/hard-limit layers exist to guarantee (the area actually empties).
            if (grantsDrops && Kind == EnemyKind.Sludger) SpawnSludgerSplit();
            Died?.Invoke(this);
            gameObject.SetActive(false);
        }

        /// <summary>MV-1122: kills this robot immediately through the ordinary death path (VFX, score)
        /// but WITHOUT loot — what the final area's clean-up phase's safety nets (a robot outside the
        /// area's own footprint, one the unreachable check gives up on, the no-progress thinner, the
        /// hard time limit) call, so a robot the player never actually fought never pays out either,
        /// while the kill still reads as a kill rather than a silent despawn. <see cref="Despawn"/> is
        /// not this: it also suppresses the kill signal and death VFX entirely, which is right for
        /// resetting an arena the player has left, not for a robot dying in front of them.</summary>
        public void KillWithoutDrops()
        {
            if (!IsAlive) return;
            Die(Vector3.forward, grantsDrops: false);
        }

        private const float SludgerSplitOffset = 0.6f;
        private const int SludgerSplitCount = 4; // MV-924: was 2 (either side on X); now all four compass points
        private const float SludgerSplitNoReplicateSeconds = 8f;
        private const float SludgerPuddleRadius = 2f;
        private const float SludgerPuddleDuration = 4f;

        /// <summary>MV-705: a Sludge Drone's death spawns Rushers (a world's own override
        /// reskins/restats them — World 2's Scrap Rat, MV-701) at half health and a temporary sludge
        /// puddle at the death point. MV-924 raised the split count from two (either side on X) to
        /// <see cref="SludgerSplitCount"/> four, one at each compass point (+X, -X, +Z, -Z) — all four
        /// still <see cref="SludgerSplitOffset"/> from the death point and so still inside the puddle.
        /// Spawned AWAKE (no Dormant/emergence beat, per the ticket) and tagged
        /// <see cref="TagNoReplicate"/> so a fresh batch can't immediately walk back into the box that
        /// quadrupled it. The splits themselves are never counted as authored composition (the ticket's
        /// own wording) — only <see cref="ActiveCount"/>, same as any other live robot.
        ///
        /// MV-966: pulled from <see cref="AreaAccumulationDirector.TakeForSplit"/> — the same pool
        /// garrison robots come from — and returns to it on death via the <c>Died</c> subscription that
        /// pool already wires up on every instance it hands out, rather than the old standalone
        /// <c>GameObject.CreatePrimitive</c> build (never pooled, never destroyed, only
        /// <c>SetActive(false)</c> on death — up to 324 extra robots orphaned over a World 2 run). A
        /// Sludger dying with no <see cref="AreaAccumulationDirector"/> in the scene (a bare EditMode
        /// fixture) simply spawns no splits — there is no pool to draw one from or return it to.</summary>
        private void SpawnSludgerSplit()
        {
            Vector3 deathPos = transform.position;
            var areaDirector = FindFirstObjectByType<AreaAccumulationDirector>();
            if (areaDirector != null)
            {
                WorldConfig worldCfg = areaDirector.ActiveWorldConfig;
                EnemyArchetype rusherArchetype = EnemyArchetype.For(EnemyKind.Rusher, worldCfg);

                for (int i = 0; i < SludgerSplitCount; i++)
                {
                    Vector3 offset;
                    switch (i)
                    {
                        case 0: offset = new Vector3(SludgerSplitOffset, 0f, 0f); break;
                        case 1: offset = new Vector3(-SludgerSplitOffset, 0f, 0f); break;
                        case 2: offset = new Vector3(0f, 0f, SludgerSplitOffset); break;
                        default: offset = new Vector3(0f, 0f, -SludgerSplitOffset); break;
                    }
                    Vector3 pos = deathPos + offset;

                    RobotEnemy e = areaDirector.TakeForSplit(EnemyKind.Rusher, rusherArchetype);
                    e.transform.SetPositionAndRotation(pos, Quaternion.identity);
                    e.gameObject.SetActive(true);
                    e.SetHealthFraction(0.5f);
                    e.TagNoReplicate(SludgerSplitNoReplicateSeconds);
                    IgnorePlayerCollision(e.gameObject);
                }
            }

            // Deterministic-from-position seed (MV-769), not Random — same idiom as
            // StormdrainDressing.DeterministicYaw — so the puddle's irregular outline varies per death
            // site without needing an authored per-instance value.
            int puddleSeed = Mathf.RoundToInt(deathPos.x * 977f + deathPos.z * 733f);
            SludgePuddle.Spawn(deathPos, SludgerPuddleRadius, SludgerPuddleDuration, puddleSeed);
        }

        /// <summary>Robots must never be able to WALL MAX IN (YT-74) — the same rule
        /// <see cref="EnemySpawner.LetThePlayerThrough"/> already gives a shed-spawned robot, reused
        /// here for a robot born mid-arena instead of at a factory's mouth.</summary>
        private static void IgnorePlayerCollision(GameObject enemy)
        {
            var p = GameObject.FindGameObjectWithTag("Player");
            if (p == null) return;
            Collider[] playerColliders = p.GetComponents<Collider>();
            Collider[] enemyColliders = enemy.GetComponents<Collider>();
            foreach (Collider ec in enemyColliders)
            {
                if (ec == null) continue;
                foreach (Collider pc in playerColliders)
                {
                    if (pc == null) continue;
                    Physics.IgnoreCollision(ec, pc, true);
                }
            }
        }

        /// <summary>Remove this robot WITHOUT counting it as a kill (MV-427): no kill signal, no loot,
        /// no death VFX — just the same <see cref="Died"/>/pooling handshake <see cref="Die"/> ends
        /// on, so <c>AreaAccumulationDirector</c> still frees its spawn-queue slot and reclaims the
        /// instance. What wipes an arena's robots when Max dies in it and the room resets to its
        /// authored composition; a robot vanishing this way was never "defeated", so it must not
        /// grant a kill count, cells, or a part.</summary>
        public void Despawn()
        {
            if (!IsAlive) return;
            if (_holdsAttackToken) { LungeTokenPool.Release(); _holdsAttackToken = false; } // MV-428
            Current = State.Dead;
            ReleaseLandingWarning();   // MV-1542
            _health = 0f;
            _orbital?.PopAll();   // MV-1344
            // MV-1321: see Die's own identical comment — a KEY elite's key must drop even through the
            // one removal path that never calls Die at all (Max dying resets the arena).
            if (CarriesKey) DropVaultKey();
            Died?.Invoke(this);
            gameObject.SetActive(false);
        }

        /// <summary>MV-1321: places this KEY elite's VaultKey at its own position — called by <see cref="Die"/>
        /// (unconditionally of <c>grantsDrops</c>) and <see cref="Despawn"/>, the only two removal paths
        /// this robot ever goes through. Resolves which vault the key opens via
        /// <see cref="MaxWorlds.Factories.Vault.NearestId"/> (the nearest still-closed registered vault —
        /// a tight-slice world authors one vault per area, so "nearest" stands in for "this area's
        /// vault"); a no-op if no vault is registered at all (a world with no vaults authored anywhere).</summary>
        private void DropVaultKey()
        {
            string vaultId = MaxWorlds.Factories.Vault.NearestId(transform.position);
            if (string.IsNullOrEmpty(vaultId)) return;
            MaxWorlds.Pickups.PickupDirector.EnsureInstalled().PlaceVaultKeyAt(transform.position, vaultId);
        }

        private void SetTell(Color c)
        {
            if (tellRenderer == null) return;
            tellRenderer.GetPropertyBlock(_mpb);
            _mpb.SetColor("_BaseColor", c);
            _mpb.SetColor("_EmissionColor", c);
            tellRenderer.SetPropertyBlock(_mpb);
        }

    }
}
