using System;
using UnityEngine;
using MaxWorlds.Combat;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.UI;
using MaxWorlds.VFX;
using MaxWorlds.Weapons;

namespace MaxWorlds.Player
{
    /// <summary>
    /// Minimal player damage receiver (slice). Implements <see cref="IDamageable"/>
    /// so enemy contact damage (YT-36) has a target. HP binds to the HUD (YT-30) via
    /// <see cref="Normalized"/> + <see cref="Changed"/>.
    ///
    /// Since YT-80 it also trickles back up out of combat (<see cref="Regenerate"/>). Health only
    /// ever fell before, so a scrape in the first factory was carried to the boss, and the run was
    /// effectively decided minutes before it ended. The trickle pays out breathing room you had to
    /// earn by disengaging — and it is far too slow to stand in a pack and out-heal it.
    /// </summary>
    [RequireComponent(typeof(PlayerController))]
    [MaxWorlds.Core.PerfSection("player")]
    public sealed class PlayerHealth : MonoBehaviour, IDamageable, IHealthReadout
    {
        /// <summary>Max's authored base health (MV-1661: named so <c>MaxPowerModel</c> reads the same value).</summary>
        public const float DefaultMaxHealth = 500f;

        [SerializeField] private float maxHealth = DefaultMaxHealth;  // MV-658: baked from Lee's 2026-09-02 tuning pass (was 200, MV-315)

        // Regen is authored in PlayerTuning, NOT as [SerializeField]s — a serialized field on a
        // component that lives in Backyard_Slice.unity gets baked into the scene, and the scene then
        // silently outranks the code (YT-80).

        private float _health;
        private float _timeSinceDamage;

        /// <summary>Seconds left on the Pipe Turret's CORRODED status (MV-691) — 0 when not corroded.
        /// Ticked down in <see cref="Update"/>, refreshed (never stacked) by <see cref="ApplyCorroded"/>
        /// while Max stands in a <see cref="MaxWorlds.Enemies.CorrosionPuddle"/>.</summary>
        private float _corrodedTimer;

        public bool IsAlive => _health > 0f;
        public Team Team => Team.Player;

        /// <summary>Effective max HP — the dev tuning panel may be overriding it this session
        /// (YT-105). Everything downstream (regen ceiling, the HUD bar) reads through here, so a
        /// slider move is felt everywhere at once.</summary>
        public float Max => DevTuning.Or(DevTuning.PlayerMaxHealth, maxHealth)
            * AbilityTuning.PlayerMaxHealthMultiplier(RigState.Level(HealthNodeId));   // MV-1536: HEALTH (e_hp)

        /// <summary>MV-1536: the ENERGY board node that raises Max's maximum health.</summary>
        public const string HealthNodeId = "e_hp";

        /// <summary>MV-1537: Max's max HP at the TOP HEALTH level - what the full-width top-HUD bar stands for.</summary>
        public float MaxAtTopHealthLevel => DevTuning.Or(DevTuning.PlayerMaxHealth, maxHealth)
            * AbilityTuning.PlayerMaxHealthMultiplier(Mathf.Max(RigState.Level(HealthNodeId), RigBoard.MaxLevel(HealthNodeId)));

        private float _lastMax;

        /// <summary>MV-1536: a HEALTH level bought (or lost) re-fits current HP by the same amount the
        /// max moved — a purchase never lowers or merely re-caps health; a drop clamps.</summary>
        private void OnRigChanged()
        {
            float max = Max;
            if (max > _lastMax && _health > 0f) _health += max - _lastMax;
            _health = Mathf.Min(_health, max);
            _lastMax = max;
            Changed?.Invoke(_health);
        }

        private void OnDestroy() => RigState.Changed -= OnRigChanged;

        /// <summary>The authored max, ignoring any dev override — the panel's 100% reference.</summary>
        public float AuthoredMax => maxHealth;

        public float Current => _health;
        public float Normalized => Max > 0f ? _health / Max : 0f;

        /// <summary>Whether Max is currently CORRODED (MV-691) — the Pipe Turret's puddle status.</summary>
        public bool IsCorroded => CorrodedStatus.IsActive(_corrodedTimer);

        /// <summary>Seconds left on the CORRODED status, 0 when inactive — the resolved value a test
        /// reads, never an authored constant.</summary>
        public float CorrodedRemaining => _corrodedTimer;

        /// <summary>What <see cref="TakeDamage"/> actually multiplies an incoming hit by right now —
        /// 1.25x while corroded, 1x otherwise.</summary>
        public float DamageTakenMultiplier => CorrodedStatus.MultiplierFor(_corrodedTimer);

        /// <summary>Marks Max CORRODED for a fresh <see cref="CorrodedStatus.Duration"/> (MV-691) —
        /// called every tick a <see cref="MaxWorlds.Enemies.CorrosionPuddle"/> finds him standing
        /// inside it. Refreshes rather than stacks, same "never shortens, only ever refreshes to the
        /// authored ceiling" idiom as every other timed status in this project.</summary>
        public void ApplyCorroded() => _corrodedTimer = CorrodedStatus.Refresh();

        /// <summary>
        /// Re-settle current HP against a max that just changed underneath it (YT-105). Raising the
        /// ceiling leaves Max where he stood — you get headroom, not a free heal — while lowering it
        /// has to clamp or the bar would read over 100%. Either way the HUD is told, because it
        /// binds <see cref="Changed"/> and would otherwise keep drawing the old fraction.
        /// </summary>
        public void RefreshMax()
        {
            _health = Mathf.Min(_health, Max);
            _lastMax = Max;
            Changed?.Invoke(_health);
        }

        /// <summary>Fired when HP changes (HUD subscribes). Arg = current HP.</summary>
        public event Action<float> Changed;

        /// <summary>Fired once, the instant HP reaches zero (MV-427) — what a death-continues-the-run
        /// flow hangs off instead of inferring death from <see cref="Changed"/> landing on zero. Not
        /// fired again until a subsequent <see cref="Revive"/> and a fresh fall, since
        /// <see cref="TakeDamage"/> already early-returns while <see cref="IsAlive"/> is false.</summary>
        public event Action Died;

        // --- IHealthReadout (YT-111): what the floating bar over Max reads. ---
        public float HealthNormalized => Normalized;
        public float HealthCurrent => _health;
        public string ReadoutName => "MAX";

        /// <summary>The RCDA's own case of <see cref="PrimaryGaugeColor"/> — water blue (#33A0EB).</summary>
        private static readonly Color WaterColor = new Color(0.20f, 0.62f, 0.92f);

        /// <summary>MV-825: matches the LPPE bolt's own glow sheath colour exactly — the gauge reads
        /// the primary's tank, so it must move with whatever that primary actually fires. MV-805 keyed
        /// this to the bolt itself when the whole bolt was one orange tint; MV-825 split the bolt into
        /// a white-hot core plus this orange sheath, and the sheath is the one that carries the
        /// weapon's own "identity" colour now (see <c>SeekerPulse.SheathTintOpaque</c>).</summary>
        private static readonly Color LppeGaugeColor = new Color(1.00f, 0.45f, 0.10f);

        /// <summary>MV-760: which tank the gauge above Max's head reads from, switched on the equipped
        /// primary rather than hard-wired to the RCDA — so a World 4 primary is one further case here,
        /// not a special branch bolted on elsewhere.</summary>
        private static Color PrimaryGaugeColor =>
            WeaponSystemState.ActivePrimary == WeaponCatalog.PrimaryKind.Lppe ? LppeGaugeColor
            : WeaponSystemState.ActivePrimary == WeaponCatalog.PrimaryKind.LightMissile ? LightMissile.GaugeColor
            : WaterColor;

        /// <summary>MV-1367: the gauge's colour for the primary equipped right now — re-read every frame
        /// by the bar, since the loadout can change after the bar is built.</summary>
        public static Color ResolvedPrimaryGaugeColor() => PrimaryGaugeColor;

        private WaterBlaster _blaster;
        private PulseLaser _pulseLaser;
        private Undertow _undertow;
        private Ricochet _ricochet;
        private LightMissile _lightMissile;
        private PlayerAbilities _abilities;

        /// <summary>MV-1005: Max's own red hit-flash/spark/low-HP-smoke read — built in
        /// <see cref="Initialize"/>, same component every Sentinel carries.</summary>
        private DamageFeedbackVfx _damageFeedback;

        /// <summary>Max's abilities component, for the Force Field absorb hook below — resolved lazily
        /// and cached, same reason/shape as <see cref="PrimaryEnergyNormalized"/>'s <see cref="_blaster"/> read.</summary>
        private PlayerAbilities Abilities
        {
            get
            {
                if (_abilities == null) _abilities = GetComponent<PlayerAbilities>();
                return _abilities;
            }
        }

        private void Awake() => Initialize();

        /// <summary>
        /// Set starting HP and hang the floating status bar. Called from Awake; exposed publicly
        /// (MV-464) so an EditMode test can invoke it directly — Awake never runs as a side effect
        /// of AddComponent outside Play mode.
        /// </summary>
        public void Initialize()
        {
            _health = Max;
            _lastMax = Max;
            _capStarted = false;
            _lastStandUntil = float.NegativeInfinity;
            _lastStandArmed = true;
            RigState.Changed -= OnRigChanged;
            RigState.Changed += OnRigChanged;

            // MV-722: no hit has ever landed yet, so the first one must resolve as an isolated
            // PROJECTILE hit, not CONTACT — see IsContactHit below.
            _timeSinceDamage = float.MaxValue;

            // MV-1509: Max's status (health + primary gauge) is no longer a floating bar over his head —
            // HudController draws it as two fixed bars across the top of the screen, reading
            // Normalized / Current / PrimaryEnergyNormalized / ResolvedPrimaryGaugeColor from here.

            // MV-1005: get-or-add, since a re-Initialize (Revive/tests) must never stack a second one.
            _damageFeedback = GetComponent<DamageFeedbackVfx>();
            if (_damageFeedback == null) _damageFeedback = gameObject.AddComponent<DamageFeedbackVfx>();
            _damageFeedback.Initialize();
            _damageFeedback.Init(() => Normalized);

            // MV-1071: Max's visible body is MaxRig, a separate scene-root object this PlayerHealth
            // object knows nothing about and which may not exist yet (the rig installs AfterSceneLoad,
            // possibly after this very Initialize) — resolved lazily off MaxRig.Instance, never a
            // per-hit Find*.
            _damageFeedback.SetExternalBodySource(() => MaxRig.Instance != null ? MaxRig.Instance.BodyRenderers : null);
        }

        /// <summary>MV-760, generalised by MV-1088 and MV-1288: the equipped primary's own tank, 0..1,
        /// for the floating gauge — resolved through <see cref="IPrimaryEnergy"/> from whichever
        /// component <see cref="WeaponSystemState.ActivePrimary"/> actually names, instead of
        /// special-casing a couple of primaries and falling through to the RCDA for anything else (the
        /// fallthrough that silently swallowed UNDERTOW in MV-1088, then RICOCHET and LIGHT MISSILE in
        /// MV-1288: each one's own tank drained under fire, but nothing read it, so the gauge showed the
        /// idle RCDA's full tank). Every primary resolved lazily and cached, since whichever one is
        /// attached may not exist yet on the frame this runs. Public so an EditMode test can read exactly
        /// what the gauge is given, through the real entry point rather than a reflected field.</summary>
        public float PrimaryEnergyNormalized()
        {
            IPrimaryEnergy active = ActivePrimaryEnergySource();
            return active != null ? active.EnergyNormalized : 1f;
        }

        private IPrimaryEnergy ActivePrimaryEnergySource()
        {
            switch (WeaponSystemState.ActivePrimary)
            {
                case WeaponCatalog.PrimaryKind.Lppe:
                    if (_pulseLaser == null) _pulseLaser = GetComponent<PulseLaser>();
                    return _pulseLaser;

                case WeaponCatalog.PrimaryKind.Undertow:
                    if (_undertow == null) _undertow = GetComponent<Undertow>();
                    return _undertow;

                case WeaponCatalog.PrimaryKind.Ricochet:
                    if (_ricochet == null) _ricochet = GetComponent<Ricochet>();
                    return _ricochet;

                case WeaponCatalog.PrimaryKind.LightMissile:
                    if (_lightMissile == null) _lightMissile = GetComponent<LightMissile>();
                    return _lightMissile;

                default:
                    if (_blaster == null) _blaster = GetComponent<WaterBlaster>();
                    return _blaster;
            }
        }

        /// <summary>Every current contact-damage cooldown (<see cref="MaxWorlds.Enemies.RobotCompositionTuning.DefaultContactCooldown"/>,
        /// the boss's own <c>BossTuning.ContactCooldown</c>) is 1.0 s, so a repeat hit landing within
        /// this window — from the same attacker's next tick, or a second one in a crowd — still reads
        /// as ongoing contact rather than a fresh isolated strike. The margin above that raw 1.0 s
        /// absorbs frame-timing slack.</summary>
        private const float ContactCadenceSeconds = 1.5f;

        /// <summary>
        /// Which subtle hit effect a landing blow should raise (MV-722): true (CONTACT) when the
        /// previous hit landed less than <see cref="ContactCadenceSeconds"/> ago — the signature a
        /// crowd, a boss's contact tick or a beam/flood produce by hitting repeatedly — false
        /// (PROJECTILE) for a hit landing with nothing recent before it. Pure and static, same
        /// "testable without a live timer" idiom as <see cref="Regenerate"/>, so it can be told apart
        /// at the one site every hit already passes through, without touching any attacker.
        /// </summary>
        public static bool IsContactHit(float timeSinceLastHit) => timeSinceLastHit < ContactCadenceSeconds;

        public void TakeDamage(in DamageInfo info)
        {
            if (!IsAlive) return;
            if (DevMode.IsInvincible) return;                      // dev/filming only; off by default (YT-60)
            if (!DamageRules.Applies(info.Attacker, Team)) return; // no friendly fire

            // MV-1510: OVERSHIELD - ZERO damage from every source (knockback is applied elsewhere and is untouched).
            // Independent of Force Field. No red hit flash: the gold spark burst replaces it.
            if (MaxWorlds.Pickups.BoosterState.IsActive(MaxWorlds.Pickups.BoosterKind.Overshield))
            {
                MaxWorlds.Pickups.BoosterState.ReportBlockedHit(info.Point);
                return;
            }

            // MV-691: CORRODED amplifies the INCOMING hit itself (20 -> 25 at the ticket's own 1.25x),
            // applied before Force Field ever sees it — the shield still absorbs off the amplified
            // total, not the pre-corrosion one.
            float rawAmount = info.Amount * DamageTakenMultiplier;

            // MV-361: Force Field eats as much of the hit as its remaining budget allows, before HP
            // ever sees it — every damage source funnels through here, so the bubble needs no special
            // case per attacker (contact lunge, beam tick, missile splash all arrive as one DamageInfo).
            float amount = Abilities != null ? Abilities.AbsorbForceFieldDamage(rawAmount) : rawAmount;
            if (amount <= 0f) return;

            // MV-1543: LAST STAND halves the hit (before the cap - both stack), then the intake cap
            // discards whatever the 1 s budget cannot pay for. Neither grants invulnerability.
            float now = Governed ? TimeSource() : 0f;
            if (Governed)
            {
                RearmLastStandIfRecovered();
                if (now < _lastStandUntil)
                    amount *= DevTuning.Or(DevTuning.LastStandDamageMultiplier, PlayerTuning.DefaultLastStandDamageMultiplier);
                amount = TakeFromCapBudget(amount, now);
            }

            // MV-722: read the gap since the PREVIOUS hit before it resets below, so CombatVfx can
            // raise a small directional spark for an isolated hit or a subtler, continuous-feeling
            // read for one arriving on the heels of the last — feedback the health bar alone never gave.
            HudSignals.EmitPlayerHit(info.Point, info.Direction, IsContactHit(_timeSinceDamage));

            float healthBefore = _health;
            _health = Mathf.Max(0f, _health - amount);
            if (Governed) MaybeOpenLastStand(healthBefore, now);
            // MV-1005: red flash/sparks — adds to, doesn't replace, the EmitPlayerHit above; runs after
            // the HP write so its low-HP smoke gate reads the POST-hit value. Not "?." — Unity's
            // fake-null only resolves through its own overloaded == / !=, never the null-conditional
            // operator (see the matching note in Sentinel.TakeDamage).
            if (_damageFeedback != null) _damageFeedback.OnHit(info.Point);
            _timeSinceDamage = 0f;
            Changed?.Invoke(_health);
            if (_health <= 0f) Died?.Invoke();
        }

        // ---------- MV-1543: intake cap + LAST STAND ----------

        /// <summary>Clock the cap's token bucket and the LAST STAND window read - <c>Time.time</c> in
        /// play, replaceable so an EditMode test can step time without a frame loop.</summary>
        public Func<float> TimeSource
        {
            get => _timeSource ?? DefaultClock;
            set => _timeSource = value;
        }
        private Func<float> _timeSource;
        private static float DefaultClock() => Time.time;

        /// <summary>The rules run in play, or in a test that supplied its own clock. Edit-mode tests
        /// that stage health with one big hit have no advancing clock, so the bucket would be wrong there.</summary>
        private bool Governed => Application.isPlaying || _timeSource != null;

        private float _capBudget = float.MaxValue;   // clamped to capacity on first use
        private float _capLastTime;
        private bool _capStarted;
        private float _lastStandUntil = float.NegativeInfinity;
        private bool _lastStandArmed = true;

        /// <summary>True while the LAST STAND window is open - what the HUD edge warning keys off.</summary>
        public bool LastStandActive => TimeSource() < _lastStandUntil;

        private float CapCapacity => DevTuning.Or(DevTuning.DamageCapPercentPerSecond, PlayerTuning.DefaultCapPercentPerSecond) / 100f * Max;

        /// <summary>Token bucket: refills continuously at cap x Max per second, stores at most one
        /// second's worth. Returns what the hit actually costs; the excess is discarded, never deferred.</summary>
        private float TakeFromCapBudget(float amount, float now)
        {
            float cap = CapCapacity;
            if (!_capStarted) { _capBudget = cap; _capLastTime = now; _capStarted = true; }
            _capBudget = Mathf.Min(cap, _capBudget + Mathf.Max(0f, now - _capLastTime) * cap);
            _capLastTime = now;
            float taken = Mathf.Min(amount, _capBudget);
            _capBudget -= taken;
            return taken;
        }

        private void RearmLastStandIfRecovered()
        {
            if (!_lastStandArmed && _health >= DevTuning.Or(DevTuning.LastStandRearm, PlayerTuning.DefaultLastStandRearm) * Max)
                _lastStandArmed = true;
        }

        private void MaybeOpenLastStand(float healthBefore, float now)
        {
            float threshold = DevTuning.Or(DevTuning.LastStandThreshold, PlayerTuning.DefaultLastStandThreshold) * Max;
            if (!_lastStandArmed || _health <= 0f || healthBefore < threshold || _health >= threshold) return;
            _lastStandArmed = false;
            _lastStandUntil = now + DevTuning.Or(DevTuning.LastStandSeconds, PlayerTuning.DefaultLastStandSeconds);
            HudSignals.EmitLastStandOpened(transform.position);
        }

        /// <summary>Set current HP directly (clamped to 0..Max) - a heal/restore path, and what a test
        /// uses to stage a health value. Re-arms LAST STAND if it lands at or above the re-arm line.</summary>
        public void SetCurrent(float hp)
        {
            _health = Mathf.Clamp(hp, 0f, Max);
            RearmLastStandIfRecovered();
            Changed?.Invoke(_health);
        }

        /// <summary>Bring Max back after a death continues the run (MV-427) — full HP, same shape as a
        /// fresh <see cref="Awake"/>. <see cref="IsAlive"/> flips back true the instant this runs, so
        /// ordinary damage/regen resume on the next frame exactly as if he had never fallen.</summary>
        public void Revive()
        {
            _capStarted = false;
            _lastStandUntil = float.NegativeInfinity;
            _lastStandArmed = true;
            _health = Max;
            _timeSinceDamage = 0f;
            Changed?.Invoke(_health);
        }

        /// <summary>
        /// HP after <paramref name="dt"/> seconds of regen (YT-80). Pure, so the trickle can be
        /// tested without a scene or a clock, per the house rule.
        ///
        /// Never revives a corpse and never overfills: at 0 HP the run is over, and Max is dead
        /// before this is ever reached.
        /// </summary>
        public static float Regenerate(float current, float max, float timeSinceDamage,
                                       float delay, float perSec, float dt)
        {
            if (current <= 0f || current >= max) return current;
            if (timeSinceDamage < delay) return current;
            return Mathf.Min(max, current + Mathf.Max(0f, perSec) * Mathf.Max(0f, dt));
        }

        private void Update()
        {
            if (!IsAlive) return;
            float dt = Time.deltaTime;
            _timeSinceDamage += dt;
            _corrodedTimer = CorrodedStatus.Tick(_corrodedTimer, dt);

            float before = _health;
            _health = Regenerate(_health, Max, _timeSinceDamage,
                                 PlayerTuning.RegenDelay, PlayerTuning.RegenPerSec, dt);
            RearmLastStandIfRecovered();
            if (!Mathf.Approximately(before, _health)) Changed?.Invoke(_health);
        }
    }
}
