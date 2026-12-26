using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.VFX;
using MaxWorlds.Weapons;

namespace MaxWorlds.Factories
{
    /// <summary>
    /// Assembly Cradle — the Mothership's robot-building machine (MV-1223, behaviour only; the look —
    /// gantry frame, visible build stages, red corner turrets — is MV-1227). Follows the
    /// Replicator/MowerHutch shape rather than inventing a new one: <see cref="DestructibleHealth"/> for
    /// HP, and an attached <see cref="EnemySpawner"/> immediately <see cref="EnemySpawner.Stop"/>'d —
    /// this cradle drives its own flat 4.0 s build cadence (never the spawner's own Invasion-ramped one)
    /// and emits on demand via <see cref="EnemySpawner.SpawnExact"/>, the same "never ticks its own
    /// cadence" idiom <see cref="Replicator"/> uses for its doubled twins.
    ///
    /// Builds one robot every <see cref="BuildSeconds"/> while Max stands in its area
    /// (<see cref="SetMaxInArea"/>), capped at <see cref="MaxAliveSpawned"/> alive at once — the build
    /// timer is held at zero while the cap is full (Lee's "then stops") and only starts counting again
    /// once a slot frees, so a replacement always lands a FULL cycle after the kill that freed it, never
    /// sooner. A kill mid-cycle never completes: <see cref="OnDestroyed"/> reads whether a build was in
    /// progress off that same timer, with no separate "pending robot" flag that could fall out of sync
    /// with it.
    /// </summary>
    [RequireComponent(typeof(EnemySpawner))]
    [MaxWorlds.Core.PerfSection("assembly_cradle")]
    public sealed class AssemblyCradle : MonoBehaviour, IDamageable, IFactoryBody, IHealthReadout, IRepairable, IFittingHost
    {
        /// <summary><see cref="Standby"/> (MV-1297) is the "room-starved" state: a build was about to
        /// start but the field-wide robot budget had no room, so this cradle never played the animation
        /// at all — distinct from <see cref="None"/>, which is simply idle (out of range or between
        /// cycles with room to spare).</summary>
        public enum BuildStage { None, Standby, Frame, Plates, Done }

        // MV-1683: build time and alive cap are per-instance, read from the device production table for the
        // cradle's own area (DeviceProduction.cradleIntervalSeconds / cradleAliveCap). The frame / plates stages
        // keep their 1.5/4 and 3.0/4 ratios of the build.
        private DeviceProduction _production = new DeviceProduction();
        private int _prodArea = 1;
        private int _prodAreaCount = 1;

        /// <summary>MV-1683: binds this cradle to its world's production table and the area it sits in.</summary>
        public void SetProduction(DeviceProduction production, int area, int areaCount)
        {
            _production = production ?? new DeviceProduction();
            _prodArea = Mathf.Max(1, area);
            _prodAreaCount = Mathf.Max(1, areaCount);
        }

        public float BuildSeconds => Mathf.Max(0.1f, DeviceProduction.At(_production.cradleIntervalSeconds, _prodArea, _prodAreaCount));
        public float FrameAtSeconds => BuildSeconds * (1.5f / 4f);
        public float PlatesAtSeconds => BuildSeconds * (3.0f / 4f);
        public int MaxAliveSpawned => DeviceProduction.AtInt(_production.cradleAliveCap, _prodArea, _prodAreaCount);

        /// <summary>MV-1297 (Lee-approved 27 Oct): a cradle builds only while Max is within this of it —
        /// measured horizontally, "(same level)", the same ignore-Y convention Replicator's own queue
        /// arrival check uses. The thin red floor ring at this radius is the player-visible version of
        /// the same number.</summary>
        public const float ProximityRadius = 10f;

        /// <summary>MV-1297: how often a STANDBY cradle re-checks <see cref="EnemySpawner.HasGlobalRoom"/>
        /// — never every frame, so 47 room-starved cradles don't all hammer the same static check every
        /// Update.</summary>
        private const float StandbyRetrySeconds = 0.5f;

        /// <summary>MV-1297: one full dim-to-bright-to-dim cycle of the STANDBY top-lens pulse — "a slow
        /// pulse" per the ticket, not the Jammer field's 1 s cadence.</summary>
        private const float StandbyPulsePeriodSeconds = 2f;

        /// <summary>A robot destroyed mid-build drops this many Parts (PickupKind.PowerCell) at the bay
        /// instead of ever completing.</summary>
        public const int ScrapParts = 3;

        /// <summary>A cradle destroyed idle (no build in progress) pays out this many Power Cells
        /// (PickupKind.PowerCellSecondary) and this many Parts (PickupKind.PowerCell) — PickupKind's own
        /// names are the pre-rename C# ones; see PickupWallet's doc for which is which to the player.</summary>
        public const int PayoutCells = 15;
        public const int PayoutParts = 10;

        /// <summary>MV-1359: the Parts an idle-destroyed cradle pays in 0-based <paramref name="worldIndex"/> --
        /// the world row's <see cref="MaxWorlds.Arena.WorldDefinition.CradlePayoutParts"/> when set, else <see cref="PayoutParts"/>.</summary>
        public static int PayoutPartsFor(int worldIndex)
        {
            int perWorld = MaxWorlds.Arena.WorldCatalog.Get(worldIndex).CradlePayoutParts;
            return perWorld > 0 ? perWorld : PayoutParts;
        }

        /// <summary>Same tier HP as every other machine (MowerHutch.factoryHealth / Replicator.ReplicatorHealth).</summary>
        private const float CradleHealth = 474.75f;

        private const float OutPadHalfWidth = 1.0f; // half of the ticket's 2x2 m out pad
        private const float DropScatterRadius = 0.6f;

        // --- MV-1227: the look — health bar sizes follow MowerHutch/Replicator's own world-bar
        // convention, scaled for the ticket's taller 3x3x3 m frame. ---
        private const float BarHeightAboveCentre = 2.6f;
        private const float BarWorldWidth = 1.8f;

        // --- MV-1297/MV-1337: the proximity ring's own thin-red tint and the STANDBY lens's dim rest
        // colour. Alpha 0.35 and the width/dash numbers below are MV-1337's fix for the ring reading
        // as a huge blurred haze at this radius — see DashedRingMesh's own doc for why. ---
        private static readonly Color ProximityRingColor = new Color(0.9f, 0.15f, 0.15f, 0.35f);
        private static readonly Color StandbyDimColor = new Color(0.22f, 0.18f, 0.08f);

        /// <summary>MV-1337: the ring's full radial width (outer radius minus inner) — a real
        /// geometric thinness that does not grow with <see cref="ProximityRadius"/>, unlike the old
        /// <see cref="GroundRing"/> quad whose soft texture blurred into a metres-wide band once
        /// scaled past a couple of metres. Public so <c>MV1337CradleRingThinTests</c> reads the number
        /// the mesh actually uses, not a restated literal.</summary>
        public const float ProximityRingLineWidth = 0.08f;

        /// <summary>MV-1337: "about 48 dashes" per the ticket. Public for the same reason as
        /// <see cref="ProximityRingLineWidth"/>.</summary>
        public const int ProximityRingDashCount = 48;

        private DestructibleHealth _health;
        private EnemySpawner _spawner;
        private float _buildTimer;
        private bool _maxInArea;

        // --- MV-1297: proximity build-gate, the room-starved STANDBY state, and the global-budget
        // reservation held across a whole build animation — see Tick's own doc for the full shape.
        // Reuses the _maxTransform field below (MV-1246), resolved once for both turrets and this. ---
        private bool _standby;
        private float _standbyRetryTimer;
        private bool _holdingGlobalSlot;
        private float _lensPulseT;
        private DashedGroundRing _proximityRing;
        private MeshRenderer _topLens;
        private Transform _bodyRoot;

        /// <summary>MV-1252: found once in <see cref="Start"/> (never by an EditMode test — see that
        /// method's own doc comment) so this cradle can unsubscribe from
        /// <see cref="AreaAccumulationDirector.PlayerCrossedIntoArea"/> in <see cref="OnDestroy"/>. Same
        /// field <see cref="Replicator"/> keeps for the same reason.</summary>
        private AreaAccumulationDirector _areaDirector;

        // --- MV-1246: the two turret housings fire, reusing World 1's own ShedFitting behaviour
        // (MV-547/1073's already-tuned range/cadence/HP table) rather than inventing a new weapon. ---
        private ShedFitting[] _turretFittings;
        private ShedFittingKind _turretKind = ShedFittingKind.None;
        private Transform _maxTransform;

        /// <summary>MV-1311: delegates to the shared <see cref="RepairableRegistry"/> — kept under this
        /// name (rather than removed) because <c>MV1244WelderRepairTests</c> calls it directly and that
        /// test must stay unchanged. Test-only reset (MV-465 idiom), same reasoning as
        /// RobotEnemy.ResetRegistry/PickupWallet.Reset.</summary>
        public static void ResetRegistry() => RepairableRegistry.ResetRegistry();

        /// <summary>MV-820-style stamp: which 1-based area this cradle was placed into — set once by
        /// whoever built the world (<see cref="WorldMapLoader"/>), not re-derived live from position. 0
        /// until stamped, same default every unplaced <see cref="RobotEnemy.AreaIndex"/> starts at.</summary>
        public int AreaIndex { get; private set; }

        public void SetAreaIndex(int area) { AreaIndex = area; _all.Add(this); }

        /// <summary>MV-1248: this cradle's own stable id (the <c>"{area.id}_cradleN"</c> fallback
        /// <see cref="MaxWorlds.Arena.WorldRunner"/> already computes to look itself up in the built
        /// scene, now also stamped onto the component) — same reasoning as <see cref="Replicator.Id"/>/
        /// <see cref="MowerHutch.Id"/>: a checkpoint persists and restores "which cradles are destroyed"
        /// by id, never by a C# reference that dies with the scene. Empty until <see cref="SetId"/> is
        /// called.</summary>
        public string Id { get; private set; } = string.Empty;

        /// <summary>MV-1680/MV-1681: fed by any pylon naming this cradle's id; the red lock dome shows while one
        /// stands, and the cradle and its turrets are completely immune while it does.</summary>
        public bool IsShielded => Pylon.LiveFeedersOf(Id) > 0;
        private RelayDome _lockDome;
        private readonly DeviceDetonation _detonation = new DeviceDetonation();

        // IFittingHost: only here so the cradle's host-less turrets share the shed/relay shield check.
        private readonly List<ShedFitting> _hostFittings = new List<ShedFitting>();
        List<ShedFitting> IFittingHost.Fittings => _hostFittings;
        public void OnShieldBlocked(Vector3 point) => _lockDome?.FlashBlocked();

        /// <summary>MV-1681: advances the pylon-detonation fuse; on completion the cradle dies through its
        /// ordinary destroyed path. A cradle has no death-throes surge to skip.</summary>
        public void TickDetonation(float dt)
        {
            if (_health == null) return;
            if (_detonation.Tick(dt, Id, IsAlive, transform)) _health.TakeDamage(_health.Current);
        }

        /// <summary>Public so an EditMode test can drive identity directly, same reasoning as every other
        /// post-build configure call in this file.</summary>
        public void SetId(string id) => Id = id ?? string.Empty;

        /// <summary>MV-1311: always false — a cradle never supports the Welder's down-then-rebuild beam,
        /// only the continuous HP/s trickle below. Once dead it is unregistered from
        /// <see cref="RepairableRegistry"/> entirely (see <see cref="ApplyDestructionEffects"/>), so it can
        /// never resurface as a target either way — this never needs to flip true.</summary>
        public bool IsDown => false;

        // --- MV-1227: the gantry's own moving/measurable parts, built once in Build(). ---
        private Transform[] _arms;
        private Transform[] _sparks; // MV-1365: per arm, the tip point then its burst bits
        private Transform _bayRoot;
        private Transform _frameStage;
        private Transform _platesStage;
        private Transform _doneStage;
        private EnemyKind _previewKind;

        public bool IsAlive => _health != null && _health.IsAlive;
        public Team Team => Team.Enemy; // Max-side damage (Light Missile, Orbitals, sentinels, ...) can hit it; robots can't
        public float Normalized => _health?.Normalized ?? 0f;

        // --- MV-1227: IHealthReadout — the always-on world health bar the ticket asks for. ---
        public float HealthNormalized => Normalized;
        public float HealthCurrent => _health?.Current ?? 0f;
        public string ReadoutName => "ASSEMBLY CRADLE";

        /// <summary>The two front-top turret housings (MV-1227 AC1 measures their own resolved
        /// renderer width) — the barrel is a separate child, deliberately excluded so it can never
        /// skew the bound.</summary>
        public Transform[] TurretHousings { get; private set; }

        /// <summary>The bay's current frame-stage body root — null until the first build cycle starts.
        /// Exposed for MV-1227's own EditMode test to read each stage's resolved renderer-enabled set.</summary>
        public Transform FrameStage => _frameStage;
        public Transform PlatesStage => _platesStage;
        public Transform DoneStage => _doneStage;

        /// <summary>MV-1337: exposed so the capture preset can toggle the ring for its ring-hidden
        /// comparison frame — never read by shipped gameplay.</summary>
        public DashedGroundRing ProximityRingVisual => _proximityRing;

        /// <summary>0..1 through the current build cycle — for MV-1227's visual stages.</summary>
        public float BuildProgress => Mathf.Clamp01(_buildTimer / BuildSeconds);

        /// <summary>The current build's visible stage — frame at 1.5 s, plates at 3.0 s, done (eye lit)
        /// at 4.0 s — for MV-1227. MV-1297: <see cref="BuildStage.Standby"/> first, since standby only
        /// ever holds while <see cref="_buildTimer"/> is at zero anyway.</summary>
        public BuildStage Stage
        {
            get
            {
                if (_standby) return BuildStage.Standby;
                if (_buildTimer < FrameAtSeconds) return BuildStage.None;
                if (_buildTimer < PlatesAtSeconds) return BuildStage.Frame;
                if (_buildTimer < BuildSeconds) return BuildStage.Plates;
                return BuildStage.Done;
            }
        }

        /// <summary>Construct the health model and stop this cradle's own EnemySpawner from ticking its
        /// own cadence — see the class doc. Public (same reasoning as Replicator.Build) so an EditMode
        /// test can invoke it directly; Awake never runs as a side effect of AddComponent outside Play
        /// mode.</summary>
        private float _threatHp, _threatGunHp, _threatDamageMult = 1f;   // MV-1671: 0 = authored health

        /// <summary>MV-1662: the area-threat multipliers for this cradle's own area - health for the body, health + damage for its
        /// two turret fittings. Safe before or after <see cref="Build"/>.</summary>
        public void SetThreat(float hp, float gunHp, float damageMult)
        {
            _threatHp = hp > 0f ? hp : 0f;
            _threatGunHp = gunHp > 0f ? gunHp : 0f;
            _threatDamageMult = damageMult > 0f ? damageMult : 1f;
            if (_health != null) _health.ResetMax(_threatHp > 0f ? _threatHp : CradleHealth);
            if (_turretFittings != null)
                foreach (ShedFitting f in _turretFittings) if (f != null) f.SetThreat(_threatGunHp, _threatDamageMult);
        }

        /// <summary>MV-1662: resolved max health.</summary>
        public float MaxHealth => _health != null ? _health.Max : (_threatHp > 0f ? _threatHp : CradleHealth);

        public void Build()
        {
            _health = new DestructibleHealth(_threatHp > 0f ? _threatHp : CradleHealth);
            _health.Destroyed += OnDestroyed;
            _spawner = GetComponent<EnemySpawner>();
            _spawner.UseFlatLiveCap();   // MV-1683: the shed table row is not this device's cap
            _spawner.Stop();

            BuildVisual();
            WorldHealthBar.Attach(gameObject, this, BarHeightAboveCentre, BarWorldWidth,
                alwaysShow: true, showNumber: false);

            RepairableRegistry.Register(this); // MV-1244/MV-1311: see the registry's own doc comment

            // MV-1247: self-register with the HUD counter's own census (as Replicator/MowerHutch do) so
            // "CRADLES destroyed/47" reads correctly from the first frame instead of HudModel's own
            // one-factory placeholder default never being overwritten.
            FactoryCensus.RegisterCradle(this);
            HudSignals.EmitFactoryRegistered();
        }

        private static readonly HashSet<AssemblyCradle> _all = new HashSet<AssemblyCradle>();

        /// <summary>MV-1493: every Assembly Cradle that exists (inactive included).</summary>
        public static IReadOnlyCollection<AssemblyCradle> All => _all;

        private void OnDestroy()
        {
            _all.Remove(this);
            RepairableRegistry.Unregister(this);
            if (_areaDirector != null) _areaDirector.PlayerCrossedIntoArea -= OnAreaEntered;
        }

        /// <summary>MV-1244: a Welder's own repair tick — restores HP toward the ceiling, never past it,
        /// and never revives a cradle already destroyed. Delegates straight to <see cref="DestructibleHealth.Heal"/>,
        /// the same one-shot-destroyed semantics every other healer in this codebase (a Sentinel's own
        /// passive regen, MV-398) already relies on.</summary>
        public void Heal(float amount) => _health?.Heal(amount);

        /// <summary>MV-1227: the gantry frame, arms, turrets and out-pad outline — the primitive cube
        /// this component sits on stays as the collider (the Water Blaster's hitbox), but its own
        /// renderer is switched off, the same "renderer off, collider stays" treatment
        /// <see cref="Replicator"/>'s own generated-mesh body uses.</summary>
        private void BuildVisual()
        {
            var rend = GetComponent<Renderer>();
            if (rend != null)
            {
                rend.enabled = false;
                MapStaticBatchRoot.Active?.MarkPermanentlyHidden(rend);
            }

            Transform bodyRoot = ParentScale.MakeMetreSpace(new GameObject("Body").transform, transform);
            _bodyRoot = bodyRoot; // MV-1297: hidden wholesale on death, see ApplyDestructionEffects
            FactoryBodies.CradleGantry gantry = FactoryBodies.BuildAssemblyCradle(bodyRoot, transform.lossyScale);
            _arms = gantry.Arms;
            _sparks = gantry.Sparks;
            _bayRoot = gantry.BayRoot;
            TurretHousings = gantry.TurretHousings;
            _topLens = gantry.TopLens; // MV-1297: the STANDBY dim/pulse tell
            BuildTurretFittings();

            // MV-1297: the proximity ring — a thin red floor circle at ProximityRadius, shown
            // continuously in Tick while alive, same lazy-ring-then-Show-every-frame idiom
            // RobotEnemy.TickJammerField already uses for its own persistent floor ring.
            // MV-1337: a dashed annulus mesh, not a GroundRing quad — see DashedRingMesh's own doc.
            _proximityRing = DashedGroundRing.Create("Assembly Cradle Proximity Ring", ProximityRingColor);
        }

        /// <summary>MV-1246: one <see cref="ShedFitting"/> per housing, sitting exactly at the housing's
        /// own position (never the barrel's far tip — the ticket's own 0.3 m "near a turret housing"
        /// tolerance is sized to the housing itself, not a half-metre barrel's length further out) so
        /// every shot's <see cref="DamageInfo.Point"/> reads as coming from that housing. Starts inert
        /// (<see cref="ShedFittingKind.None"/>) until <see cref="SetTurretKind"/> authors a real tier —
        /// built with no visual (<see cref="ShedFitting.Bind"/>'s own doc) since the look is MV-1227's,
        /// and <c>enabled = false</c> so this fitting's own <c>Update()</c> can never double-tick its
        /// cooldown alongside the explicit <see cref="TickTurrets"/> call below.</summary>
        private void BuildTurretFittings()
        {
            _turretFittings = new ShedFitting[TurretHousings.Length];
            for (int i = 0; i < TurretHousings.Length; i++)
            {
                var fittingGo = new GameObject(TurretHousings[i].name + "Fitting");
                fittingGo.transform.SetParent(TurretHousings[i], worldPositionStays: false);
                fittingGo.transform.localPosition = Vector3.zero;

                var fitting = fittingGo.AddComponent<ShedFitting>();
                fitting.enabled = false;
                fitting.Bind(null, ShedFittingKind.None, buildVisual: false);
                fitting.SetThreat(_threatGunHp, _threatDamageMult);
                fitting.ShieldHost = this; // MV-1681: turrets are immune while a pylon feeds the cradle
                _turretFittings[i] = fitting;
            }
        }

        /// <summary>MV-1246: the tier both turret housings fire at — the SAME per-area mechanism
        /// (<see cref="ShedFittingKind"/>) World 1 sheds already resolve from <c>WorldArea.shedFittings</c>,
        /// applied here by <see cref="MaxWorlds.Arena.MapRuntime"/> from the cradle's own authored area.
        /// Public so an EditMode test can drive it directly, same reasoning as <see cref="SetMaxInArea"/>.</summary>
        public void SetTurretKind(ShedFittingKind kind)
        {
            _turretKind = kind;
            if (_turretFittings == null) return;
            for (int i = 0; i < _turretFittings.Length; i++)
                _turretFittings[i]?.Bind(null, kind, buildVisual: false);
        }

        private void Awake() => Build();

        /// <summary>MV-1252: wires this cradle to the real area-crossing signal and primes immediately
        /// for whatever area Max already physically occupies — the exact <see cref="Replicator.Start"/>
        /// shape (see that method's own doc for why priming matters, not just subscribing). Never called
        /// by an EditMode test (which drives <see cref="OnAreaEntered"/>/<see cref="PrimeFromCurrentPhysicalArea"/>
        /// directly instead), so the <c>FindFirstObjectByType</c> lookup never runs there either.</summary>
        private void Start()
        {
            _areaDirector = FindFirstObjectByType<AreaAccumulationDirector>();
            if (_areaDirector != null)
            {
                _areaDirector.PlayerCrossedIntoArea += OnAreaEntered;
                PrimeFromCurrentPhysicalArea(_areaDirector);
            }
        }

        /// <summary>MV-1252: same reasoning as <see cref="Replicator.PrimeFromCurrentPhysicalArea"/> —
        /// <see cref="AreaAccumulationDirector.PlayerCrossedIntoArea"/> is a pure crossing/delta signal
        /// that never fires for the area Max already occupies when this cradle's own <see cref="Start"/>
        /// runs (map build) or resumes into (a checkpoint RESUME). Without this, every cradle in the area
        /// Max starts or resumes into would stay permanently unbuilt. Public so an EditMode test can
        /// drive it directly, same convention as every other post-build call in this file.</summary>
        public void PrimeFromCurrentPhysicalArea(AreaAccumulationDirector director)
        {
            if (director != null) OnAreaEntered(director.PhysicalArea);
        }

        /// <summary>MV-1252: the real area-crossing signal (wired in <see cref="Start"/>; public so an
        /// EditMode test can drive it directly) — the sole production path onto <see cref="_maxInArea"/>
        /// now. <see cref="SetMaxInArea"/> remains for tests only; nothing in shipped gameplay may call
        /// it by hand (this ticket's own "do not re-raise").</summary>
        public void OnAreaEntered(int enteredArea) => SetMaxInArea(enteredArea == AreaIndex);

        /// <summary>Whether Max is standing in this cradle's own area — the sole gate on production.
        /// Test-only: shipped gameplay drives <see cref="_maxInArea"/> exclusively through
        /// <see cref="OnAreaEntered"/> (MV-1252); this setter is kept so an EditMode test can still drive
        /// it directly without a real <see cref="AreaAccumulationDirector"/> in the scene.</summary>
        public void SetMaxInArea(bool present) => _maxInArea = present;

        private void Update() => Tick(Time.deltaTime);

        /// <summary>The per-frame build step, pulled out with an explicit <paramref name="dt"/> — same
        /// "Tick(dt), not a bare Update()" shape as EnemySpawner.Tick/Replicator.TickConsumption — so an
        /// EditMode test can drive many simulated seconds with no live Unity frame loop.
        ///
        /// MV-1297: the proximity ring and STANDBY lens are driven whenever this cradle is alive,
        /// independent of area/range — the ring is a passive floor marker, not a build gate itself.
        /// <see cref="_maxInArea"/> still gates turrets and the build entirely (unchanged MV-1252 area
        /// rule); within the area, a NEW build cycle additionally needs Max within
        /// <see cref="ProximityRadius"/> (checked once, at the instant a cycle would start — leaving
        /// range mid-build does not abort an already-reserved cycle) and the field-wide robot budget to
        /// have room, reserved for the whole animation via <see cref="EnemySpawner.ReserveCradleSlot"/>
        /// so a build is never played and then silently fails to spawn. No room reads as STANDBY, not
        /// idle, and retries every <see cref="StandbyRetrySeconds"/>.</summary>
        public void Tick(float dt)
        {
            if (!IsAlive) return;
            RelayDome.Sync(ref _lockDome, transform, Id, null);
            TickDetonation(dt);
            if (!IsAlive) return;

            _proximityRing?.Show(transform.position, GroundRing.GroundLift, ProximityRadius,
                ProximityRingLineWidth, ProximityRingDashCount);
            TickTopLensVisual(dt);

            if (!_maxInArea)
            {
                SetStandby(false); // leaving the area must never leave a stale STANDBY state behind
                return;
            }

            EnsureMaxTransform();
            TickTurrets(dt); // MV-1246: independent of the build cadence below — gated only by the same IsAlive/_maxInArea this method already checked, so a destroyed cradle fires no further shots and an empty area never fires at all
            if (_spawner.LiveCount >= MaxAliveSpawned) return; // at the cap: held at zero, not merely paused

            if (_buildTimer <= 0f)
            {
                if (!MaxWithinProximity())
                {
                    SetStandby(false); // out of range reads as plain idle, never STANDBY — STANDBY means room-starved
                    return;
                }

                if (_standby)
                {
                    _standbyRetryTimer += dt;
                    if (_standbyRetryTimer < StandbyRetrySeconds) return;
                    _standbyRetryTimer = 0f;
                }

                if (!EnemySpawner.HasGlobalRoom)
                {
                    SetStandby(true);
                    return;
                }
                SetStandby(false);

                // A fresh cycle starting — decide (and cache) which kind this build will produce. Read
                // exactly once per cycle, here at the start rather than at completion (MV-1223's
                // original shape): TryNextKind mutates the cadence's own emitted tally (MV-1227 doc on
                // AssemblyCradle), so calling it a second time to "peek" a preview kind would double-count
                // every cycle. Moving the one call earlier keeps it at exactly once while letting the
                // bay's build-stage visuals know which kind to preview for the whole cycle.
                if (!_spawner.Cadence.TryNextKind(out EnemyKind kind)) return; // this area authors nothing
                _previewKind = kind;
                RebuildPreview(kind);

                // MV-1297: reserve the slot THIS instant, not at the moment of spawning four seconds
                // from now — see EnemySpawner.ReserveCradleSlot's own doc for why.
                EnemySpawner.ReserveCradleSlot();
                _holdingGlobalSlot = true;
            }

            _buildTimer += dt;
            ApplyBuildStageVisual();
            if (_buildTimer < BuildSeconds) return;

            _buildTimer = 0f;
            if (_holdingGlobalSlot) // release immediately before spending it, same contract as Replicator's own reservation
            {
                EnemySpawner.ReleaseCradleReservation();
                _holdingGlobalSlot = false;
            }
            List<RobotEnemy> spawned = _spawner.SpawnExact(_previewKind, 1, ignorePerFactoryCap: true, ignoreGlobalRoom: true);
            PlaceOnOutPad(spawned);
        }

        /// <summary>MV-1297: lazily resolves Max's transform once, shared by <see cref="TickTurrets"/>'s
        /// targeting and <see cref="MaxWithinProximity"/>'s build gate — a single
        /// <see cref="GameObject.FindGameObjectWithTag"/> per cradle instead of two.</summary>
        private void EnsureMaxTransform()
        {
            if (_maxTransform != null) return;
            var p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) _maxTransform = p.transform;
        }

        /// <summary>MV-1297: true while Max is within <see cref="ProximityRadius"/> of this cradle,
        /// measured horizontally ("(same level)") — the same ignore-Y convention every other
        /// Max-distance gate in this codebase uses for a top-down game where vertical gaps are never the
        /// point. No resolvable Max transform at all (no "Player"-tagged object in the scene — shipped
        /// gameplay always has one) falls back to true rather than blocking every build: proximity is a
        /// tighter gate ON TOP of <see cref="_maxInArea"/>, never a replacement for it.</summary>
        private bool MaxWithinProximity()
        {
            if (_maxTransform == null) return true;
            Vector3 d = transform.position - _maxTransform.position;
            d.y = 0f;
            return d.sqrMagnitude <= ProximityRadius * ProximityRadius;
        }

        private void SetStandby(bool standby)
        {
            if (_standby == standby) return;
            _standby = standby;
            _standbyRetryTimer = 0f;
        }

        /// <summary>MV-1297: the top lens dims and slow-pulses while STANDBY, restoring
        /// <see cref="FactoryBodies.CradleGold"/> exactly once on the way out — never every frame while
        /// already steady, so an idle cradle costs no MaterialPropertyBlock churn.</summary>
        private void TickTopLensVisual(float dt)
        {
            if (_topLens == null) return;

            if (!_standby)
            {
                if (_lensPulseT > 0f)
                {
                    _lensPulseT = 0f;
                    FactoryBodies.TintLens(_topLens, FactoryBodies.CradleGold);
                }
                return;
            }

            _lensPulseT += dt;
            float phase = (_lensPulseT / StandbyPulsePeriodSeconds) * Mathf.PI * 2f;
            float pulse = 0.5f - 0.5f * Mathf.Cos(phase);
            FactoryBodies.TintLens(_topLens, Color.Lerp(StandbyDimColor, FactoryBodies.CradleGold, pulse));
        }

        /// <summary>MV-1246: drives both turret fittings at whatever <see cref="ResolveTurretTarget"/>
        /// hands back — Max by default, or the nearest in-range Sentinel, the same proximity-only swap
        /// <see cref="MaxWorlds.Bosses.BigBermudaBoss.RetargetIfNeeded"/> already applies. A no-op while
        /// unauthored (<see cref="ShedFittingKind.None"/>): the housings stay drawn but silent, exactly
        /// today's bug, until a real tier is set.</summary>
        private void TickTurrets(float dt)
        {
            if (_turretFittings == null || _turretKind == ShedFittingKind.None) return;

            Transform target = ResolveTurretTarget();
            for (int i = 0; i < _turretFittings.Length; i++)
            {
                ShedFitting fitting = _turretFittings[i];
                if (fitting == null) continue;
                fitting.SetTarget(target);
                fitting.Tick(dt);
            }
        }

        /// <summary>Max, unless a Sentinel is both nearer than Max and within
        /// <see cref="SentinelTargeting.AggroRadius"/> — the exact rule
        /// <see cref="SentinelTargeting.ShouldEngageSentinel"/> already encodes for every other
        /// Max-or-Sentinel swap in this codebase.</summary>
        private Transform ResolveTurretTarget()
        {
            if (_maxTransform == null) return null;

            Sentinel nearest = SentinelTargeting.Nearest(transform.position);
            if (nearest == null) return _maxTransform;

            float distToMax = Vector3.Distance(transform.position, _maxTransform.position);
            float distToSentinel = Vector3.Distance(transform.position, nearest.transform.position);
            bool engageSentinel = SentinelTargeting.ShouldEngageSentinel(distToMax, distToSentinel, SentinelTargeting.AggroRadius);
            return engageSentinel ? nearest.transform : _maxTransform;
        }

        /// <summary>MV-1227: rebuilds the bay's three build-stage bodies for <paramref name="kind"/> —
        /// a no-op if <see cref="BuildVisual"/> never ran (a test fixture that calls <see cref="Tick"/>
        /// without ever calling <see cref="Build"/>, which can't happen outside a hand-built fixture
        /// since <see cref="Build"/> always sets <see cref="_bayRoot"/> first).</summary>
        private void RebuildPreview(EnemyKind kind)
        {
            if (_bayRoot == null) return;
            FactoryBodies.CradlePreview preview = FactoryBodies.BuildCradlePreview(_bayRoot, kind);
            _frameStage = preview.Frame;
            _platesStage = preview.Plates;
            _doneStage = preview.Done;
        }

        /// <summary>MV-1227 AC1: shows exactly one of the bay's three stage bodies, driven by
        /// <see cref="Stage"/> — toggling each renderer's own <c>enabled</c> flag (never
        /// <c>SetActive</c>, so the AC's "resolved renderer enabled flags" read holds literally). None
        /// shown while <see cref="Stage"/> is <see cref="BuildStage.None"/> (the lead-in before the
        /// frame stage begins): the bay reads empty, never a stale leftover from the previous cycle.</summary>
        private void ApplyBuildStageVisual()
        {
            BuildStage stage = Stage;
            SetStageRenderersEnabled(_frameStage, stage == BuildStage.Frame);
            SetStageRenderersEnabled(_platesStage, stage == BuildStage.Plates);
            SetStageRenderersEnabled(_doneStage, stage == BuildStage.Done);
        }

        private static void SetStageRenderersEnabled(Transform stageRoot, bool show)
        {
            if (stageRoot == null) return;
            Renderer[] renderers = stageRoot.GetComponentsInChildren<Renderer>(includeInactive: true);
            for (int i = 0; i < renderers.Length; i++) renderers[i].enabled = show;
        }

        /// <summary>The ticket's own "arms move while building" — a simple hinge sway, live only while
        /// a build is actually progressing. Cosmetic: never runs in an EditMode test (Unity's Update
        /// loop never ticks outside Play mode), so it cannot affect <see cref="Tick"/>'s own resolved
        /// state.</summary>
        private void LateUpdate()
        {
            if (_arms == null) return;
            bool building = IsAlive && _buildTimer > 0f && _buildTimer < BuildSeconds;
            for (int i = 0; i < _arms.Length; i++)
            {
                if (_arms[i] == null) continue;
                float sway = building ? Mathf.Sin(Time.time * 2.5f + i * Mathf.PI) * 12f : 0f;
                _arms[i].localRotation = Quaternion.Euler(sway, 0f, 0f);
            }
            TickSparks(building);
        }

        /// <summary>MV-1365: the welding sparks — a bright point at each arm tip plus short bursts, lit only
        /// while a build is progressing (and never once the cradle is dead). Cosmetic, like the sway above.
        /// Each arm owns four consecutive entries: the tip point, then three burst bits that flick on in
        /// short ~0.12 s windows and scatter around the tip.</summary>
        private void TickSparks(bool building)
        {
            if (_sparks == null) return;
            for (int i = 0; i < _sparks.Length; i++)
            {
                Transform t = _sparks[i];
                if (t == null) continue;
                var r = t.GetComponent<Renderer>();
                if (r == null) continue;
                int slot = i % 4;
                if (slot == 0)
                {
                    r.enabled = building;
                    continue;
                }
                float phase = Time.time * 8f + i * 0.37f;
                bool on = building && Mathf.Repeat(phase, 1f) < 0.35f;
                r.enabled = on;
                if (!on) continue;
                int burstId = Mathf.FloorToInt(phase) * 31 + i;
                float a = Mathf.Repeat(burstId * 2.399f, Mathf.PI * 2f);
                float reach = 0.12f + 0.1f * Mathf.Repeat(burstId * 0.618f, 1f);
                Vector3 tip = _sparks[i - slot].localPosition;
                t.localPosition = tip + new Vector3(Mathf.Cos(a) * reach, 0.05f + reach * 0.4f, Mathf.Sin(a) * reach);
            }
        }

        /// <summary>The finished robot steps onto the 2x2 m out pad, awake — placed through the exact
        /// same walkable-surface formula every arrival in the game uses (FactoryMouth's exit/muster
        /// points, snapped onto the loaded map's walkable surface), so it can never land inside cover or
        /// outside the area.</summary>
        private void PlaceOnOutPad(List<RobotEnemy> spawned)
        {
            if (spawned.Count == 0) return; // a population cap ate the spawn — nothing to place
            RobotEnemy e = spawned[0];

            Vector3 dir = transform.forward;
            Vector3 exit = FactoryMouth.ExitPoint(transform.position, dir, OutPadHalfWidth, transform.position.y);
            Vector3 raw = FactoryMouth.MusterPoint(exit, dir, 0);
            MapData map = EnemyNavigation.Map;
            Vector3 point = map != null
                ? map.SnapToWalkableSurface(transform.position, raw, OutPadHalfWidth * 0.5f)
                : raw;

            // MV-1366: the real robot appears exactly where the preview body stood (same frame the
            // preview hides), is held, and walks the straight line out to the pad over WalkOutSeconds.
            Vector3 bay = PreviewBodyPosition;
            Quaternion bayRot = _doneStage != null ? _doneStage.rotation : transform.rotation;
            var cc = e.GetComponent<CharacterController>();
            if (cc != null) CharacterControllerSafety.SafeReposition(cc, bay, "AssemblyCradle.PlaceOnOutPad");
            else e.transform.position = bay;
            e.transform.rotation = bayRot;
            e.BeginHeldWalkOut(bay, point, WalkOutSeconds);
        }

        /// <summary>MV-1366: seconds the freshly built robot takes to walk from the bay centre to the pad.</summary>
        public const float WalkOutSeconds = 1.0f;

        /// <summary>MV-1366: world position of the bay's preview body (where the robot spawns).</summary>
        public Vector3 PreviewBodyPosition => _doneStage != null ? _doneStage.position
            : _bayRoot != null ? _bayRoot.position : transform.position;

        public void TakeDamage(in DamageInfo info)
        {
            if (!IsAlive) return;
            if (!DamageRules.Applies(info.Attacker, Team)) return; // robots can't wreck their own cradle
            // MV-1681: completely immune while any feeding pylon stands.
            if (IsShielded)
            {
                HudSignals.EmitDomeBlocked(info.Point);
                OnShieldBlocked(info.Point);
                return;
            }
            // MV-1548: guns first — body is shielded while any turret lives.
            if (ShedFitting.AbsorbBodyHit(_turretFittings, info, transform.position)) return;
            HudSignals.EmitDamage(transform.position + Vector3.up * 2f, info.Amount); // MV-1297: damage numbers like the other machines
            _health.TakeDamage(info.Amount);
        }

        /// <summary>MV-1248: everything a death does to this cradle EXCEPT the pickup drop/HUD signal/
        /// unlock-schedule bank (<see cref="OnDestroyed"/>'s own remainder) — pulled out so
        /// <see cref="ApplyCheckpointDestroyed"/> can silently re-apply a checkpoint's already-recorded
        /// destruction (a resume rebuilding the level from scratch) without re-granting loot or a second
        /// family reveal the player already banked on the run that actually earned it. Same split
        /// <see cref="Replicator.ApplyDestructionEffects"/> uses.
        ///
        /// MV-1297: also where the body goes away for good — hides every renderer under
        /// <see cref="_bodyRoot"/> and disables this cradle's own collider (the primitive cube's), the
        /// same "renderer off, collider gone" the ticket asks for. Both a live kill and a checkpoint's
        /// silent restore need this; <see cref="FactoryHusk"/> (now installed for every
        /// <see cref="AssemblyCradle"/>, see its own Install) watches <see cref="IsAlive"/> and raises the
        /// wreck itself the instant it goes false, so nothing here has to drive the husk directly.</summary>
        private void ApplyDestructionEffects()
        {
            // MV-1311: unregister from the shared repair registry the instant this cradle dies — covers
            // both a live kill (this method is called from OnDestroyed) and a checkpoint's silent restore
            // (ApplyCheckpointDestroyed calls this directly too), the same two paths that both needed the
            // old NearestDamagedInArea's explicit "!IsAlive" filter before the registry replaced it. A
            // cradle never comes back (see IsDown's own doc comment), so once it's gone it's gone for good.
            RepairableRegistry.Unregister(this);

            // MV-1247: report to the census synchronously with the kill — same reasoning as
            // Replicator.ApplyDestructionEffects (a caller reacting to this same death needs this cradle
            // already counted, not one WorldRunner poll tick later). Idempotent.
            FactoryCensus.ReportCradleDestroyed(this);

            if (_bodyRoot != null)
            {
                Renderer[] renderers = _bodyRoot.GetComponentsInChildren<Renderer>(includeInactive: true);
                for (int i = 0; i < renderers.Length; i++) renderers[i].enabled = false;
            }
            var col = GetComponent<Collider>();
            if (col != null) col.enabled = false;
            _proximityRing?.Hide();
        }

        /// <summary>Scrap (a build was in progress — <see cref="_buildTimer"/> &gt; 0, read before this
        /// cycle ever reaches <see cref="BuildSeconds"/> and resets it): that robot is never spawned, and
        /// <see cref="ScrapParts"/> Parts drop at the bay instead. Idle (no build running, including the
        /// cap-paused case — both hold the timer at zero): the ordinary <see cref="PayoutCells"/>/
        /// <see cref="PayoutParts"/> destroy payout.</summary>
        private void OnDestroyed()
        {
            if (_lockDome != null) { _lockDome.Discard(); _lockDome = null; }
            if (_holdingGlobalSlot) // MV-1297: a build interrupted mid-cycle must give its slot back
            {
                EnemySpawner.ReleaseCradleReservation();
                _holdingGlobalSlot = false;
            }

            ApplyDestructionEffects();
            HudSignals.EmitFactoryDestroyed(transform.position, transform);

            PickupDirector director = PickupDirector.EnsureInstalled();
            if (_buildTimer > 0f)
            {
                for (int i = 0; i < ScrapParts; i++)
                    director.PlacePickupAt(PickupKind.PowerCell, transform.position + ScatterOffset(i, ScrapParts));
            }
            else
            {
                for (int i = 0; i < PayoutCells; i++)
                    director.PlacePickupAt(PickupKind.PowerCellSecondary, transform.position + ScatterOffset(i, PayoutCells));
                int payoutParts = PayoutPartsFor(_areaDirector != null ? _areaDirector.ActiveWorldIndex : 0);
                for (int i = 0; i < payoutParts; i++)
                    director.PlacePickupAt(PickupKind.PowerCell, transform.position + ScatterOffset(i, payoutParts));
            }
            _buildTimer = 0f;

            // MV-1248: the unlock schedule — a LIVE kill only, never replayed on a checkpoint restore
            // (ApplyCheckpointDestroyed calls ApplyDestructionEffects alone), same "pay nothing again"
            // rule as the pickup drops just above.
            ApplyUnlockSchedule(FactoryCensus.CradlesDestroyed, director);
        }

        /// <summary>MV-1248: 2nd/4th cradle destroyed in World 5 banks SECONDARY's Orbitals family / the
        /// Sentinel family for THE RIG's next open (<see cref="MaxWorlds.Weapons.PendingMorphingModule.SetSecondaryFamily"/>/
        /// <see cref="MaxWorlds.Weapons.PendingMorphingModule.SetSentinelFamily"/>) — the same
        /// banked-and-revealed-at-RIG-open ceremony MV-1090's Rack Module already uses, never granted on
        /// the spot. Every even count from 6 on drops a bonus Supercell instead — there is no third
        /// family left to bank.</summary>
        private void ApplyUnlockSchedule(int cradlesDestroyed, PickupDirector director)
        {
            switch (cradlesDestroyed)
            {
                case 2:
                    PendingMorphingModule.SetSecondaryFamily();
                    break;
                case 4:
                    PendingMorphingModule.SetSentinelFamily();
                    break;
                default:
                    if (cradlesDestroyed >= 6 && cradlesDestroyed % 2 == 0)
                        director.PlacePickupAt(PickupKind.Supercell, transform.position);
                    break;
            }
        }

        /// <summary>MV-1248: a mid-run checkpoint's own re-application of this cradle's already-recorded
        /// destruction (<see cref="FactoryCensus.ApplyCheckpointDestroyedCradleIds"/>) — the exact
        /// "silent restore" split <see cref="Replicator.ApplyCheckpointDestroyed"/>/
        /// <see cref="MowerHutch.ApplyCheckpointDestroyed"/> use via
        /// <see cref="DestructibleHealth.SilentlyDestroy"/> instead of <see cref="TakeDamage"/>: a resume
        /// is restoring history, not scoring a new kill, so no pickup drop, HUD signal, or unlock-schedule
        /// bank fires a second time for a kill the player already banked on the run that earned it.</summary>
        public void ApplyCheckpointDestroyed()
        {
            if (_health == null || !_health.IsAlive) return;
            _health.SilentlyDestroy();
            ApplyDestructionEffects();
        }

        private static Vector3 ScatterOffset(int index, int total)
        {
            float angle = Mathf.Deg2Rad * (360f / Mathf.Max(1, total)) * index;
            return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * DropScatterRadius;
        }
    }
}
