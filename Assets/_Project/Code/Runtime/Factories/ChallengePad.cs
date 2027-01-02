using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Enemies;
using MaxWorlds.Pickups;
using MaxWorlds.Player;
using MaxWorlds.UI;
using MaxWorlds.VFX;

namespace MaxWorlds.Factories
{
    /// <summary>
    /// A challenge pad (MV-1318) — a player-triggered 3-wave gauntlet. Max stepping inside the ring while
    /// READY starts it; three waves (4, 6, 8 robots) beam in on a 6-9 m ring around the pad, drawn from
    /// this pad's own area composition (<see cref="SetComposition"/>, resolved by <see cref="MaxWorlds.Arena.WorldMapLoader"/>);
    /// clearing all three WINS — 1 Supercell, or 2 if Max took no hit the whole way through. Dying, or
    /// straying more than <see cref="FailDistance"/> from the pad while it runs, FAILS it: the remaining
    /// challenge robots are left as ordinary robots (nothing here despawns them — <see cref="EnemySpawner"/>
    /// already owns their whole lifecycle), no reward, and the pad goes dark for good. One attempt per
    /// pad (<see cref="State"/> never leaves <see cref="ChallengeState.Won"/>/<see cref="ChallengeState.Failed"/>
    /// once it gets there).
    ///
    /// Follows the Assembly Cradle/Replicator shape: an attached <see cref="EnemySpawner"/>, immediately
    /// <see cref="EnemySpawner.Stop"/>'d (this pad drives its own wave cadence, never the spawner's own
    /// Invasion-ramped one) and emitted into on demand via <see cref="EnemySpawner.SpawnExact"/> — which
    /// still rolls elites and resolves <see cref="MaxWorlds.Arena.WorldConfig.enemyOverrides"/> exactly
    /// like any other spawn, since it runs through the same <c>SpawnKind</c> the timer-driven path does.
    /// </summary>
    [RequireComponent(typeof(EnemySpawner))]
    [MaxWorlds.Core.PerfSection("factories")]
    public sealed class ChallengePad : MonoBehaviour
    {
        public enum ChallengeState { Ready, Running, Won, Failed }

        // --- Ticket's own numbers ---
        // MV-1649: the pad is a w x d rectangle (default 3 x 3 m) - no radius any more.
        private const float BorderWidth = 0.15f;             // dark border, the same at every pad size
        private const float SpillMargin = 0.3f;              // soft red light spill beyond the border
        private const float HighlightThickness = 0.05f;
        private const float IconHeight = 2f;                // "floating 2 m above it"
        private const float IconDiameter = 0.8f;             // ">= 32 px" at 48 px/m (docs/DECISIONS.md)
        private const float FailDistance = 15f;              // "more than 15 m from the pad"
        private const float WaveClearDelaySeconds = 1.5f;    // "starts 1.5 s after the previous is cleared"
        private const float BeamIntervalSeconds = 0.2f;      // "0.2 s apart"
        private const float RingMinRadius = 6f;              // "6-9 m from the pad"
        private const float RingMaxRadius = 9f;
        private const float RingEdgeMargin = 0.5f;           // same margin AssemblyCradle.PlaceOnOutPad uses
        private static readonly int[] WaveSizes = { 4, 6, 8 };

        // MV-1651: arrival sequence - telegraph ring, beam, materialise; inert until fully landed.
        private const float TelegraphSeconds = 0.6f;
        private const float TelegraphDiameter = 1.2f;
        private const float BeamWidth = 1.2f;
        private const float BeamHeight = 3f;
        private const float BeamLifeSeconds = 0.5f;
        private const float MaterialiseSeconds = 0.3f;
        private static readonly Color FlashColor = new Color(1f, 0.95f, 0.85f);

        private const float WonGoldHoldSeconds = 1.5f;       // "WON (ring turns gold, then dark)"
        private const float NoHitBannerSeconds = 2.5f;       // "NO HIT — DOUBLE" hold before the strip clears
        private const float PulseHz = 1.4f;
        private static readonly Color BorderColor = new Color32(92, 12, 14, 255);
        private static readonly Color InnerCentreColor = new Color32(255, 70, 45, 255);
        private static readonly Color InnerEdgeColor = new Color32(215, 25, 20, 255);
        private static readonly Color HighlightColor = new Color32(255, 110, 90, 255);
        private static readonly Color SpillColor = new Color(0.35f, 0.03f, 0.03f, 1f);
        private static readonly Color CentreGlowColor = new Color(0.16f, 0.18f, 0.10f, 1f);

        private static readonly Color ReadyColor = new Color(0.86f, 0.14f, 0.14f);
        private static readonly Color RunningColor = new Color(0.95f, 0.35f, 0.22f);
        private static readonly Color WonColor = new Color(0.95f, 0.78f, 0.22f);
        private static readonly Color UsedColor = new Color(0.22f, 0.22f, 0.24f);
        private static readonly Color BeamColor = new Color(1f, 0.5f, 0.35f);

        private EnemySpawner _spawner;
        private GroundRing _spill;
        private GroundRing _border;
        private GroundRing _inner;
        private GroundRing _centreGlow;
        private GroundRing _highlight;
        private float _w = WorldChallenge.DefaultSide;
        private float _d = WorldChallenge.DefaultSide;
        private CameraFacingFlare _icon;

        private WorldComposition _composition;
        private EnemyMix.AreaCadence _cadence;

        private ChallengeState _state = ChallengeState.Ready;
        private int _waveIndex;
        private readonly Queue<EnemyKind> _beamQueue = new Queue<EnemyKind>();
        private readonly List<RobotEnemy> _waveLive = new List<RobotEnemy>(8);
        private float _beamTimer;
        private readonly List<Arrival> _arrivals = new List<Arrival>(8);
        private bool _waveClearPending;
        private float _waveClearTimer;

        private WaveBanner _waveBanner;
        private bool _tookHit;
        private PlayerHealth _playerHealth;
        private Transform _player;

        private float _wonHoldElapsed;
        private bool _wonFaded;
        private float _noHitBannerElapsed;
        private bool _noHitBannerActive;

        /// <summary>This pad's stable id (MV-1318) — same "a checkpoint can persist/restore by id"
        /// reasoning as <see cref="Canister.Id"/>/<see cref="Pylon.Id"/>.</summary>
        public string Id { get; private set; } = string.Empty;

        public void SetId(string id) => Id = id ?? string.Empty;

        /// <summary>This pad's own area composition (or the world's dial-derived fallback), resolved by
        /// <see cref="MaxWorlds.Arena.WorldMapLoader"/> and handed here via <see cref="MaxWorlds.Arena.MapEntity.challengeComposition"/>
        /// — called before <see cref="Build"/> needs it (<see cref="MaxWorlds.Arena.MapRuntime.BuildChallenge"/>
        /// calls this immediately after <c>AddComponent</c>, same ordering <see cref="MaxWorlds.Arena.MapRuntime.BuildCradle"/>
        /// already uses for <see cref="EnemySpawner.ConfigureAreaComposition"/>).</summary>
        public void SetComposition(WorldComposition composition) => _composition = composition;

        /// <summary>MV-1649: the pad rectangle's X / Z size in metres, centred on this transform. Call before
        /// <see cref="Build"/> (or after - the visual is refreshed). Each side is clamped to at least
        /// <see cref="WorldChallenge.MinSide"/>.</summary>
        public void SetSize(float w, float d)
        {
            _w = Mathf.Max(WorldChallenge.MinSide, w);
            _d = Mathf.Max(WorldChallenge.MinSide, d);
            if (_spawner != null) UpdateVisual();
        }

        /// <summary>Resolved footprint in metres (Tier 2 readout).</summary>
        public Vector2 Size => new Vector2(_w, _d);

        /// <summary>MV-1649: true when <paramref name="worldPos"/>'s XZ is inside the pad rectangle.</summary>
        public bool ContainsXZ(Vector3 worldPos) => DistanceToRect(worldPos) <= 0f;

        /// <summary>MV-1649: XZ distance from <paramref name="worldPos"/> to the nearest point of the rectangle (0 inside).</summary>
        private float DistanceToRect(Vector3 worldPos)
        {
            Vector3 c = transform.position;
            float dx = Mathf.Max(Mathf.Abs(worldPos.x - c.x) - _w * 0.5f, 0f);
            float dz = Mathf.Max(Mathf.Abs(worldPos.z - c.z) - _d * 0.5f, 0f);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Post-build readout, never an authored constant — same "Tier 2" idiom as
        /// <see cref="Canister.IsFusing"/>.</summary>
        public ChallengeState State => _state;

        /// <summary>The current wave's robots this pad itself is still tracking as live — test-only
        /// introspection, same footing as <see cref="EnemySpawner.Cadence"/>. Deliberately this pad's
        /// own bookkeeping rather than <see cref="RobotEnemy.Active"/>/<see cref="RobotEnemy.ActiveCount"/>:
        /// <c>RobotEnemy.OnEnable</c> (which populates that static registry) does not reliably fire off a
        /// plain <c>SetActive(true)</c> toggle under <c>-batchmode -nographics</c>, even though the
        /// spawned robot is otherwise genuinely alive (<see cref="RobotEnemy.Apply"/> seeds its health
        /// directly, independent of <c>OnEnable</c>) — so a test must read this pad's own list, not that
        /// registry, to see what it actually put on the field.</summary>
        public IReadOnlyList<RobotEnemy> LiveWaveRobots => _waveLive;

        /// <summary>How many Supercells <see cref="Win"/> actually placed — 0 before a win, else 1 or 2
        /// depending on whether a hit was recorded. Test-only introspection of the same reliability as
        /// <see cref="LiveWaveRobots"/>: <c>Pickup.OnEnable</c> (which populates <c>Pickup.Active</c>)
        /// has the identical batchmode unreliability as <c>RobotEnemy.OnEnable</c>, so a test reads the
        /// resolved OUTCOME of this pad's own reward computation here rather than trying to count a
        /// registry that a freshly-placed drop may never actually register into under
        /// <c>-batchmode -nographics</c>.</summary>
        public int SupercellsAwarded { get; private set; }

        // --- Static registry — same "the map builds them, Build() registers them, a fresh level wipes
        // them" shape as Canister.Registered. ---
        private static readonly List<ChallengePad> Registered = new List<ChallengePad>(4);

        public static void ResetRegistry() => Registered.Clear();

        /// <summary>The stable ids of every registered pad already WON this run — what a mid-run
        /// checkpoint capture persists. Same shape as <see cref="Canister.DestroyedIds"/>.</summary>
        public static string[] WonIds() => IdsInState(ChallengeState.Won);

        /// <summary>The stable ids of every registered pad already FAILED this run. Same shape as
        /// <see cref="WonIds"/>.</summary>
        public static string[] FailedIds() => IdsInState(ChallengeState.Failed);

        private static string[] IdsInState(ChallengeState state)
        {
            var ids = new List<string>();
            foreach (ChallengePad p in Registered)
                if (p != null && p._state == state && !string.IsNullOrEmpty(p.Id)) ids.Add(p.Id);
            return ids.ToArray();
        }

        /// <summary>Re-applies a checkpoint's already-recorded WON set onto whichever currently-registered,
        /// still-READY pads carry a matching <see cref="Id"/> — called by <see cref="MaxWorlds.Save.SaveSystem.RestoreCheckpoint"/>
        /// on RESUME. Same shape as <see cref="Canister.ApplyCheckpointDestroyedIds"/>. A no-op for an
        /// empty/null set.</summary>
        public static void ApplyCheckpointWonIds(IReadOnlyList<string> wonIds) =>
            ApplyCheckpointState(wonIds, ChallengeState.Won);

        /// <summary>Same as <see cref="ApplyCheckpointWonIds"/>, for the FAILED set.</summary>
        public static void ApplyCheckpointFailedIds(IReadOnlyList<string> failedIds) =>
            ApplyCheckpointState(failedIds, ChallengeState.Failed);

        private static void ApplyCheckpointState(IReadOnlyList<string> ids, ChallengeState state)
        {
            if (ids == null || ids.Count == 0) return;

            foreach (ChallengePad p in Registered)
            {
                if (p == null || p._state != ChallengeState.Ready || string.IsNullOrEmpty(p.Id)) continue;
                for (int i = 0; i < ids.Count; i++)
                {
                    if (ids[i] != p.Id) continue;
                    p.ApplyCheckpointUsed(state);
                    break;
                }
            }
        }

        /// <summary>MV-1318: silently applies a checkpoint's already-recorded outcome — a resume is
        /// restoring history, not re-playing the win/loss, so this skips straight to the resolved visual
        /// state with no wave, no reward placement and no gold hold.</summary>
        private void ApplyCheckpointUsed(ChallengeState state)
        {
            _state = state;
            _wonFaded = true;
            UpdateVisual();
        }

        private void Awake() => Build();

        /// <summary>Construct the hidden spawner and the greybox visuals. Exposed publicly, same reasoning
        /// as <see cref="Canister.Build"/> — <c>Awake</c> never runs as a side effect of <c>AddComponent</c>
        /// outside Play mode, so an EditMode test calls this directly.</summary>
        public void Build()
        {
            if (_spawner != null) return; // already built

            _spawner = GetComponent<EnemySpawner>();
            _spawner.Stop(); // this pad drives its own wave cadence, never the spawner's own timer (AssemblyCradle's own idiom)

            Texture2D solid = VfxMaterials.Solid();
            _spill = GroundRing.Create($"{name} Spill", VfxMaterials.Glow(), additive: true);
            _border = GroundRing.Create($"{name} Border", solid);
            _inner = GroundRing.Create($"{name} Inner", solid);
            _centreGlow = GroundRing.Create($"{name} Centre Glow", VfxMaterials.Glow(), additive: true);
            _highlight = GroundRing.Create($"{name} Highlight", solid);
            _spill.SetQueue(2001);   // MV-1698: draws before characters
            _spill.Lift = 0.060f;
            _border.SetQueue(2002);   // MV-1698: draws before characters
            _border.Lift = 0.064f;
            _inner.SetQueue(2003);   // MV-1698: draws before characters
            _inner.Lift = 0.068f;
            _centreGlow.SetQueue(2004);   // MV-1698: draws before characters
            _centreGlow.Lift = 0.072f;
            _highlight.SetQueue(2005);   // MV-1698: draws before characters
            _highlight.Lift = 0.076f;
            _icon = CameraFacingFlare.Create($"{name} Icon");

            if (!Registered.Contains(this)) Registered.Add(this);
            UpdateVisual();
        }

        private void OnDestroy()
        {
            Registered.Remove(this);
            FinishAllArrivals();
            if (_waveBanner != null) _waveBanner.DestroySelf();
        }

        private void Update() => Tick(Time.deltaTime);

        /// <summary>The per-frame step, pulled out of <see cref="Update"/> with an explicit <paramref name="dt"/>
        /// — same "Tick(dt), not a bare Update()" shape as <see cref="Canister.Tick"/>, so an EditMode test
        /// can drive many simulated seconds with no live Unity frame loop.</summary>
        public void Tick(float dt)
        {
            switch (_state)
            {
                case ChallengeState.Ready:
                    TickReady();
                    break;
                case ChallengeState.Running:
                    TickRunning(dt);
                    break;
                case ChallengeState.Won:
                    if (!_wonFaded || _noHitBannerActive) TickWonFade(dt);
                    break;
                // Failed: fully inert, dark forever — nothing to tick.
            }
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private Transform ResolvePlayer()
        {
            if (_player != null) return _player;
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            _player = p != null ? p.transform : null;
            return _player;
        }

        private void TickReady()
        {
            Transform player = ResolvePlayer();
            if (player == null) return;
            if (ContainsXZ(player.position)) StartChallenge(player);
        }

        private void StartChallenge(Transform player)
        {
            _state = ChallengeState.Running;
            _waveIndex = 0;
            _tookHit = false;
            _cadence = new EnemyMix.AreaCadence(_composition);

            _playerHealth = player.GetComponentInParent<PlayerHealth>();
            if (_playerHealth != null) _playerHealth.Died += OnPlayerDied;
            // MV-1318: force-field-absorbed hits never reach HudSignals.PlayerHit at all — a FULLY
            // absorbed hit returns out of PlayerHealth.TakeDamage before EmitPlayerHit fires — so
            // subscribing here already excludes them with no extra plumbing (ticket: "Force-field-absorbed
            // hits do not count as hits").
            HudSignals.PlayerHit += OnPlayerHit;

            BeginWave();
            UpdateVisual();
        }

        private void BeginWave()
        {
            _beamQueue.Clear();
            _waveLive.Clear();
            _beamTimer = 0f;

            int count = WaveSizes[_waveIndex];
            for (int i = 0; i < count; i++)
                if (_cadence.TryNextKind(out EnemyKind kind)) _beamQueue.Enqueue(kind);

            HudSignals.EmitObjective($"WAVE {_waveIndex + 1}/{WaveSizes.Length}", ReadyColor);

            // MV-1647: the big centre-screen banner, shown as each wave begins.
            if (_waveBanner == null) _waveBanner = WaveBanner.Create(ReadyColor);
            _waveBanner.Show($"WAVE {_waveIndex + 1}", WaveBanner.HoldSeconds);
        }

        /// <summary>MV-1647: the centre "WAVE n" banner (null until the first wave begins).</summary>
        public WaveBanner Banner => _waveBanner;

        private void TickRunning(float dt)
        {
            if (_playerHealth != null && !_playerHealth.IsAlive) { Fail(); return; }

            Transform player = ResolvePlayer();
            if (player != null && DistanceToRect(player.position) > FailDistance)
            {
                Fail();
                return;
            }

            TickBeamIn(dt);
            TickArrivals(dt);

            if (_beamQueue.Count == 0 && _waveLive.Count == 0 && !_waveClearPending)
            {
                if (_waveIndex + 1 >= WaveSizes.Length) { Win(); return; }
                _waveClearPending = true;
                _waveClearTimer = 0f;
            }

            if (_waveClearPending)
            {
                _waveClearTimer += dt;
                if (_waveClearTimer >= WaveClearDelaySeconds)
                {
                    _waveClearPending = false;
                    _waveIndex++;
                    BeginWave();
                }
            }

            PulseRunningVisual();
        }

        private void TickBeamIn(float dt)
        {
            if (_beamQueue.Count == 0) return;
            _beamTimer -= dt;
            if (_beamTimer > 0f) return;
            _beamTimer = BeamIntervalSeconds;
            SpawnWaveRobot(_beamQueue.Dequeue());
        }

        /// <summary>One robot of <paramref name="kind"/>, through the shared spawn pipeline (ticket: "same
        /// construction, budget and landing clamp as every other spawn") — <see cref="EnemySpawner.SpawnExact"/>
        /// builds/pools and rolls elites exactly like any other spawn, then this repositions it onto the
        /// pad's own 6-9 m ring, snapped onto walkable floor the same way <see cref="AssemblyCradle.PlaceOnOutPad"/>
        /// snaps its own out-pad spawn (the "landing clamp"). Empty <paramref name="kind"/> spawn list
        /// (a population-cap refusal) is a no-op, same as every other <c>SpawnExact</c> caller in this
        /// codebase accepts.</summary>
        private void SpawnWaveRobot(EnemyKind kind)
        {
            List<RobotEnemy> spawned = _spawner.SpawnExact(kind, 1, ignorePerFactoryCap: true);
            if (spawned.Count == 0) return;

            RobotEnemy e = spawned[0];
            Vector3 point = ResolveRingPoint();
            e.transform.position = point;
            Vector3 face = Flat(transform.position - point);
            if (face.sqrMagnitude > 0.0001f) e.transform.rotation = Quaternion.LookRotation(face.normalized, Vector3.up);

            e.Died += OnWaveRobotDied;
            _waveLive.Add(e);

            // MV-1651: counts as live at once (wave-clear), but is frozen/untouchable and scaled to 0 until landed.
            _arrivals.Add(new Arrival(this, e, point));
        }

        private void TickArrivals(float dt)
        {
            for (int i = _arrivals.Count - 1; i >= 0; i--)
                if (_arrivals[i].Tick(dt)) _arrivals.RemoveAt(i);
        }

        /// <summary>Ends every in-flight arrival at once - robot unfrozen at full size, effects gone.</summary>
        private void FinishAllArrivals()
        {
            foreach (Arrival a in _arrivals) a.Finish();
            _arrivals.Clear();
        }

        private static void DestroyObject(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o);
        }

        private Vector3 ResolveRingPoint()
        {
            // MV-1649: a random point on the rectangle's perimeter (side picked by length), pushed
            // straight outward 6-9 m - so the distance to the nearest point of the rectangle is 6-9 m.
            float hw = _w * 0.5f, hd = _d * 0.5f;
            float t = Random.Range(0f, 2f * (_w + _d));
            Vector3 edge, normal;
            if (t < _w) { edge = new Vector3(-hw + t, 0f, hd); normal = Vector3.forward; }
            else if (t < 2f * _w) { edge = new Vector3(-hw + (t - _w), 0f, -hd); normal = Vector3.back; }
            else if (t < 2f * _w + _d) { edge = new Vector3(hw, 0f, -hd + (t - 2f * _w)); normal = Vector3.right; }
            else { edge = new Vector3(-hw, 0f, -hd + (t - 2f * _w - _d)); normal = Vector3.left; }
            Vector3 raw = transform.position + edge + normal * Random.Range(RingMinRadius, RingMaxRadius);

            MapData map = EnemyNavigation.Map;
            return map != null ? map.SnapToWalkableSurface(transform.position, raw, RingEdgeMargin) : raw;
        }

        private void OnWaveRobotDied(RobotEnemy e)
        {
            e.Died -= OnWaveRobotDied;
            _waveLive.Remove(e);
        }

        private void OnPlayerHit(Vector3 pos, Vector3 dir, bool isContact) => _tookHit = true;

        private void OnPlayerDied() => Fail();

        /// <summary>All three waves cleared (ticket Change 4) — 1 Supercell, 2 if <see cref="_tookHit"/>
        /// never fired across the whole attempt.</summary>
        private void Win()
        {
            _state = ChallengeState.Won;
            _wonHoldElapsed = 0f;
            _wonFaded = false;
            _noHitBannerElapsed = 0f;
            _noHitBannerActive = !_tookHit;
            StopListening();

            int count = _tookHit ? 1 : 2;
            SupercellsAwarded = count;
            PickupDirector director = PickupDirector.EnsureInstalled();
            for (int i = 0; i < count; i++)
            {
                Vector3 offset = count == 1 ? Vector3.zero : new Vector3((i == 0 ? -0.6f : 0.6f), 0f, 0f);
                director.PlacePickupAt(PickupKind.Supercell, transform.position + offset);
            }

            HudSignals.EmitObjective(!_tookHit ? "NO HIT — DOUBLE" : null, WonColor);
            UpdateVisual();
        }

        /// <summary>Max died, or strayed more than <see cref="FailDistance"/> from the pad while it ran
        /// (ticket Change 5) — the remaining challenge robots are left exactly as they are: nothing here
        /// despawns or detaches them, they simply stop being tracked by this pad and carry on as ordinary
        /// robots on the field, same as the ticket's own "remaining challenge robots stay as ordinary
        /// robots" spells out.</summary>
        private void Fail()
        {
            _state = ChallengeState.Failed;
            StopListening();
            FinishAllArrivals();
            _beamQueue.Clear();
            _waveLive.Clear();
            HudSignals.EmitObjective(null, default);
            UpdateVisual();
        }

        private void StopListening()
        {
            if (_playerHealth != null)
            {
                _playerHealth.Died -= OnPlayerDied;
                _playerHealth = null;
            }
            HudSignals.PlayerHit -= OnPlayerHit;

            foreach (RobotEnemy r in _waveLive)
                if (r != null) r.Died -= OnWaveRobotDied;
        }

        // ---------------------------------------------------------------- Visual (ticket Change 2)

        private void UpdateVisual()
        {
            switch (_state)
            {
                case ChallengeState.Ready:
                    ShowPad(1f, true);
                    _icon.Show(IconCenter, IconDiameter, ReadyColor);
                    break;
                case ChallengeState.Running:
                    ShowPad(1f, true);
                    _icon.Show(IconCenter, IconDiameter, RunningColor);
                    break;
                case ChallengeState.Won:
                    ShowSpent(WonColor);
                    _icon.Hide();
                    break;
                case ChallengeState.Failed:
                    ShowSpent(UsedColor);
                    _icon.Hide();
                    break;
            }
        }

        private Vector3 IconCenter => transform.position + Vector3.up * IconHeight;

        /// <summary>The lit look (READY / RUNNING): light spill, dark-red border, red inner brightest at the
        /// centre, thin highlight line just inside the border. <paramref name="brightness"/> scales the inner.</summary>
        private void ShowPad(float brightness, bool lit)
        {
            Vector3 c = transform.position;
            float iw = Mathf.Max(_w - 2f * BorderWidth, 0.05f);
            float id = Mathf.Max(_d - 2f * BorderWidth, 0.05f);

            _spill.ShowRect(c, _w + 2f * SpillMargin, _d + 2f * SpillMargin, SpillColor);
            _border.ShowRect(c, _w, _d, BorderColor);
            _inner.ShowRect(c, iw, id, Scale(InnerEdgeColor, brightness));
            _centreGlow.ShowRect(c, iw, id, Scale(CentreGlowColor, brightness));
            _highlight.ShowRect(c + new Vector3(0f, 0f, id * 0.5f - HighlightThickness * 0.5f),
                iw, HighlightThickness, Scale(HighlightColor, brightness));
        }

        /// <summary>WON (gold inner) or used (dark grey inner): no spill, no centre glow, no highlight.</summary>
        private void ShowSpent(Color inner)
        {
            Vector3 c = transform.position;
            float iw = Mathf.Max(_w - 2f * BorderWidth, 0.05f);
            float id = Mathf.Max(_d - 2f * BorderWidth, 0.05f);
            _spill.Hide();
            _centreGlow.Hide();
            _highlight.Hide();
            _border.ShowRect(c, _w, _d, Scale(BorderColor, 0.7f));
            _inner.ShowRect(c, iw, id, inner);
        }

        private static Color Scale(Color c, float k) => new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), c.a);

        /// <summary>RUNNING (ticket: "inner pulses") - a plain sine brightness oscillation. Cosmetic only;
        /// nothing in this codebase asserts a rendered pixel outside the conformance harness (MV-465
        /// Rule 2/Tier 3), so this never needs to be deterministic for a test.</summary>
        private void PulseRunningVisual()
        {
            float pulse = 0.85f + 0.2f * Mathf.Sin(Time.time * PulseHz * Mathf.PI * 2f);
            ShowPad(pulse, true);
        }

        private void TickWonFade(float dt)
        {
            if (!_wonFaded)
            {
                _wonHoldElapsed += dt;
                if (_wonHoldElapsed >= WonGoldHoldSeconds)
                {
                    _wonFaded = true;
                    ShowSpent(UsedColor);
                }
            }

            // The "NO HIT — DOUBLE" banner outlives the gold hold on its own, longer clock — ticked
            // independently so a short WonGoldHoldSeconds never truncates the banner the player is still
            // reading.
            if (_noHitBannerActive)
            {
                _noHitBannerElapsed += dt;
                if (_noHitBannerElapsed >= NoHitBannerSeconds)
                {
                    _noHitBannerActive = false;
                    HudSignals.EmitObjective(null, default);
                }
            }
        }

        /// <summary>MV-1651: one robot's arrival. 0 - 0.6 s: floor ring grows to 1.2 m. 0.6 s: beam (1.2 m x 3 m,
        /// 0.5 s) starts and the robot scales 0 -> full over 0.3 s with a white-hot flash at its feet. The robot is
        /// frozen (no move/fire/contact, <see cref="RobotEnemy.TakeDamage"/> ignored) until it reaches full size.</summary>
        private sealed class Arrival
        {
            private readonly RobotEnemy _robot;
            private readonly Vector3 _point;
            private readonly Vector3 _fullScale;
            private readonly GroundRing _ring;
            private LightPillar _pillar;
            private GroundRing _flash;
            private float _t;
            private bool _done;
            private bool _landed;

            public Arrival(ChallengePad pad, RobotEnemy robot, Vector3 point)
            {
                _robot = robot;
                _point = point;
                _fullScale = robot.transform.localScale;
                robot.SetCutsceneFrozen(true);
                robot.transform.localScale = Vector3.zero;
                _ring = GroundRing.Create($"{pad.name} Arrival Telegraph", VfxMaterials.Glow(), additive: true);
                _ring.Show(point, 0.0f, BeamColor);
            }

            /// <summary>Advances by <paramref name="dt"/>; true once finished.</summary>
            public bool Tick(float dt)
            {
                if (_done) return true;
                _t += dt;
                if (_robot == null) { Cleanup(); return true; }

                if (_t < TelegraphSeconds)
                {
                    _ring.Show(_point, TelegraphDiameter * 0.5f * (_t / TelegraphSeconds), BeamColor);
                    return false;
                }

                float since = _t - TelegraphSeconds;
                if (_pillar == null)
                {
                    _ring.Hide();
                    _pillar = LightPillar.Create("Challenge Arrival Beam");
                    _pillar.Show(_point, BeamWidth, BeamHeight, BeamColor);
                    _flash = GroundRing.Create("Challenge Arrival Flash", VfxMaterials.Glow(), additive: true);
                }
                if (since >= BeamLifeSeconds && _pillar.Visible) _pillar.Hide();

                if (since < MaterialiseSeconds)
                {
                    float k = since / MaterialiseSeconds;
                    _robot.transform.localScale = _fullScale * k;
                    _flash.Show(_point, 0.9f * (1f - 0.5f * k), FlashColor);
                    return false;
                }

                Land();
                // Beam may outlast the landing; keep ticking only for the visuals.
                if (since >= BeamLifeSeconds) { Cleanup(); return true; }
                return false;
            }

            private void Land()
            {
                if (_landed) return;
                _landed = true;
                _robot.transform.localScale = _fullScale;
                _robot.SetCutsceneFrozen(false);
                if (_flash != null) _flash.Hide();
            }

            /// <summary>Immediate end (pad failed / destroyed): robot lands now, effects removed.</summary>
            public void Finish()
            {
                if (_done) return;
                if (_robot != null && !_landed)
                {
                    _landed = true;
                    _robot.transform.localScale = _fullScale;
                    _robot.SetCutsceneFrozen(false);
                }
                Cleanup();
            }

            private void Cleanup()
            {
                _done = true;
                if (_ring != null) DestroyObject(_ring.gameObject);
                if (_pillar != null) DestroyObject(_pillar.gameObject);
                if (_flash != null) DestroyObject(_flash.gameObject);
            }
        }
    }
}
