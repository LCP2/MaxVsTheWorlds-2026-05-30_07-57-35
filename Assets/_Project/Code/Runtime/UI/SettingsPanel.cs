using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.InputSystem.UI;
using MaxWorlds.Arena;
using MaxWorlds.Audio;
using MaxWorlds.CameraRig;
using MaxWorlds.Combat;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Bosses;
using MaxWorlds.Factories;
using MaxWorlds.Pickups;
using MaxWorlds.Player;
using MaxWorlds.Rendering;
using MaxWorlds.Upgrades;
using MaxWorlds.Weapons;

namespace MaxWorlds.UI
{
    /// <summary>
    /// The Settings panel (YT-120) — a panel of live tuning sliders, opened via <see cref="OpenFromHome"/>
    /// from the Home screen's own SETTINGS button (MV-961 removed the in-game gear that used to open it).
    ///
    /// It began as a dev-only overlay (YT-105) gated behind a build-time scripting define. That
    /// define was injected by editing ProjectSettings.asset mid-CI, which dirtied the git tree and
    /// tripped the version guard, so the iOS build failed the moment the panel was turned on
    /// (YT-119). The fix Lee asked for is the honest one: make it a real Settings panel that is
    /// ALWAYS compiled into every build. No <c>#if</c>, no define, no build-time file edits — the
    /// gear is simply always there, and a slider a player moves takes effect live through
    /// <see cref="DevTuning"/>.
    ///
    /// The sliders are still the combat-feel numbers: every one is a feel call, and a feel call
    /// costs a guess → build → deploy → play round trip to evaluate. On a phone that round trip is
    /// minutes, so this lets a value be found by sweeping past it and coming back.
    ///
    /// Built in uGUI, NOT IMGUI: the project runs Active Input Handling = "Input System (New)" only,
    /// where IMGUI receiving touch on device is not something to bet an acceptance criterion on.
    /// uGUI rides the EventSystem + InputSystemUIInputModule path the on-screen sticks already prove
    /// works on iOS and WebGL (YT-98). Its canvas sits at sorting order 200, above the HUD's 100, so
    /// its raycasts beat the invisible OnScreenStick pads rather than being swallowed by them.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SettingsPanel : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (FindFirstObjectByType<SettingsPanel>() != null) return;
            new GameObject("SettingsPanel").AddComponent<SettingsPanel>();
        }

        // --- layout, in canvas reference units (1920x1080, match 0.5) ---
        //
        // Sized against the phone, not the monitor: the Craft Bible's non-negotiable is a 6-inch
        // screen. On an iPhone Plus in landscape (932x430pt) the scale factor is
        // sqrt(932/1920)*sqrt(430/1080) = 0.44, so one reference unit is 0.44pt. That makes the
        // smallest font below ~10.5pt (iOS caption is 11-13pt) and the gear a 42pt target.
        private const float RefW = 1920f;
        private const float RefH = 1080f;
        private const float Scale6Inch = 0.44f;   // used by the layout test

        // Grew by SaveBtnW + SaveBtnGap (YT-201) to make room for the Save settings button without
        // touching the other three footer buttons' proven widths. Grew again for the WV-234 tab
        // restructure (5 tabs, 66 knobs) — the widest tabs (ENEMIES 19, WEAPONS 16) now spread across
        // 4 columns, and each needs enough label width for names like "Surge elite chance" to render
        // on one line. NOTE: the real ceiling here isn't the 932pt phone width (huge slack, 572pt
        // used) — it's the play-mode test window itself (640x480, no CanvasScaler match to a phone),
        // which the CanvasScaler's geometric-mean scale shrinks to ~0.385x rather than the phone's
        // 0.44x; EverythingItDrawsIsOnScreen enforces this tighter bound.
        // Grown again for MV-257's Quit to menu button, same footer-append idiom as the Save button.
        private const float PanelW = 1024f + SaveBtnW + SaveBtnGap + QuitBtnW + QuitBtnGap;
        private const float SaveBtnW = 260f;
        private const float SaveBtnGap = 16f;
        private const float QuitBtnW = 220f;
        private const float QuitBtnGap = 16f;
        // Grew for the two durability sliders (YT-126), then again in YT-192 so the three-column
        // value dump has room below the footer without its box running past the panel's bottom
        // edge, then again at YT-210 to match DumpH's growth for the Gameplay tab's 18th knob
        // (Run length). Still inside the landscape-phone height (955 * 0.44 ≈ 420pt < 430), which
        // the layout test guards.
        private const float PanelH = 955f;
        private const float Pad = 20f;
        private const float ColGap = 20f;
        private const float RowH = 112f;
        private const float SliderH = 72f;
        private const float HandleW = 64f;
        private const float HeaderH = 56f;
        private const float ButtonH = 84f;
        // The copied-values dump is laid out in THREE columns (YT-126, widened from two in YT-192
        // once the Gameplay tab grew to 17 knobs) — a single 10+-line column would need a taller
        // DumpH than the phone-height ceiling has room for, so it's spread wider instead of taller.
        // Grew again at YT-210 for the Gameplay tab's 18th knob (Run length), which pushed the
        // header-plus-knobs line count in the tallest column from 6 to 7.
        private const float DumpH = 195f;

        private const int LabelFont = 30;
        private const int HeaderFont = 40;
        private const int DumpFont = 24;

        // Knob row label/value (YT-190). The label and value used to share one baseline with no
        // bound on the label's width, so on the 3-column GAMEPLAY/WEAPONS tabs a long label ran
        // straight under the value's raw number. Fixed by giving the value a constant-width zone
        // (wide enough for the on-row percent text at every knob's range) and letting the label
        // take the rest of the row, with a gap between so they can never touch even at the
        // narrowest (3-column) row width. KnobLabelFont is a notch down from LabelFont so the
        // longest names fit that zone without wrapping; it still clears the 10pt-on-a-6-inch-phone
        // floor (24 * 0.44 = 10.6pt), same as DumpFont.
        private const int KnobLabelFont = 24;
        private const float KnobValueW = 80f;
        // Trimmed from 8f (YT-192): the new four-column Gameplay tab (17 knobs, see cols below) has
        // less width per row than the three-column tabs, and "Robot move speed" needed those few
        // extra px of label zone to stay on one line. Still a real, visible gap between label and
        // value at every column count.
        private const float KnobGap = 2f;

        // Basement-biome dark panel + bright green accent, from mockups/13-settings.html.
        private static readonly Color PanelColor = new Color(0.055f, 0.075f, 0.062f, 0.96f);
        private static readonly Color Accent = new Color(0.298f, 0.851f, 0.392f);      // #4CD964
        private static readonly Color AccentDeep = new Color(0.165f, 0.616f, 0.204f);  // #2A9D34
        private static readonly Color TrackColor = new Color(1f, 1f, 1f, 0.14f);
        private static readonly Color TextColor = Color.white;
        private static readonly Color Scrim = new Color(0f, 0f, 0f, 0.55f);
        private static readonly Color QuitColor = new Color(0.85f, 0.20f, 0.20f);   // MV-257: destructive-red, matches WeaponsScreen's Quit button

        private Canvas _canvas;
        private RectTransform _safeRoot;
        private GameObject _panelRoot;
        private GameObject _scrim;
        private Button _quitButton;   // MV-960: hidden while opened over Home, which has no run to quit
        private Text _dumpTextL, _dumpTextM, _dumpTextR;   // three-column value dump (YT-126, YT-192)
        private bool _open;
        private bool _openedFromHome;

        // MV-960: Home's own canvas sorts at 220; this panel's normal in-HUD order is 200. Opened
        // from Home it must sort above 220 so its buttons win the raycast, then drop back to its
        // normal order on close so the in-game (HUD) gear is unaffected.
        private const int DefaultSortingOrder = 200;
        private const int AboveHomeSortingOrder = 230;

        private readonly List<Knob> _knobs = new List<Knob>();

        // SOUND tab (MV-1009): the Music switch and one switch per SfxCueLibrary.Cue, kept apart from
        // _knobs since they render as pills (BuildToggleRow), not sliders.
        private ToggleRow _musicToggleRow;
        private ToggleRow _ambienceToggleRow;   // MV-1467
        private ToggleRow _allSoundToggleRow;   // MV-1467
        private readonly List<ToggleRow> _cueToggleRows = new List<ToggleRow>();

        /// <summary>One tunable value: where its number comes from, where it goes, and what 100%
        /// means. <see cref="Apply"/> aside — most knobs read through <see cref="DevTuning"/> at the
        /// point of use and pick a new number up next frame; only the ones cached into an object at
        /// construction (camera offset, energy pool, health ceiling) have to be pushed.</summary>
        private sealed class Knob
        {
            public string Name;
            public string Unit;
            public float Min;
            public float Max;
            public float Default;
            public Func<float> Get;
            public Action<float> Set;
            public Slider Slider;
            public Text Value;
            public int Tab;   // see TabEnemies..TabSound below
        }

        /// <summary>One ON/OFF pill toggle: the SOUND tab's Music switch and its per-cue switches
        /// (MV-1009). Same "state lives behind Get/Set, the widget just reflects it" shape as
        /// <see cref="Knob"/>, but rendered as <see cref="BuildToggleRow"/>'s pill rather than a slider.</summary>
        private sealed class ToggleRow
        {
            public string Name;
            public Func<bool> Get;
            public Action<bool> Set;
            public Image Bg;
            public Text Label;
        }

        // Tabs (YT-138, restructured WV-234): the panel outgrew a flat GAMEPLAY/WEAPONS/BOSS split at
        // 41 knobs, and the recut spec (§9) adds 25 more. Restructured into the categories the spec
        // itself names — Enemies / Economy / Weapons / Arena / Combat feel — so every settings-panel
        // ticket from here on has an obvious tab to land its knob on. One container per tab; only the
        // active one is shown.
        private const int TabEnemies = 0;
        private const int TabEconomy = 1;
        private const int TabWeapons = 2;
        private const int TabArena = 3;
        private const int TabFeel = 4;
        private const int TabSound = 5;
        // MV-1344: the ORBITAL (test) robot's own tab — 11 sliders would swamp ENEMIES' column layout.
        private const int TabOrbital = 6;
        private static readonly string[] TabNames = { "ENEMIES", "ECONOMY", "WEAPONS", "ARENA", "FEEL", "SOUND", "ORBITAL" };
        private GameObject[] _pages;
        private Button[] _tabButtons;
        private int _tab;

        // Pause-on-open (WV-234, spec §8) — same capture/zero/restore idiom as WeaponsScreen.Open/Close.
        private float _prevTimeScale = 1f;

        // MV-940: the "Jump to area" knob's own last-set value — a one-shot trigger, not persisted game
        // state, so this just echoes back whatever was last dialled in (same idiom "Force field hold"
        // above uses for its own DevTuning-backed slider).
        private float _mv940JumpSliderValue;

        // Built once, a frame after the scene loads (the objects it reads defaults from wake in their
        // own Awake first). Always — there is no gate any more.
        private void Start() => Build();

        /// <summary>Test-only entry point (MV-1009): builds the panel's uGUI without waiting for
        /// <see cref="Start"/>, which EditMode never calls automatically. <see cref="Build"/> itself has
        /// no Play-mode dependency — it's plain GameObject/Component construction, the same kind of
        /// MonoBehaviour Awake/AddComponent path <c>ProcSfxTests</c> already exercises directly in
        /// EditMode for <see cref="MaxWorlds.Audio.SfxDirector"/>.</summary>
        public void BuildForTests() => Build();

        private void OnDestroy()
        {
            // Never leave the world frozen if we're torn down mid-open (a scene swap, a test) — same
            // safety net as WeaponsScreen.OnDestroy.
            if (_open)
            {
                Time.timeScale = _prevTimeScale;
                ModalFrameRateGate.Exit();
            }
            if (_canvas != null) Destroy(_canvas.gameObject);
        }

        // ------------------------------------------------------------------ build

        private void Build()
        {
            if (_canvas != null) return;
            EnsureEventSystem();

            var go = new GameObject("Settings Canvas", typeof(Canvas), typeof(CanvasScaler),
                                    typeof(GraphicRaycaster));
            go.transform.SetParent(transform, false);
            _canvas = go.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 200;   // above the HUD's 100, so the sticks can't eat our taps

            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(RefW, RefH);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            // Everything hangs off a safe-area root so the gear clears the notch on the exact device
            // the ticket is about.
            _safeRoot = NewRect("Safe Area", _canvas.transform, Vector2.zero, Vector2.one);
            Stretch(_safeRoot);
            _safeRoot.gameObject.AddComponent<SafeArea>();

            BuildKnobs();
            BuildScrim();
            BuildPanel();
            SetOpen(false);
        }

        /// <summary>The HUD builds one too, but the panel must work in a scene with no HUD (a test
        /// fixture, a stripped scene) or nothing would be clickable.</summary>
        private static void EnsureEventSystem()
        {
            if (FindFirstObjectByType<EventSystem>() != null) return;
            var es = new GameObject("EventSystem", typeof(EventSystem));
            es.AddComponent<InputSystemUIInputModule>();
        }

        /// <summary>
        /// Declare the seven knobs, capturing the authored value of each as its 100% reference.
        /// Defaults come from live objects where serialized (camera, player) and from tuning classes
        /// where const (robot, boss, blaster). If an object isn't in this scene the knob still works —
        /// the override lives in global <see cref="DevTuning"/> — it just falls back to the constant.
        /// </summary>
        private void BuildKnobs()
        {
            _knobs.Clear();

            var rig = FindFirstObjectByType<FixedAngleCameraRig>();
            var player = FindFirstObjectByType<PlayerController>();
            var health = FindFirstObjectByType<PlayerHealth>();

            float camDefault = rig != null ? rig.Distance : 25.1f / FixedAngleCameraRig.ZoomFactor;
            float pitchDefault = rig != null ? rig.Pitch : 72f;
            float playerDefault = player != null ? player.AuthoredMoveSpeed : 6f;
            float healthDefault = health != null ? health.AuthoredMax : 100f;
            float bossDefault = BossTuning.MoveSpeed;

            // ---- FEEL tab: camera + Max's own handling + the spray's cosmetic knockback. ----
            // ---- Relays group (MV-1508): City relay output, live. ----
            Add("Relay production rate (%)", "%", 25f, 150f, Replicator.DefaultCityRatePercent,
                () => Replicator.CityRate * 100f, v => DevTuning.RelayRatePercent = v, tab: TabArena);
            Add("Relay cycle (s)", "s", 0.5f, 10f, Replicator.CycleSeconds / (Replicator.DefaultCityRatePercent / 100f),
                () => Replicator.CityCycleSeconds, v => DevTuning.RelayCycleSeconds = v, tab: TabArena);
            Add("Twin no-relay (s)", "s", 0f, 20f, Replicator.DefaultCityTwinNoRelaySeconds,
                () => DevTuning.Or(DevTuning.TwinNoRelaySeconds, Replicator.DefaultCityTwinNoRelaySeconds),
                v => DevTuning.TwinNoRelaySeconds = v, tab: TabArena);
            Add("Repair bay recharge (s)", "s", 10f, 300f, RepairBay.DefaultRechargeSeconds,   // MV-1507
                () => RepairBay.RechargeSeconds, v => DevTuning.RepairBayRecharge = v, tab: TabArena);
            Add("Camera zoom", "m", FixedAngleCameraRig.MinDistance, FixedAngleCameraRig.MaxDistance,
                camDefault,
                () => DevTuning.Or(DevTuning.CameraDistance, camDefault),
                v =>
                {
                    DevTuning.CameraDistance = v;
                    var r = FindFirstObjectByType<FixedAngleCameraRig>();
                    if (r != null) r.SetDistance(v);
                }, tab: TabFeel);

            // MV-1566: per-world zoom multiplier, overriding the CURRENT world's catalog value live.
            float worldZoomDefault = rig != null ? rig.WorldScale : 1f;
            Add("World zoom", "x", 0.90f, 1.30f, worldZoomDefault,
                () => DevTuning.Or(DevTuning.WorldZoomScale, worldZoomDefault),
                v =>
                {
                    DevTuning.WorldZoomScale = v;
                    var r = FindFirstObjectByType<FixedAngleCameraRig>();
                    if (r != null) r.SetWorldScale(v);
                }, tab: TabFeel);

            // MV-450: dev-only pitch knob, deliberately NOT built for a normal player session — the
            // shipped 72° is a craft-bible constant, not a feel slider like the ones around it, so the
            // gate matches DevModeController's live [;/'] keys rather than this panel's usual
            // always-compiled-in rule (see ShouldShowPitchKnob for why that's still YT-120-safe).
            if (ShouldShowPitchKnob())
            {
                Add("Camera pitch", "deg", FixedAngleCameraRig.MinPitch, FixedAngleCameraRig.MaxPitch,
                    pitchDefault,
                    () => DevTuning.Or(DevTuning.CameraPitch, pitchDefault),
                    v =>
                    {
                        DevTuning.CameraPitch = v;
                        var r = FindFirstObjectByType<FixedAngleCameraRig>();
                        if (r != null) r.SetPitch(v);
                    }, tab: TabFeel);
            }

            Add("Max move speed", "m/s", 1f, 15f, playerDefault,
                () => DevTuning.Or(DevTuning.PlayerMoveSpeed, playerDefault),
                v => DevTuning.PlayerMoveSpeed = v, tab: TabFeel);

            Add("Max max-life", "hp", 25f, 1500f, healthDefault,   // MV-658: widened for headroom above the new 500 hp default
                () => DevTuning.Or(DevTuning.PlayerMaxHealth, healthDefault),
                v =>
                {
                    DevTuning.PlayerMaxHealth = v;
                    var h = FindFirstObjectByType<PlayerHealth>();
                    if (h != null) h.RefreshMax();
                }, tab: TabFeel);

            // Spray knockback recut (WV-225): near-zero cosmetic stagger, not the old launch. Spec §9
            // names this under Combat feel explicitly.
            Add("Spray knockback", "m/s", 0f, 5f, WaterBlaster.DefaultSprayKnockback,
                () => DevTuning.Or(DevTuning.SprayKnockback, WaterBlaster.DefaultSprayKnockback),
                v => DevTuning.SprayKnockback = v, tab: TabFeel);

            // MV-428 Change 1: Bruiser/Heavy/Brute no longer lunge — this is the per-robot cooldown
            // between their contact-damage ticks while standing in touch range.
            Add("Contact cooldown", "s", 0.2f, 3f, RobotCompositionTuning.DefaultContactCooldown,
                () => DevTuning.Or(DevTuning.ContactDamageCooldown, RobotCompositionTuning.DefaultContactCooldown),
                v => DevTuning.ContactDamageCooldown = v, tab: TabFeel);

            // MV-1543: Max's damage intake cap and LAST STAND window.
            Add("Damage cap", "%/s", 2f, 50f, PlayerTuning.DefaultCapPercentPerSecond,
                () => DevTuning.Or(DevTuning.DamageCapPercentPerSecond, PlayerTuning.DefaultCapPercentPerSecond),
                v => DevTuning.DamageCapPercentPerSecond = v, tab: TabFeel);
            Add("Sludge damage", "%/s", 0.5f, 15f, MaxWorlds.Arena.MapSludgeDamage.DefaultPercentOfMaxPerSecond,
                () => MaxWorlds.Arena.MapSludgeDamage.PercentOfMaxPerSecond,
                v => DevTuning.SludgePercentOfMaxPerSecond = v, tab: TabFeel);
            // MV-1563: Max shoving a robot he walks into.
            Add("Robot push speed", "m/s", 0.1f, 2f, PlayerTuning.DefaultRobotPushSpeed,
                () => DevTuning.Or(DevTuning.RobotPushSpeed, PlayerTuning.DefaultRobotPushSpeed),
                v => DevTuning.RobotPushSpeed = v, tab: TabFeel);
            Add("Robot push cost", "%/s", 0f, 15f, PlayerTuning.DefaultRobotPushDamagePercentPerSecond,
                () => DevTuning.Or(DevTuning.RobotPushDamagePercentPerSecond, PlayerTuning.DefaultRobotPushDamagePercentPerSecond),
                v => DevTuning.RobotPushDamagePercentPerSecond = v, tab: TabFeel);
            Add("Last stand threshold", "x", 0.1f, 0.6f, PlayerTuning.DefaultLastStandThreshold,
                () => DevTuning.Or(DevTuning.LastStandThreshold, PlayerTuning.DefaultLastStandThreshold),
                v => DevTuning.LastStandThreshold = v, tab: TabFeel);
            Add("Last stand damage", "x", 0.1f, 1f, PlayerTuning.DefaultLastStandDamageMultiplier,
                () => DevTuning.Or(DevTuning.LastStandDamageMultiplier, PlayerTuning.DefaultLastStandDamageMultiplier),
                v => DevTuning.LastStandDamageMultiplier = v, tab: TabFeel);
            Add("Last stand time", "s", 0.5f, 4f, PlayerTuning.DefaultLastStandSeconds,
                () => DevTuning.Or(DevTuning.LastStandSeconds, PlayerTuning.DefaultLastStandSeconds),
                v => DevTuning.LastStandSeconds = v, tab: TabFeel);
            Add("Last stand re-arm", "x", 0.3f, 1f, PlayerTuning.DefaultLastStandRearm,
                () => DevTuning.Or(DevTuning.LastStandRearm, PlayerTuning.DefaultLastStandRearm),
                v => DevTuning.LastStandRearm = v, tab: TabFeel);

            // Force Field shimmer (MV-455) — mirrors ForceFieldShield.shader's Properties block
            // 1:1 (see that shader's file header for the maths each one feeds), so Lee dials the
            // provisional defaults by eye rather than this ticket guessing them. Every setter
            // pushes straight onto any bubble that's already up, so a slider moved mid-tune is
            // visible immediately rather than only on the next activation.
            //
            // MV-990 removed the hex-panel lattice this shader used to draw (and, with it, the
            // panel scale/seam width/seam boost/pulse speed/pulse strength knobs that tuned it) —
            // it obscured the shimmer band's rising-pulse cue, which is what Lee actually wants.
            Add("Shield rim power", "x", 0.5f, 8f, 8f,   // MV-658: baked from Lee's 2026-09-02 tuning pass (was 2.4)
                () => DevTuning.Or(DevTuning.ForceFieldRimPower, 8f),
                v => { DevTuning.ForceFieldRimPower = v; RefreshForceFieldShimmer(); }, tab: TabFeel);

            // SG1: 0% (slider minimum) -> PosToValue(0, 6, 2.6, 0) = 0.
            Add("Shield rim strength", "x", 0f, 6f, 0f,
                () => DevTuning.Or(DevTuning.ForceFieldRimStrength, 0f),
                v => { DevTuning.ForceFieldRimStrength = v; RefreshForceFieldShimmer(); }, tab: TabFeel);

            // MV-583 change 4: shimmer speed now scales with Force Field's level instead of reading
            // this fixed default (see AbilityTuning.ForceFieldShimmerBandSpeed /
            // ForceFieldBubble.ApplyShimmerOverrides) — SG1's 0.35 becomes the level-1 baseline, so
            // the knob itself (a manual override, same as every other slider here) is left unchanged.
            Add("Shimmer speed", "x", 0f, 2f, 0.35f,
                () => DevTuning.Or(DevTuning.ForceFieldShimmerBandSpeed, 0.35f),
                v => { DevTuning.ForceFieldShimmerBandSpeed = v; RefreshForceFieldShimmer(); }, tab: TabFeel);

            // SG1: 27% -> PosToValue(0.02, 1, 0.18, 0.27) = Lerp(0.02, 0.18, 0.27) = 0.0632.
            Add("Shimmer width", "x", 0.02f, 1f, 0.0632f,
                () => DevTuning.Or(DevTuning.ForceFieldShimmerBandWidth, 0.0632f),
                v => { DevTuning.ForceFieldShimmerBandWidth = v; RefreshForceFieldShimmer(); }, tab: TabFeel);

            // SG1: 50% (half the old default) -> PosToValue(0, 1, 0.35, 0.5) = Lerp(0, 0.35, 0.5) = 0.175.
            Add("Shield alpha ceiling", "x", 0f, 1f, 0.175f,
                () => DevTuning.Or(DevTuning.ForceFieldAlphaCeiling, 0.175f),
                v => { DevTuning.ForceFieldAlphaCeiling = v; RefreshForceFieldShimmer(); }, tab: TabFeel);

            // The tuning affordance itself: force the bubble up (bypassing acquisition/cooldown/
            // cost) and keep it up by refilling instead of popping, so the sliders above have
            // something to preview without needing an actual run.
            Add("Force field hold", "on/off", 0f, 1f, 0f,
                () => DevTuning.Or(DevTuning.ForceFieldHoldUp, 0f),
                v =>
                {
                    DevTuning.ForceFieldHoldUp = v;
                    if (v >= 0.5f)
                    {
                        var abilities = FindFirstObjectByType<PlayerAbilities>();
                        if (abilities != null) abilities.ForceActivateForceFieldForTuning();
                    }
                }, tab: TabFeel);

            // MV-931/MV-933: the performance-stats overlay switch — same slider-as-discrete-toggle
            // idiom as "Force field hold" above (Default==Min==0), but wired straight to
            // PerfOverlaySettings.CurrentMode rather than through DevTuning: this one persists on
            // every flip immediately (see that class), not gated behind "Save settings" like every
            // other knob here — a display setting has no "try before you commit" reason to withhold
            // that. It also has to agree with Bootstrap's F1 / top-strip toggle, which reads and
            // writes the exact same property. MV-933 widened this from a two-state ON/OFF to three
            // (Off/FPS only/Full) — the slider now spans [0,2] and its Set rounds to the nearest
            // whole mode, same discrete-stop idiom this knob already used for its two states.
            Add("Performance stats", "off/fps/full", 0f, 2f, 0f,
                () => (float)(int)PerfOverlaySettings.CurrentMode,
                v => PerfOverlaySettings.CurrentMode = (PerfOverlaySettings.Mode)Mathf.Clamp(Mathf.RoundToInt(v), 0, 2),
                tab: TabFeel);

            // MV-940: reproduces the World 2 upper-walkway fps collapse (a13 Up -> a12 Up) in seconds —
            // dev builds and TestFlight only (this project has no App Store channel to gate against yet,
            // so it's always available here, same as the switch above). Same "trigger via slider, getter
            // just echoes the last value" idiom as "Force field hold" above: N = jump to area N's floor,
            // -N = jump to area N's deck overlay ("N Up"), 0 = no-op. Fires every time the slider is set
            // to a nonzero value, even the same one twice, so re-jumping to reset the standing population
            // needs no separate control.
            Add("Jump to area", "N=floor, -N=N Up, 0=off", -40f, 40f, 0f,
                () => _mv940JumpSliderValue,
                v =>
                {
                    _mv940JumpSliderValue = v;
                    int iv = Mathf.RoundToInt(v);
                    if (iv == 0) return;
                    string spec = iv > 0 ? $"a{iv}" : $"a{-iv}up";
                    MaxWorlds.Dev.DevModeController.TryJumpToArea(spec);
                }, tab: TabFeel);

            // MV-940: mirrors the WebGL ?perf=1 URL param — the only way to turn the MVPERF console log
            // on where there is no URL bar (iOS).
            Add("Perf log", "off/on", 0f, 1f, 0f,
                () => MaxWorlds.Dev.DevModeController.PerfLogEnabled ? 1f : 0f,
                v => MaxWorlds.Dev.DevModeController.PerfLogEnabled = v >= 0.5f,
                tab: TabFeel);

            // ---- ARENA tab: the run's structure — Invasion Level pacing, the shed/factory it fights
            // through, the gated-area knobs (WV-234, spec §1/§9), and the World & Difficulty
            // Framework's own dials (below). ----
            float factoryHpDefault = FactoryDefault();

            Add("Factory health", "hp", 50f, 1500f, factoryHpDefault,
                () => DevTuning.Or(DevTuning.FactoryHealth, factoryHpDefault),
                v =>
                {
                    DevTuning.FactoryHealth = v;
                    foreach (MowerHutch h in FactoryCensus.All) if (h != null) h.RefreshMax();
                }, tab: TabArena);

            // Invasion Level / escalation (YT-181): the DifficultyDirector reads every one of these
            // live, so a moved slider retimes the escalation mid-run — no push needed.
            Add("Escalation start", "lvl", 0f, 5f, DifficultyDirector.AuthoredStart,
                () => DevTuning.Or(DevTuning.EscalationStart, DifficultyDirector.AuthoredStart),
                v => DevTuning.EscalationStart = v, tab: TabArena);

            Add("Escalation rate", "lvl/s", 0f, 0.5f, DifficultyDirector.AuthoredRatePerSecond,
                () => DevTuning.Or(DevTuning.EscalationRate, DifficultyDirector.DerivedRatePerSecond),
                v => DevTuning.EscalationRate = v, tab: TabArena);

            // YT-210: the run is now a bounded ~6-minute clock. Run length is the authored knob;
            // the rate above derives from it unless explicitly pinned.
            //
            // MV-525: the [min,max] used to be flat magic numbers (30/900) that MV-513's re-pace to
            // 2750f silently outran — the authored default sat above the slider's own ceiling. Deriving
            // both bounds as a fraction/multiple of the authored value instead means ANY future re-pace
            // of AuthoredRunLengthSeconds keeps its default inside its own range for free, rather than
            // relying on someone remembering to also touch this line.
            float runLengthMin = DifficultyDirector.AuthoredRunLengthSeconds * 0.1f;
            float runLengthMax = DifficultyDirector.AuthoredRunLengthSeconds * 2f;
            Add("Run length", "s", runLengthMin, runLengthMax, DifficultyDirector.AuthoredRunLengthSeconds,
                () => DevTuning.Or(DevTuning.RunLengthSeconds, DifficultyDirector.AuthoredRunLengthSeconds),
                v => DevTuning.RunLengthSeconds = v, tab: TabArena);

            // MV-525: same fix as Run length above — AuthoredPerShedBump derives from
            // AuthoredRunLengthSeconds (see DifficultyDirector), so its slider ceiling must derive from
            // IT rather than a flat 300f that the same re-pace outran (1571.43s against a 300s cap).
            float shedSkipMax = DifficultyDirector.AuthoredPerShedBump * 2f;
            Add("Shed clock skip", "s", 0f, shedSkipMax, DifficultyDirector.AuthoredPerShedBump,
                () => DevTuning.Or(DevTuning.EscalationPerShedBump, DifficultyDirector.AuthoredPerShedBump),
                v => DevTuning.EscalationPerShedBump = v, tab: TabArena);

            Add("Escalation max", "lvl", 1f, 30f, DifficultyDirector.AuthoredMax,
                () => DevTuning.Or(DevTuning.EscalationMax, DifficultyDirector.AuthoredMax),
                v => DevTuning.EscalationMax = v, tab: TabArena);

            Add("Gate break secs", "s", 1f, 20f, ArenaTuning.DefaultGateBreakSeconds,
                () => DevTuning.Or(DevTuning.GateBreakSeconds, ArenaTuning.DefaultGateBreakSeconds),
                v => DevTuning.GateBreakSeconds = v, tab: TabArena);

            Add("Gate needs clear", "on/off", 0f, 1f, ArenaTuning.DefaultGateRequiresClear,
                () => DevTuning.Or(DevTuning.GateRequiresClear, ArenaTuning.DefaultGateRequiresClear),
                v => DevTuning.GateRequiresClear = v, tab: TabArena);

            // World & Difficulty Framework dials (MV-269/270, Confluence MVW 34439170 §8) — the
            // level-config's own high-leverage levers. These drive WorldConfig.SolveComposition for
            // real (every area's enemy budget/toughness split), in place of the gated-arena/robot-
            // accumulation knobs below that predated the framework and were never actually consumed —
            // the live game always runs with a loaded WorldConfig, so that fallback path never ran.
            var worldCfg = FindFirstObjectByType<AreaAccumulationDirector>()?.ActiveWorldConfig;
            WorldToughnessCurve toughness = worldCfg?.dials?.toughnessCurve;
            float baseThreatDefault = worldCfg?.dials != null ? worldCfg.dials.baseThreat : 14f;
            float threatGrowthDefault = worldCfg?.dials != null ? worldCfg.dials.threatGrowth : 0.1f;
            float heavyFromAreaDefault = toughness != null ? toughness.heavyFromArea : 5f;
            float bruteFromAreaDefault = toughness != null ? toughness.bruteFromArea : 8f;
            float tankShareEndDefault = toughness != null ? toughness.tankShareEnd : 0.70f;

            Add("Base threat", "pwr", 1f, 60f, baseThreatDefault,
                () => DevTuning.Or(DevTuning.WorldBaseThreat, baseThreatDefault),
                v => DevTuning.WorldBaseThreat = v, tab: TabArena);

            Add("Threat growth", "x/area", 0f, 0.5f, threatGrowthDefault,
                () => DevTuning.Or(DevTuning.WorldThreatGrowth, threatGrowthDefault),
                v => DevTuning.WorldThreatGrowth = v, tab: TabArena);

            float threatRampEndDefault = worldCfg?.dials != null ? worldCfg.dials.threatRampEnd : 1.5f;
            Add("Threat ramp end", "x", 1f, 3f, threatRampEndDefault,
                () => DevTuning.Or(DevTuning.ThreatRampEnd, threatRampEndDefault),
                v => DevTuning.ThreatRampEnd = v, tab: TabArena);
            float threatDamageRampEndDefault = worldCfg?.dials != null ? worldCfg.dials.threatDamageRampEnd : 1f;
            Add("Threat damage ramp end", "x", 1f, 3f, threatDamageRampEndDefault,
                () => DevTuning.Or(DevTuning.ThreatDamageRampEnd, threatDamageRampEndDefault),
                v => DevTuning.ThreatDamageRampEnd = v, tab: TabArena);

            Add("Heavy from area", "area", 1f, 10f, heavyFromAreaDefault,
                () => DevTuning.Or(DevTuning.WorldHeavyFromArea, heavyFromAreaDefault),
                v => DevTuning.WorldHeavyFromArea = v, tab: TabArena);

            Add("Brute from area", "area", 1f, 10f, bruteFromAreaDefault,
                () => DevTuning.Or(DevTuning.WorldBruteFromArea, bruteFromAreaDefault),
                v => DevTuning.WorldBruteFromArea = v, tab: TabArena);

            Add("Tank share end", "x", 0f, 1f, tankShareEndDefault,
                () => DevTuning.Or(DevTuning.WorldTankShareEnd, tankShareEndDefault),
                v => DevTuning.WorldTankShareEnd = v, tab: TabArena);

            // Boss brood-volley tuning (YT-157) — the boss fight is the run's climax, grouped here
            // with the rest of the run's structure rather than on ENEMIES, which keeps ENEMIES at 4
            // columns instead of 5 (label-width budget, see PanelW's comment).
            Add("Add volley interval", "s", 2f, 20f, BossTuning.VolleyInterval,
                () => DevTuning.Or(DevTuning.BossVolleyInterval, BossTuning.VolleyInterval),
                v => DevTuning.BossVolleyInterval = v, tab: TabArena);

            Add("Adds per volley", "bots", 1f, 8f, BossTuning.RobotsPerVolley,
                () => DevTuning.Or(DevTuning.BossAddsPerVolley, BossTuning.RobotsPerVolley),
                v => DevTuning.BossAddsPerVolley = v, tab: TabArena);

            Add("Max adds alive", "bots", 1f, 20f, BossTuning.MaxConcurrentAdds,
                () => DevTuning.Or(DevTuning.BossMaxAdds, BossTuning.MaxConcurrentAdds),
                v => DevTuning.BossMaxAdds = v, tab: TabArena);

            Add("Volley windup", "s", 0.3f, 3f, BossTuning.VolleyWindup,
                () => DevTuning.Or(DevTuning.BossVolleyWindup, BossTuning.VolleyWindup),
                v => DevTuning.BossVolleyWindup = v, tab: TabArena);

            // ---- ENEMIES tab: robots and the boss (an enemy). ----
            Add("Robot move speed", "x", 0.5f, 2f, 1f,   // MV-1475: a multiplier on every kind's own speed
                () => DevTuning.Or(DevTuning.RobotMoveSpeedMultiplier, 1f),
                v => DevTuning.RobotMoveSpeedMultiplier = v, tab: TabEnemies);

            Add("Robot health", "x", 0.5f, 3f, EnemySpawner.DefaultRobotHealthMultiplier,
                () => DevTuning.Or(DevTuning.RobotHealthMultiplier, EnemySpawner.DefaultRobotHealthMultiplier),
                v => DevTuning.RobotHealthMultiplier = v, tab: TabEnemies);

            // MV-321: how far apart a chasing pack keeps itself — see EnemySeparation for the maths.
            Add("Robot min spacing", "m", 0f, 4f, EnemySeparation.DefaultMinDistance,
                () => DevTuning.Or(DevTuning.RobotMinSeparation, EnemySeparation.DefaultMinDistance),
                v => DevTuning.RobotMinSeparation = v, tab: TabEnemies);

            // Swarm pacing (YT-194): a couple of robots at run start (not a swarm), an intuitive
            // production unit, and a real toughness knob. Both read live off the factory.
            float startingRobotsDefault = StartingRobotsDefault();
            float productionDefault = ProductionPerMinuteDefault();

            Add("Starting robots", "bots", 0f, 10f, startingRobotsDefault,
                () => DevTuning.Or(DevTuning.StartingRobots, startingRobotsDefault),
                v => DevTuning.StartingRobots = v, tab: TabEnemies);

            Add("Production/min", "bots/m", 5f, 360f, productionDefault,   // MV-658: widened for headroom above the new 120 bots/min default
                () => DevTuning.Or(DevTuning.RobotProductionPerMinute, productionDefault),
                v => DevTuning.RobotProductionPerMinute = v, tab: TabEnemies);

            // Spawn cadence (YT-170). Reads live: EnemySpawner pulls CurrentInterval fresh on every
            // check, so the slider retimes every factory's emergence with no push needed.
            Add("Spawn interval", "s", 0.3f, 4f, SpawnIntervalDefault(),
                () => DevTuning.Or(DevTuning.SpawnInterval, SpawnIntervalDefault()),
                v => DevTuning.SpawnInterval = v, tab: TabEnemies);

            // Death-throes surge (YT-182): the wreck's last wave on shed destruction.
            Add("Surge burst", "bots", 0f, 10f, EnemySpawner.DeathSurgeBurstMax,
                () => DevTuning.Or(DevTuning.DeathSurgeBurstSize, EnemySpawner.DeathSurgeBurstMax),
                v => DevTuning.DeathSurgeBurstSize = v, tab: TabEnemies);

            Add("Surge elite chance", "x", 0f, 1f, EnemySpawner.DeathSurgeEliteChanceMax,
                () => DevTuning.Or(DevTuning.DeathSurgeEliteChance, EnemySpawner.DeathSurgeEliteChanceMax),
                v => DevTuning.DeathSurgeEliteChance = v, tab: TabEnemies);

            // Boss — the field's toughest enemy, its own tuning grouped here with the rest.
            float bossHpDefault = BossTuning.Health;

            Add("Boss move speed", "m/s", 0.5f, 12f, bossDefault,
                () => DevTuning.Or(DevTuning.BossMoveSpeed, bossDefault),
                v => DevTuning.BossMoveSpeed = v, tab: TabEnemies);

            Add("Boss health", "hp", 500f, 8000f, bossHpDefault,
                () => DevTuning.Or(DevTuning.BossHealth, bossHpDefault),
                v =>
                {
                    DevTuning.BossHealth = v;
                    var b = FindFirstObjectByType<BigBermudaBoss>();
                    if (b != null) b.RefreshMax();
                }, tab: TabEnemies);

            // Concurrent-robot cap — still real and always consumed (Configure()), unlike the rest of
            // the old robot-accumulation scheme (WV-234, spec §1-2/§9) that lived here: that scheme's
            // composition knobs are retired, superseded for real by the World & Difficulty dials on
            // the ARENA tab (Base threat/Threat growth/Heavy from area/Brute from area/Tank share end)
            // — the live game always runs with a loaded WorldConfig, so the old knobs' code path
            // (AreaAccumulationDirector.FillArea's pre-WorldConfig fallback) never actually ran.
            Add("Max active robots", "bots", 4f, 40f, RobotCompositionTuning.DefaultMaxActiveRobots,
                () => DevTuning.Or(DevTuning.MaxActiveRobots, RobotCompositionTuning.DefaultMaxActiveRobots),
                v => DevTuning.MaxActiveRobots = v, tab: TabEnemies);

            // MV-612: the FIELD-WIDE ceiling — every shed AND every area's ambient/garrison population
            // shares this one budget, unlike "Max active robots" above (a PER-AREA cap).
            Add("Global robot budget", "bots", 8f, 60f, RobotCompositionTuning.DefaultGlobalRobotBudget,
                () => DevTuning.Or(DevTuning.GlobalRobotBudget, RobotCompositionTuning.DefaultGlobalRobotBudget),
                v => DevTuning.GlobalRobotBudget = v, tab: TabEnemies);

            // MV-428 Change 2: how many Rusher/Blinker-kind robots may be mid-Telegraph or mid-Lunge
            // at once — the readability fix's attack-token cap.
            Add("Lunge token cap", "bots", 0f, 8f, RobotCompositionTuning.DefaultLungeTokenCap,
                () => DevTuning.Or(DevTuning.LungeTokenCap, RobotCompositionTuning.DefaultLungeTokenCap),
                v => DevTuning.LungeTokenCap = v, tab: TabEnemies);

            Add("Teleport Lose-Lock", "s", 0f, 3f, TeleportLoseLock.DefaultSeconds,   // MV-1503
                () => TeleportLoseLock.Seconds, v => DevTuning.TeleportLoseLockSeconds = v, tab: TabEnemies);

            // ---- ORBITAL (test) tab (MV-1344): every number of the new light-missile robot, live —
            // OrbitalTuning reads each through DevTuning on every tick, so a moved slider changes the
            // missiles already in flight and every ORBITAL on the field at once. Included in "Copy
            // current values" (per tab, like every knob) and in "Save settings" (DevTuning.Persisted).
            Add("ORBITAL missile speed", "m/s", 3f, 12f, OrbitalTuning.DefaultMissileSpeed,
                () => OrbitalTuning.MissileSpeed, v => DevTuning.OrbitalMissileSpeed = v, tab: TabOrbital);
            Add("ORBITAL turn at launch", "deg/s", 10f, 120f, OrbitalTuning.DefaultTurnAtLaunch,
                () => OrbitalTuning.TurnAtLaunch, v => DevTuning.OrbitalTurnAtLaunch = v, tab: TabOrbital);
            Add("ORBITAL turn growth", "deg/s per s", 0f, 30f, OrbitalTuning.DefaultTurnGrowth,
                () => OrbitalTuning.TurnGrowth, v => DevTuning.OrbitalTurnGrowth = v, tab: TabOrbital);
            Add("ORBITAL missile life", "s", 2f, 10f, OrbitalTuning.DefaultLife,
                () => OrbitalTuning.Life, v => DevTuning.OrbitalLife = v, tab: TabOrbital);
            Add("ORBITAL fire interval", "s", 0.4f, 3f, OrbitalTuning.DefaultFireInterval,
                () => OrbitalTuning.FireInterval, v => DevTuning.OrbitalFireInterval = v, tab: TabOrbital);
            Add("ORBITAL max in flight", "missiles", 1f, 8f, OrbitalTuning.DefaultMaxInFlight,
                () => OrbitalTuning.MaxInFlight, v => DevTuning.OrbitalMaxInFlight = v, tab: TabOrbital);
            Add("ORBITAL outer launch angle", "deg", 0f, 180f, OrbitalTuning.DefaultOuterAngle,
                () => OrbitalTuning.OuterAngle, v => DevTuning.OrbitalOuterAngle = v, tab: TabOrbital);
            Add("ORBITAL inner launch angle", "deg", 0f, 180f, OrbitalTuning.DefaultInnerAngle,
                () => OrbitalTuning.InnerAngle, v => DevTuning.OrbitalInnerAngle = v, tab: TabOrbital);
            Add("ORBITAL missile damage", "hp", 0f, 30f, OrbitalTuning.DefaultDamage,
                () => OrbitalTuning.Damage, v => DevTuning.OrbitalDamage = v, tab: TabOrbital);
            Add("ORBITAL hit on Max", "% of max health", 0f, 20f, OrbitalTuning.DefaultHitPercent,
                () => OrbitalTuning.HitPercent, v => DevTuning.OrbitalHitPercent = v, tab: TabOrbital);
            Add("Orbital push (x shield radius)", "x radius", 0f, 2f, OrbitalTuning.DefaultPushRadii,
                () => OrbitalTuning.PushRadii, v => DevTuning.OrbitalPushRadii = v, tab: TabOrbital);
            Add("ORBITAL trail length", "s", 0f, 2f, OrbitalTuning.DefaultTrailSeconds,
                () => OrbitalTuning.TrailSeconds, v => DevTuning.OrbitalTrailSeconds = v, tab: TabOrbital);
            Add("ORBITAL robot HP", "hp", 10f, 200f, OrbitalTuning.DefaultRobotHp,
                () => OrbitalTuning.RobotHp, v => DevTuning.OrbitalRobotHp = v, tab: TabOrbital);

            // ---- ECONOMY tab: cells are a vestigial display-only counter since MV-290 (nothing
            // spends them any more) — only their drop pacing/cap remain tunable — plus parts and
            // Hydro's burst timing. ----
            Add("Part capacity", "parts", 5f, 60f, PickupWallet.DefaultCapacity,
                () => DevTuning.Or(DevTuning.PowerCellCapacity, PickupWallet.BaseCapacity),
                v => DevTuning.PowerCellCapacity = v, tab: TabEconomy);

            // Small robots drop nothing at all (WV-226) — only large kills carry loot, paced by
            // this knob. Parts no longer have a pacing knob (MV-459): MV-401 replaced the periodic
            // per-kill-count part drop with DeathRunState.TryGrantAreaPart (one part per area, from
            // the last Bruiser, once ever), so a "parts per kill" rate has nothing left to drive.
            Add("Parts/large kill", "parts", 0f, 5f, CellEconomyTuning.DefaultCellsPerLargeKill,
                () => DevTuning.Or(DevTuning.CellsPerLargeKill, CellEconomyTuning.DefaultCellsPerLargeKill),
                v => DevTuning.CellsPerLargeKill = v, tab: TabEconomy);

            // MV-672: Power Cells (the new secondary currency) drop at this fraction of the Parts
            // pickup rate — a running fractional accumulator in PickupDirector, not a per-kill
            // round-off, so a moved slider still lands on the right long-run average.
            Add("Ammo drop ratio", "x", 0f, 1f, CellEconomyTuning.DefaultPowerCellDropRatio,
                () => DevTuning.Or(DevTuning.PowerCellDropRatio, CellEconomyTuning.DefaultPowerCellDropRatio),
                v => DevTuning.PowerCellDropRatio = v, tab: TabEconomy);

            // MV-1029: World 3's per-area Parts budget alone scales by this — World 1/2 never read it
            // (CellEconomyTuning.WorldPartsMultiplier). Lee's own on-device tuning knob for the raise.
            Add("W3 parts x", "x", 1f, 3f, CellEconomyTuning.DefaultReefPartsMultiplier,
                () => DevTuning.Or(DevTuning.ReefPartsMultiplier, CellEconomyTuning.DefaultReefPartsMultiplier),
                v => DevTuning.ReefPartsMultiplier = v, tab: TabEconomy);

            Add("Hydro burst", "s", 2f, 30f, HydroBurst.AuthoredSeconds,
                () => DevTuning.Or(DevTuning.HydroBurstSeconds, HydroBurst.AuthoredSeconds),
                v => DevTuning.HydroBurstSeconds = v, tab: TabEconomy);

            Add("Hydro cooldown", "s", 5f, 90f, HydroBurst.AuthoredCooldown,
                () => DevTuning.Or(DevTuning.HydroBurstCooldown, HydroBurst.AuthoredCooldown),
                v => DevTuning.HydroBurstCooldown = v, tab: TabEconomy);

            // ---- WEAPONS tab: the primary's upgrade-part magnitudes (YT-138/164) plus every
            // acquired-ability magnitude (WV-230/231 — several of these DevTuning fields already
            // existed but had no slider to reach them until now). ----
            Add("Nozzle narrowing", "x", 0.3f, 1f, UpgradeCatalog.NozzleConeMultiplier,
                () => DevTuning.Or(DevTuning.NozzleConeMultiplier, UpgradeCatalog.NozzleConeMultiplier),
                v => { DevTuning.NozzleConeMultiplier = v; RefreshUpgrades(); }, tab: TabWeapons);

            Add("Power reach", "m", 0f, 8f, UpgradeCatalog.PowerRangeBonus,
                () => DevTuning.Or(DevTuning.PowerNozzleRange, UpgradeCatalog.PowerRangeBonus),
                v => { DevTuning.PowerNozzleRange = v; RefreshUpgrades(); }, tab: TabWeapons);

            Add("Extender reach", "m", 0f, 8f, UpgradeCatalog.RangeExtenderBonus,
                () => DevTuning.Or(DevTuning.RangeExtenderBonus, UpgradeCatalog.RangeExtenderBonus),
                v => { DevTuning.RangeExtenderBonus = v; RefreshUpgrades(); }, tab: TabWeapons);

            Add("Wide-bore widen", "x", 1f, 5f, UpgradeCatalog.WideBoreConeMultiplier,
                () => DevTuning.Or(DevTuning.WideBoreConeMultiplier, UpgradeCatalog.WideBoreConeMultiplier),
                v => { DevTuning.WideBoreConeMultiplier = v; RefreshUpgrades(); }, tab: TabWeapons);

            Add("Harness capacity", "wtr", 0f, 150f, UpgradeCatalog.HarnessCapacityBonus,
                () => DevTuning.Or(DevTuning.HarnessCapacity, UpgradeCatalog.HarnessCapacityBonus),
                v => { DevTuning.HarnessCapacity = v; RefreshUpgrades(); }, tab: TabWeapons);

            // Primary depletion rate (MV-319): the base drain the Capacity RCDA track
            // (WeaponTrackKind.Capacity) scales down from. Read live by WaterBlaster.EnergyPerTick.
            // MV-597: labelled "Tank drain rate", not "Depletion rate" — this tunes the tank's BASE
            // drain (BlasterTuning.EnergyPerSecond), not the Capacity track's own per-level curve, and
            // the old label collided with FLOW's retired internal name (WeaponTrackKind.DepletionRate).
            Add("Tank drain rate", "wtr/s", 2f, 30f, BlasterTuning.EnergyPerSecond,
                () => DevTuning.Or(DevTuning.PrimaryDepletionRate, BlasterTuning.EnergyPerSecond),
                v => DevTuning.PrimaryDepletionRate = v, tab: TabWeapons);

            Add("Engine boost", "x", 1f, 2.5f, UpgradeCatalog.AccelSpeedMultiplier,
                () => DevTuning.Or(DevTuning.AccelSpeed, UpgradeCatalog.AccelSpeedMultiplier),
                v => DevTuning.AccelSpeed = v, tab: TabWeapons);

            Add("Bomb cooldown", "s", 0.5f, 15f, WeaponCatalog.DefaultWaterBalloonCooldownSeconds,
                () => DevTuning.Or(DevTuning.WaterBalloonCooldownSeconds, WeaponCatalog.DefaultWaterBalloonCooldownSeconds),
                v => DevTuning.WaterBalloonCooldownSeconds = v, tab: TabWeapons);

            Add("Teleport cooldown", "s", 0.5f, 15f, WeaponCatalog.DefaultTeleportCooldownSeconds,
                () => DevTuning.Or(DevTuning.TeleportCooldownSeconds, WeaponCatalog.DefaultTeleportCooldownSeconds),
                v => DevTuning.TeleportCooldownSeconds = v, tab: TabWeapons);

            Add("Bomb base dist", "m", 1f, 15f, AbilityTuning.DefaultWaterBalloonBaseDistance,
                () => DevTuning.Or(DevTuning.WaterBalloonBaseDistance, AbilityTuning.DefaultWaterBalloonBaseDistance),
                v => DevTuning.WaterBalloonBaseDistance = v, tab: TabWeapons);

            Add("Bomb dist/lvl", "m", 0f, 5f, AbilityTuning.DefaultWaterBalloonDistancePerLevel,
                () => DevTuning.Or(DevTuning.WaterBalloonDistancePerLevel, AbilityTuning.DefaultWaterBalloonDistancePerLevel),
                v => DevTuning.WaterBalloonDistancePerLevel = v, tab: TabWeapons);

            Add("Bomb splash", "x", 0.5f, 5f, AbilityTuning.DefaultWaterBalloonSplashMult,
                () => DevTuning.Or(DevTuning.WaterBalloonSplashMult, AbilityTuning.DefaultWaterBalloonSplashMult),
                v => DevTuning.WaterBalloonSplashMult = v, tab: TabWeapons);

            Add("Bomb splash/lvl", "x", 0f, 1f, AbilityTuning.DefaultWaterBalloonSplashAreaPerLevel,
                () => DevTuning.Or(DevTuning.WaterBalloonSplashAreaPerLevel, AbilityTuning.DefaultWaterBalloonSplashAreaPerLevel),
                v => DevTuning.WaterBalloonSplashAreaPerLevel = v, tab: TabWeapons);

            Add("Bomb repeat/lvl", "x", 0f, 0.5f, AbilityTuning.DefaultWaterBalloonRepeatFirePerLevel,
                () => DevTuning.Or(DevTuning.WaterBalloonRepeatFirePerLevel, AbilityTuning.DefaultWaterBalloonRepeatFirePerLevel),
                v => DevTuning.WaterBalloonRepeatFirePerLevel = v, tab: TabWeapons);

            Add("Bomb damage %", "%", 0f, 100f, AbilityTuning.DefaultWaterBalloonDamagePct,
                () => DevTuning.Or(DevTuning.WaterBalloonDamagePct, AbilityTuning.DefaultWaterBalloonDamagePct),
                v => DevTuning.WaterBalloonDamagePct = v, tab: TabWeapons);

            Add("Bomb stop", "s", 0f, 5f, AbilityTuning.DefaultWaterBalloonStopDurationSeconds,
                () => DevTuning.Or(DevTuning.WaterBalloonStopDurationSeconds, AbilityTuning.DefaultWaterBalloonStopDurationSeconds),
                v => DevTuning.WaterBalloonStopDurationSeconds = v, tab: TabWeapons);

            Add("Speed %/level", "x", 0f, 0.5f, AbilityTuning.DefaultSpeedMultiplierPerLevel,
                () => DevTuning.Or(DevTuning.SpeedMultiplierPerLevel, AbilityTuning.DefaultSpeedMultiplierPerLevel),
                v => DevTuning.SpeedMultiplierPerLevel = v, tab: TabWeapons);

            // Force Field STRENGTH (MV-660) — the six DevTuning knobs above the shimmer block
            // (MV-455) already read live by PlayerAbilities/WeaponCatalog, but none had a slider, so
            // the shield could never be made stronger from the panel at all. Radius stays out of
            // MV-583/MV-602's decision — this only exposes it as a tuning tool, default unchanged.
            // ForceFieldActivationCost gets no slider: authored 0, activation made free by MV-523.
            Add("Shield absorb cap", "hp", 20f, 600f, AbilityTuning.DefaultForceFieldAbsorbCap,
                () => DevTuning.Or(DevTuning.ForceFieldAbsorbCap, AbilityTuning.DefaultForceFieldAbsorbCap),
                v => { DevTuning.ForceFieldAbsorbCap = v; PlayerAbilities.RefreshForceFieldAbsorbCap(); }, tab: TabWeapons);

            Add("Shield cap/level", "hp", 0f, 300f, AbilityTuning.DefaultForceFieldAbsorbCapPerLevel,
                () => DevTuning.Or(DevTuning.ForceFieldAbsorbCapPerLevel, AbilityTuning.DefaultForceFieldAbsorbCapPerLevel),
                v => { DevTuning.ForceFieldAbsorbCapPerLevel = v; PlayerAbilities.RefreshForceFieldAbsorbCap(); }, tab: TabWeapons);

            Add("Shield cooldown", "s", 0f, 30f, WeaponCatalog.DefaultForceFieldCooldownSeconds,
                () => DevTuning.Or(DevTuning.ForceFieldCooldownSeconds, WeaponCatalog.DefaultForceFieldCooldownSeconds),
                v => DevTuning.ForceFieldCooldownSeconds = v, tab: TabWeapons);

            Add("Shield radius", "m", 0.5f, 4f, AbilityTuning.DefaultForceFieldRadius,
                () => DevTuning.Or(DevTuning.ForceFieldRadius, AbilityTuning.DefaultForceFieldRadius),
                v => DevTuning.ForceFieldRadius = v, tab: TabWeapons);

            Add("Shield pop damage", "hp", 0f, 300f, AbilityTuning.DefaultForceFieldPopDamage,
                () => DevTuning.Or(DevTuning.ForceFieldPopDamage, AbilityTuning.DefaultForceFieldPopDamage),
                v => DevTuning.ForceFieldPopDamage = v, tab: TabWeapons);

            // Mobile URP tier GPU-bandwidth knobs (MV-662) — applied LIVE to whichever
            // UniversalRenderPipelineAsset is currently active (Mobile_RPAsset on iOS/WebGL), so Lee
            // can bisect the iOS thermal issue on-device without a rebuild. Defaults mirror that
            // asset's authored values; supportsHDR is authored directly on the asset (MV-1273) and has
            // no dev-panel knob at all.
            Add("Render scale", "x", 0.5f, 1f, MobileRenderTuning.DefaultRenderScale,
                () => DevTuning.Or(DevTuning.MobileRenderScale, MobileRenderTuning.DefaultRenderScale),
                v => { DevTuning.MobileRenderScale = v; MobileRenderTuning.ApplyRenderScale(v); }, tab: TabWeapons);

            Add("Shadow distance", "m", 5f, 60f, MobileRenderTuning.DefaultShadowDistance,
                () => DevTuning.Or(DevTuning.MobileShadowDistance, MobileRenderTuning.DefaultShadowDistance),
                v => { DevTuning.MobileShadowDistance = v; MobileRenderTuning.ApplyShadowDistance(v); }, tab: TabWeapons);

            Add("Soft shadows", "on/off", 0f, 1f, 1f,
                () => DevTuning.Or(DevTuning.MobileSoftShadows, 1f),
                v => { DevTuning.MobileSoftShadows = v; MobileRenderTuning.ApplySoftShadows(v >= 0.5f); }, tab: TabWeapons);

            // MV-1009: master volume for every synthesised sound effect (SfxDirector) — moved here from
            // FEEL (MV-1007) so the panel carries exactly one SFX-volume slider, on the tab that now
            // owns every other sound knob too.
            Add("SFX volume", "x", 0f, 1f, SfxDirector.DefaultSfxVolume,
                () => DevTuning.Or(DevTuning.SfxVolume, SfxDirector.DefaultSfxVolume),
                v => DevTuning.SfxVolume = v, tab: TabSound);

            // MV-1009: master volume for the procedural music loop (MusicDirector) — moved here from
            // FEEL (MV-1008), beside SFX volume, same reason as above.
            Add("Music volume", "x", 0f, 1f, MusicDirector.DefaultMusicVolume,
                () => DevTuning.Or(DevTuning.MusicVolume, MusicDirector.DefaultMusicVolume),
                v => DevTuning.MusicVolume = v, tab: TabSound);

            // MV-1437: volume of the per-world ambience bed (AmbienceDirector), on the Ambience bus.
            Add("Ambience volume", "x", 0f, 1f, AmbienceDirector.DefaultAmbienceVolume,
                () => DevTuning.Or(DevTuning.AmbienceVolume, AmbienceDirector.DefaultAmbienceVolume),
                v => DevTuning.AmbienceVolume = v, tab: TabSound);

            // ---- SOUND tab (MV-1009): Music on/off, then one ON/OFF switch per SfxDirector-registered
            // cue. Sourced from SfxCueLibrary.AllCues (not a hand-typed list), so a cue added later gets
            // a row automatically as long as it's given a label in SfxCueLibrary.DisplayNames. ----
            _musicToggleRow = new ToggleRow
            {
                Name = "Music",
                Get = () => MusicDirector.IsMusicOn,
                Set = MusicDirector.SetMusicOn,
            };

            _ambienceToggleRow = new ToggleRow
            {
                Name = "Ambience",
                Get = () => AmbienceDirector.IsAmbienceOn,
                Set = AmbienceDirector.SetAmbienceOn,
            };
            _allSoundToggleRow = new ToggleRow
            {
                Name = "All sound",
                Get = () => AudioMaster.IsAllSoundOn,
                Set = AudioMaster.SetAllSoundOn,
            };

            _cueToggleRows.Clear();
            foreach (var cue in SfxCueLibrary.AllCues)
            {
                var capturedCue = cue;
                _cueToggleRows.Add(new ToggleRow
                {
                    Name = SfxCueLibrary.DisplayNames[capturedCue],
                    Get = () => !SfxDirector.IsCueMuted(capturedCue),
                    Set = on => SfxDirector.SetCueMuted(capturedCue, !on),
                });
            }
        }

        /// <summary>The authored factory HP for the 100% reference: a live hutch's if the level has
        /// one, else the shipped default so the panel still works in a bare test scene.</summary>
        private static float FactoryDefault()
        {
            foreach (MowerHutch h in FactoryCensus.All) if (h != null) return h.AuthoredMax;
            return 474.75f;   // MV-658: baked from Lee's 2026-09-02 tuning pass (was 915.915)
        }

        /// <summary>The pinned Spawn-interval override's 100% reference (YT-170, decoupled from
        /// Production/min's reference in YT-200 — see <see cref="EnemySpawner.DefaultSpawnIntervalPin"/>).
        /// A fixed authored constant, not read off the live scene: unlike Production/min this knob
        /// pins an exact flat number rather than tracking the level's spawner, so there's no live
        /// value to follow.</summary>
        private static float SpawnIntervalDefault() => EnemySpawner.DefaultSpawnIntervalPin;

        /// <summary>The authored starting-robot count for the 100% reference (YT-194): a live
        /// factory's if the level has one, else the shipped default. Same fallback shape as
        /// <see cref="SpawnIntervalDefault"/>.</summary>
        private static float StartingRobotsDefault()
        {
            foreach (MowerHutch h in FactoryCensus.All)
            {
                if (h == null) continue;
                var spawner = h.GetComponent<EnemySpawner>();
                if (spawner != null) return spawner.AuthoredStartingRobots;
            }
            return 0f;
        }

        /// <summary>The authored steady-state production rate in robots/minute for the 100%
        /// reference (YT-194): a live factory's if the level has one, else the shipped default so the
        /// panel still works in a bare test scene. Was the same underlying number as
        /// <see cref="SpawnIntervalDefault"/> before YT-200 decoupled the two.</summary>
        private static float ProductionPerMinuteDefault()
        {
            foreach (MowerHutch h in FactoryCensus.All)
            {
                if (h == null) continue;
                var spawner = h.GetComponent<EnemySpawner>();
                if (spawner != null) return spawner.AuthoredProductionPerMinute;
            }
            return 60f / 0.5f;   // MV-658: baked from Lee's 2026-09-02 tuning pass (was 60f / 12f = 5 bots/min)
        }

        /// <summary>
        /// Whether the dev-only Camera pitch knob (MV-450) belongs in this session's panel — gated on
        /// <see cref="DevMode.Enabled"/>, unlike every other knob here. The distinction from the
        /// "always compiled in" rule YT-120 set for the rest of this panel: those are real feel
        /// settings any session may want; the shipped pitch is a craft-bible constant (YT-33) that
        /// this ticket explicitly must not turn into a player-facing setting, so it only shows up
        /// while Lee has deliberately turned dev mode on to go looking for a new number. Gating on the
        /// runtime <see cref="DevMode"/> flag rather than a build-time define is exactly what YT-120
        /// replaced the old compile-define mechanism WITH, so this doesn't reopen that hole (YT-119) —
        /// it's a plain bool read, no ProjectSettings edit, no CI step. A standalone static predicate
        /// so an EditMode test can assert the gate directly without instantiating the panel's full uGUI
        /// build, which only ever runs in Play mode.
        /// </summary>
        public static bool ShouldShowPitchKnob() => DevMode.Enabled;

        private void Add(string name, string unit, float min, float max, float def,
                         Func<float> get, Action<float> set, int tab = 0)
        {
            _knobs.Add(new Knob
            {
                Name = name, Unit = unit, Min = min, Max = max, Default = def, Get = get, Set = set, Tab = tab,
            });
        }

        /// <summary>Re-fit the live weapon to a changed upgrade magnitude (YT-138) — so sliding the
        /// nozzle/reach/capacity re-shapes an already-installed part on the frame you move it.</summary>
        private static void RefreshUpgrades()
        {
            var b = FindFirstObjectByType<WaterBlaster>();
            if (b != null) b.RefreshUpgrades();
        }

        /// <summary>Push the Force Field shimmer sliders (MV-455) onto every bubble currently up —
        /// the player's own and any Blinkguard leftover — so a slider moved mid-tune is visible
        /// immediately instead of only on the next activation.</summary>
        private static void RefreshForceFieldShimmer()
        {
            foreach (var bubble in FindObjectsByType<ForceFieldBubble>(FindObjectsSortMode.None))
                bubble.ApplyShimmerOverrides();
        }

        // ------------------------------------------------------------------ widgets

        /// <summary>A full-screen dark scrim behind the panel: it dims the game so a small settings
        /// panel reads as a modal, and it swallows every tap outside the panel so tuning can never
        /// drive Max around underneath. Only present while the panel is open.</summary>
        private void BuildScrim()
        {
            var rt = NewRect("Scrim", _safeRoot, Vector2.zero, Vector2.one);
            Stretch(rt);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = HudTextures.Solid();
            img.color = Scrim;
            img.raycastTarget = true;
            // Tap outside the panel to dismiss — the phone-native gesture.
            var btn = rt.gameObject.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => SetOpen(false));
            _scrim = rt.gameObject;
        }

        private void BuildPanel()
        {
            var rt = NewRect("Panel", _safeRoot, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            rt.sizeDelta = new Vector2(PanelW, PanelH);
            // The pivot stays top-left because every child is placed by Place() in top-left space, so
            // centring is done by offsetting half the panel up and left rather than moving the pivot.
            rt.anchoredPosition = new Vector2(-PanelW * 0.5f, PanelH * 0.5f);
            _panelRoot = rt.gameObject;

            var bg = rt.gameObject.AddComponent<Image>();
            bg.sprite = HudTextures.RoundedBox();
            bg.type = Image.Type.Sliced;
            bg.color = PanelColor;
            bg.raycastTarget = true;

            float y = -Pad;

            // Header: title on the left, the Gameplay/Weapons tabs on the right of the same row so the
            // paging costs no vertical space on a phone (YT-138).
            var header = AddText(rt, "SETTINGS", HeaderFont, Accent, TextAnchor.MiddleLeft);
            Place(header.rectTransform, Pad, y, PanelW * 0.34f, HeaderH);

            // Re-sized for 5 tabs (WV-234, was 3) — still clears the header's PanelW*0.34 title zone
            // with margin to spare.
            const float TabW = 124f, TabGap = 8f;   // MV-1344: 140 -> 124 so seven tabs still clear the title zone
            _pages = new GameObject[TabNames.Length];
            _tabButtons = new Button[TabNames.Length];
            for (int t = 0; t < TabNames.Length; t++)
            {
                float tx = PanelW - Pad - (TabNames.Length - t) * (TabW + TabGap) + TabGap;
                int captured = t;
                _tabButtons[t] = BuildButton(rt, TabNames[t], tx, y, TabW, HeaderH);
                _tabButtons[t].onClick.AddListener(() => ShowTab(captured));
            }
            y -= HeaderH + 8f;

            // One container per tab; each holds its own grid. The Gameplay tab has the most knobs at
            // two columns (10 => five rows), which is the phone-height ceiling (YT-126) — the footer
            // sits below that height for every tab. A tab that outgrows 10 (YT-171's Weapons knob)
            // spills into a THIRD column instead of a sixth row, so it stays inside that same ceiling;
            // a tab that outgrows 15 (YT-194's Gameplay knobs, YT-192) spills into a FOURTH column
            // instead of a sixth row, for the same reason — it's what keeps the footer/dump below it
            // inside the panel. The untouched two- and three-column tabs render pixel-identical to
            // before.
            float dumpColW = (PanelW - Pad * 2f - ColGap * 2f) / 3f;
            int maxRows = 0;
            for (int t = 0; t < TabNames.Length; t++)
            {
                var page = NewRect($"Page {TabNames[t]}", rt, new Vector2(0f, 1f), new Vector2(0f, 1f));
                Place(page, 0f, y, PanelW, RowH * 5f);
                _pages[t] = page.gameObject;

                var rows = _knobs.FindAll(k => k.Tab == t);
                // SOUND (MV-1009): 2 sliders (above) + Music toggle + ALL ON/ALL OFF + one toggle per
                // registered cue, all sharing this same grid so the tab scrolls into columns exactly
                // like every other tab once it outgrows 5 rows.
                int extraRows = t == TabSound ? 1 + 2 + _cueToggleRows.Count : 0;
                int totalRows = rows.Count + extraRows;
                // The page's height is a fixed RowH*5 (below), so every tab must fit within 5 rows —
                // pick the fewest columns that keeps rowsPerCol <= 5, rather than the old fixed
                // 2/3/4-column ladder, since WV-234's ENEMIES tab (23 knobs) needs a 5th column.
                // MV-1237: upper bound raised 6 -> 9 for the SOUND tab's 38 cues (2 sliders + Music +
                // ALL ON/OFF + 38 toggles = 43 rows; 6 columns would need 8 rows per column, pushing
                // the footer below the phone-height ceiling this clamp exists to protect — see the
                // comment above). No other tab's own totalRows needs more than 6, so this is a no-op
                // for all of them.
                int cols = Mathf.Clamp(Mathf.CeilToInt(totalRows / 5f), 2, 9);
                float colW = (PanelW - Pad * 2f - ColGap * (cols - 1)) / cols;
                int rowsPerCol = Mathf.Max(1, Mathf.CeilToInt(totalRows / (float)cols));
                maxRows = Mathf.Max(maxRows, rowsPerCol);

                int idx = 0;
                for (int i = 0; i < rows.Count; i++, idx++)
                {
                    int col = idx / rowsPerCol;
                    int row = idx % rowsPerCol;
                    float x = Pad + col * (colW + ColGap);
                    BuildKnobRow(rows[i], page, x, -row * RowH, colW);
                }

                if (t == TabSound)
                {
                    void PlaceNext(Action<RectTransform, float, float, float> build)
                    {
                        int col = idx / rowsPerCol;
                        int row = idx % rowsPerCol;
                        float x = Pad + col * (colW + ColGap);
                        build(page, x, -row * RowH, colW);
                        idx++;
                    }

                    PlaceNext((p, x, ry, w) => BuildToggleRow(_allSoundToggleRow, p, x, ry, w));
                    PlaceNext((p, x, ry, w) => BuildToggleRow(_musicToggleRow, p, x, ry, w));
                    PlaceNext((p, x, ry, w) => BuildToggleRow(_ambienceToggleRow, p, x, ry, w));
                    PlaceNext((p, x, ry, w) => BuildActionRow("ALL ON", () => SetAllCueToggles(true), p, x, ry, w));
                    PlaceNext((p, x, ry, w) => BuildActionRow("ALL OFF", () => SetAllCueToggles(false), p, x, ry, w));
                    foreach (var toggle in _cueToggleRows)
                        PlaceNext((p, x, ry, w) => BuildToggleRow(toggle, p, x, ry, w));
                }
            }

            float gridH = RowH * maxRows;
            float footerY = y - gridH - 12f;

            // Save settings (YT-201) leads the footer — it's the one action that outlives the
            // session — then the original three, untouched at their proven widths, just shifted
            // right by the new button's footprint.
            const float afterSave = Pad + SaveBtnW + SaveBtnGap;

            var save = BuildButton(rt, "Save settings", Pad, footerY, SaveBtnW, ButtonH, primary: true);
            save.onClick.AddListener(SaveSettings);

            var copy = BuildButton(rt, "Copy current values", afterSave, footerY, 380f, ButtonH, primary: true);
            copy.onClick.AddListener(CopyValues);

            var reset = BuildButton(rt, "Reset to defaults", afterSave + 380f + 16f, footerY, 300f, ButtonH);
            reset.onClick.AddListener(ResetValues);

            var close = BuildButton(rt, "Close", afterSave + 380f + 16f + 300f + 16f, footerY, 200f, ButtonH);
            close.onClick.AddListener(() => SetOpen(false));

            // MV-257: Settings is the closest thing this game has to a pause menu (it freezes the
            // world the moment it opens), and its scrim hides the HUD's own HOME button underneath
            // it — so this is the only way back to the main menu while it's open. Red rather than
            // the other footer buttons' neutral/accent tones since it's the destructive one.
            var quit = BuildButton(rt, "Quit to menu",
                afterSave + 380f + 16f + 300f + 16f + 200f + 16f, footerY, QuitBtnW, ButtonH);
            quit.GetComponent<Image>().color = QuitColor;
            quit.onClick.AddListener(RunFlow.QuitToMenu);
            _quitButton = quit;

            // Three-column dump (YT-126, YT-192): keeps every line on the panel without pushing it
            // off a phone. Left/middle/right thirds of the value list, side by side.
            float dumpY = footerY - ButtonH - 8f;
            _dumpTextL = AddText(rt, "", DumpFont, TextColor, TextAnchor.UpperLeft);
            Place(_dumpTextL.rectTransform, Pad, dumpY, dumpColW, DumpH);
            _dumpTextL.verticalOverflow = VerticalWrapMode.Truncate;

            _dumpTextM = AddText(rt, "", DumpFont, TextColor, TextAnchor.UpperLeft);
            Place(_dumpTextM.rectTransform, Pad + dumpColW + ColGap, dumpY, dumpColW, DumpH);
            _dumpTextM.verticalOverflow = VerticalWrapMode.Truncate;

            _dumpTextR = AddText(rt, "", DumpFont, TextColor, TextAnchor.UpperLeft);
            Place(_dumpTextR.rectTransform, Pad + (dumpColW + ColGap) * 2f, dumpY, dumpColW, DumpH);
            _dumpTextR.verticalOverflow = VerticalWrapMode.Truncate;

            ShowTab(0);   // start on the Gameplay tab
        }

        private void BuildKnobRow(Knob k, RectTransform parent, float x, float y, float w)
        {
            var row = NewRect(k.Name, parent, new Vector2(0f, 1f), new Vector2(0f, 1f));
            Place(row, x, y, w, RowH);

            float labelW = w - KnobValueW - KnobGap;

            var name = AddText(row, k.Name, KnobLabelFont, TextColor, TextAnchor.MiddleLeft);
            Place(name.rectTransform, 0f, 0f, labelW, 34f);
            name.horizontalOverflow = HorizontalWrapMode.Wrap;   // bounded — never bleeds into the value zone

            k.Value = AddText(row, "", KnobLabelFont, Accent, TextAnchor.MiddleRight);
            Place(k.Value.rectTransform, w - KnobValueW, 0f, KnobValueW, 34f);
            k.Value.horizontalOverflow = HorizontalWrapMode.Wrap;

            k.Slider = BuildSlider(row, 0f, -40f, w, SliderH, k);
            UpdateValueText(k);
        }

        private Slider BuildSlider(RectTransform parent, float x, float y, float w, float h, Knob k)
        {
            var rt = NewRect("Slider", parent, new Vector2(0f, 1f), new Vector2(0f, 1f));
            Place(rt, x, y, w, h);
            var slider = rt.gameObject.AddComponent<Slider>();

            var track = NewRect("Track", rt, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f));
            track.sizeDelta = new Vector2(0f, 14f);
            track.anchoredPosition = Vector2.zero;
            var trackImg = track.gameObject.AddComponent<Image>();
            trackImg.sprite = HudTextures.RoundedBox(24, 0.5f);
            trackImg.type = Image.Type.Sliced;
            trackImg.color = TrackColor;

            var fillArea = NewRect("Fill Area", rt, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f));
            fillArea.sizeDelta = new Vector2(-HandleW, 14f);
            fillArea.anchoredPosition = Vector2.zero;
            var fill = NewRect("Fill", fillArea, new Vector2(0f, 0f), new Vector2(0f, 1f));
            fill.sizeDelta = new Vector2(HandleW, 0f);
            var fillImg = fill.gameObject.AddComponent<Image>();
            fillImg.sprite = HudTextures.RoundedBox(24, 0.5f);
            fillImg.type = Image.Type.Sliced;
            fillImg.color = Accent;

            var handleArea = NewRect("Handle Slide Area", rt, new Vector2(0f, 0f), new Vector2(1f, 1f));
            handleArea.sizeDelta = new Vector2(-HandleW, 0f);
            handleArea.anchoredPosition = Vector2.zero;
            var handle = NewRect("Handle", handleArea, new Vector2(0f, 0f), new Vector2(0f, 1f));
            handle.sizeDelta = new Vector2(HandleW, 0f);
            var handleImg = handle.gameObject.AddComponent<Image>();
            handleImg.sprite = HudTextures.Disc();
            handleImg.color = Color.white;

            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = handleImg;
            slider.direction = Slider.Direction.LeftToRight;
            // Piecewise-normalised (YT-205): the slider always runs 0..1 with the default pinned to
            // the visual middle, so every knob centres regardless of where Default sits in [Min,Max].
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.wholeNumbers = false;
            slider.SetValueWithoutNotify(ValueToPos(k.Min, k.Max, k.Default, Mathf.Clamp(k.Get(), k.Min, k.Max)));
            slider.onValueChanged.AddListener(pos =>
                { k.Set(PosToValue(k.Min, k.Max, k.Default, pos)); UpdateValueText(k); });

            // The real Min/Max/Default the slider maps to isn't recoverable from the slider itself
            // any more (it only knows its own 0..1 position) — park it alongside for anything outside
            // this method, including tests, that needs to convert a real value to a position or back.
            var range = rt.gameObject.AddComponent<SliderRange>();
            range.Min = k.Min;
            range.Max = k.Max;
            range.Default = k.Default;

            return slider;
        }

        /// <summary>Real-value bounds for a normalised slider (YT-205), attached to the same
        /// GameObject as its <see cref="Slider"/>.</summary>
        public sealed class SliderRange : MonoBehaviour
        {
            public float Min;
            public float Max;
            public float Default;
        }

        /// <summary>Slider position (0..1, 0.5 = default) → the knob's real value. Piecewise-linear
        /// around <c>def</c> so dragging left of centre always lowers the value and right always
        /// raises it, symmetrically, no matter where the default sits in [min,max] (YT-205).</summary>
        public static float PosToValue(float min, float max, float def, float pos) => pos <= 0.5f
            ? Mathf.Lerp(min, def, pos / 0.5f)
            : Mathf.Lerp(def, max, (pos - 0.5f) / 0.5f);

        /// <summary>Inverse of <see cref="PosToValue"/>: a real value → its slider position. Guards the
        /// degenerate half where the default equals min or max (e.g. Starting robots, Default==Min==0)
        /// by pinning that side at 0.5 rather than dividing by zero.</summary>
        public static float ValueToPos(float min, float max, float def, float value) => value <= def
            ? (def > min ? 0.5f * (value - min) / (def - min) : 0.5f)
            : (max > def ? 0.5f + 0.5f * (value - def) / (max - def) : 0.5f);

        private Button BuildButton(RectTransform parent, string label, float x, float y,
                                   float w, float h, bool primary = false)
        {
            var rt = NewRect(label, parent, new Vector2(0f, 1f), new Vector2(0f, 1f));
            Place(rt, x, y, w, h);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = HudTextures.RoundedBox();
            img.type = Image.Type.Sliced;
            img.color = primary ? AccentDeep : new Color(1f, 1f, 1f, 0.14f);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            var text = AddText(rt, label, LabelFont, TextColor, TextAnchor.MiddleCenter);
            Stretch(text.rectTransform);
            return btn;
        }

        // MV-1009: pill dimensions/colours match the (removed, MV-1529) HUD toggle pills' idiom
        // (ticket-specified colours verbatim), sized up for the Settings panel's own legibility floor:
        // >= 88 ref units tall (tap floor) and >= 28pt label, both bigger than that HUD instance's 52/20.
        private const float ToggleH = 96f;
        private const int ToggleLabelFont = 28;
        private static readonly Color ToggleOnColor = new Color(0.30f, 0.85f, 0.35f);
        private static readonly Color ToggleOffColor = new Color(0.55f, 0.20f, 0.20f);

        /// <summary>One ON/OFF pill row (MV-1009) — the SOUND tab's Music switch and per-cue switches.
        /// Row GameObject is named after the toggle, same convention <see cref="BuildKnobRow"/> uses for
        /// knobs, so a test can resolve it by name.</summary>
        private void BuildToggleRow(ToggleRow t, RectTransform parent, float x, float y, float w)
        {
            var row = NewRect(t.Name, parent, new Vector2(0f, 1f), new Vector2(0f, 1f));
            Place(row, x, y, w, RowH);

            var bg = AddImage(row, HudTextures.RoundedBox(32, 0.5f), ToggleOnColor, "BG");
            var bgRect = bg.rectTransform;
            Place(bgRect, 0f, -8f, w, ToggleH);
            bg.type = Image.Type.Sliced;
            bg.raycastTarget = true;
            t.Bg = bg;

            var button = bg.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = bg;
            button.onClick.AddListener(() => { t.Set(!t.Get()); RefreshToggleRow(t); });

            var label = AddText(bgRect, "", ToggleLabelFont, TextColor, TextAnchor.MiddleCenter);
            Stretch(label.rectTransform);
            label.fontStyle = FontStyle.Bold;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.raycastTarget = false;
            t.Label = label;

            RefreshToggleRow(t);
        }

        private static void RefreshToggleRow(ToggleRow t)
        {
            bool on = t.Get();
            if (t.Bg != null) t.Bg.color = on ? ToggleOnColor : ToggleOffColor;
            if (t.Label != null) t.Label.text = $"{t.Name}\n{(on ? "ON" : "OFF")}";
        }

        /// <summary>A one-shot action button sized into the same row grid as the toggles beside it
        /// (MV-1009's ALL ON / ALL OFF).</summary>
        private void BuildActionRow(string label, Action onClick, RectTransform parent, float x, float y, float w)
        {
            var btn = BuildButton(parent, label, x, -8f + y, w, ToggleH, primary: true);
            btn.onClick.AddListener(() => onClick());
        }

        /// <summary>ALL ON / ALL OFF (MV-1009): flips the Music switch and every cue switch together.</summary>
        private void SetAllCueToggles(bool on)
        {
            if (_musicToggleRow != null) { _musicToggleRow.Set(on); RefreshToggleRow(_musicToggleRow); }
            foreach (var t in _cueToggleRows) { t.Set(on); RefreshToggleRow(t); }
        }

        // ------------------------------------------------------------------ behaviour

        /// <summary>Open/close the Settings area. Entering it pauses the game (WV-234, spec §8), same
        /// capture/zero/restore idiom as <c>WeaponsScreen.Open</c>/<c>Close</c> — no shared pause
        /// manager exists in this codebase, so each screen owns its own <see cref="_prevTimeScale"/>.</summary>
        /// <summary>MV-960: opens this panel ABOVE the Home screen (Home's own canvas sorts at 220) —
        /// hides "Quit to menu" (there is no run on Home to quit) and restores both on close. Home
        /// already parked <see cref="Time.timeScale"/> at 0 before calling this, so <see cref="SetOpen"/>'s
        /// own capture/restore leaves the game exactly as paused as Home left it.</summary>
        public void OpenFromHome()
        {
            Build();
            _openedFromHome = true;
            if (_quitButton != null) _quitButton.gameObject.SetActive(false);
            if (_canvas != null) _canvas.sortingOrder = AboveHomeSortingOrder;
            SetOpen(true);
        }

        /// <summary>MV-1390: opens this panel ABOVE the RIG (WeaponsScreen canvas sorts at 210) from the
        /// RIG top bar's SETTINGS button. Same presentation as <see cref="OpenFromHome"/>; the RIG already
        /// parked <see cref="Time.timeScale"/> at 0, and <see cref="TimeScaleCapture.ClampForCapture"/>
        /// would turn that 0 into 1 on close, un-pausing the RIG underneath — so the restore value is
        /// pinned back to 0.</summary>
        public void OpenFromRig()
        {
            OpenFromHome();
            _prevTimeScale = 0f;
        }

        private void SetOpen(bool open)
        {
            // Only touch the timescale on an actual transition — Build() calls this once with the
            // panel already closed (its initial state) purely to SetActive(false) the freshly-built
            // root and scrim, and that must not stomp whatever timescale the world was already at.
            if (open != _open)
            {
                _open = open;
                if (open)
                {
                    _prevTimeScale = TimeScaleCapture.ClampForCapture(Time.timeScale);
                    Time.timeScale = 0f;
                    ModalFrameRateGate.Enter();   // MV-574: idle the frame rate while this modal is up
                }
                else
                {
                    Time.timeScale = _prevTimeScale;
                    ModalFrameRateGate.Exit();

                    if (_openedFromHome)
                    {
                        _openedFromHome = false;
                        if (_quitButton != null) _quitButton.gameObject.SetActive(true);
                        if (_canvas != null) _canvas.sortingOrder = DefaultSortingOrder;
                    }
                }
            }

            if (_panelRoot != null) _panelRoot.SetActive(open);
            if (_scrim != null) _scrim.SetActive(open);
        }

        /// <summary>Show one tab's page and light its button (YT-138).</summary>
        private void ShowTab(int tab)
        {
            _tab = tab;
            for (int t = 0; t < _pages.Length; t++)
            {
                if (_pages[t] != null) _pages[t].SetActive(t == tab);
                if (_tabButtons[t] != null && _tabButtons[t].targetGraphic is Image img)
                    img.color = t == tab ? AccentDeep : new Color(1f, 1f, 1f, 0.10f);
            }
        }

        private void UpdateValueText(Knob k)
        {
            if (k.Value == null) return;
            // Percent of the authored default only (YT-190) — the raw number + unit doesn't fit the
            // value's fixed-width zone next to a long label without the two overlapping. The exact
            // raw value (what gets pasted back into the source) is still in "Copy current values".
            // Derived from the slider's own normalised position (YT-205), so it reads 100% at centre
            // for every knob — including ones like Starting robots where Default==Min==0, which used
            // to divide by zero and stick at 0% (YT-206).
            float pct = k.Slider != null ? k.Slider.value * 200f : 100f;
            k.Value.text = $"{pct:0}%";
        }

        /// <summary>
        /// Dump every value as <c>name: value</c> text. Goes three places on purpose: the clipboard
        /// (convenient, but <c>systemCopyBuffer</c> isn't dependable under a WebGL security prompt),
        /// the panel itself (always works — Lee can read or screenshot it), and the log.
        /// </summary>
        private void CopyValues()
        {
            // The block for the clipboard and the log — one line per knob on the CURRENT tab, header
            // first. Per-tab (YT-138) so seventeen knobs across two tabs never overrun the on-panel
            // dump: you copy the page you're tuning.
            var lines = new List<string> { $"# MAX tuning ({TabNames[_tab]}) - " + Application.version };   // ASCII hyphen: LegacyRuntime.ttf has no em-dash coverage (MV-600)
            foreach (var k in _knobs)
            {
                if (k.Tab != _tab) continue;
                float v = k.Get();
                float pct = k.Slider != null ? k.Slider.value * 200f : 100f;
                lines.Add($"{k.Name}: {v:0.##} {k.Unit}  (default {k.Default:0.##}, {pct:0}%)");
            }

            string dump = string.Join("\n", lines);
            GUIUtility.systemCopyBuffer = dump;
            Debug.Log("[Settings]\n" + dump);

            // Split across the three on-panel columns so all of it stays inside the panel on a phone
            // (YT-192: two columns ran the Gameplay tab's 17 knobs past DumpH).
            int third = Mathf.CeilToInt(lines.Count / 3f);
            int firstEnd = Mathf.Min(third, lines.Count);
            int secondEnd = Mathf.Min(third * 2, lines.Count);
            if (_dumpTextL != null) _dumpTextL.text = string.Join("\n", lines.GetRange(0, firstEnd));
            if (_dumpTextM != null)
                _dumpTextM.text = string.Join("\n", lines.GetRange(firstEnd, secondEnd - firstEnd));
            if (_dumpTextR != null)
                _dumpTextR.text = string.Join("\n", lines.GetRange(secondEnd, lines.Count - secondEnd));
        }

        /// <summary>Persist the current tuning app-wide (YT-201): every game — the home screen,
        /// existing saves, brand-new ones — inherits it from the next launch on, via
        /// <see cref="DevTuning.Save"/> and the auto-load that runs before any scene does.</summary>
        private void SaveSettings()
        {
            DevTuning.Save();
            if (_dumpTextL != null) _dumpTextL.text = "Settings saved.\nApplies app-wide from the\nnext launch on.";
            if (_dumpTextM != null) _dumpTextM.text = "";
            if (_dumpTextR != null) _dumpTextR.text = "";
        }

        private void ResetValues()
        {
            // Push the authored value back through each knob's own setter first, so whatever cached
            // it (camera offset, energy pool) is re-seeded by the same path a slider move uses. Only
            // then drop the overrides — after which Or() returns the authored constant and they agree.
            foreach (var k in _knobs) k.Set(k.Default);
            DevTuning.Reset();
            // Also drop the persisted save (YT-201 AC) — otherwise the next launch would quietly
            // reload the old numbers this button just backed away from.
            DevTuning.ClearSaved();

            foreach (var k in _knobs)
            {
                if (k.Slider != null) k.Slider.SetValueWithoutNotify(0.5f); // Default always centres (YT-205)
                UpdateValueText(k);
            }
            if (_dumpTextL != null) _dumpTextL.text = "";
            if (_dumpTextM != null) _dumpTextM.text = "";
            if (_dumpTextR != null) _dumpTextR.text = "";
        }

        // ------------------------------------------------------------------ uGUI helpers

        private static RectTransform NewRect(string name, Transform parent, Vector2 anchorMin,
                                             Vector2 anchorMax)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = new Vector2(0f, 1f);
            return rt;
        }

        /// <summary>Place a top-left-pivoted rect at (x, y) in its parent's top-left space.</summary>
        private static void Place(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x, y);
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static Image AddImage(Transform parent, Sprite sprite, Color color, string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            return img;
        }

        private static Text AddText(Transform parent, string content, int size, Color color,
                                    TextAnchor anchor)
        {
            var go = new GameObject("Text", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<Text>();
            text.font = HudFont.Get();
            text.fontSize = size;
            text.color = color;
            text.alignment = anchor;
            text.text = content;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            return text;
        }

        /// <summary>Reference-unit → point scale on the 6-inch target, for the layout test.</summary>
        public static float PhoneScale => Scale6Inch;

        /// <summary>Smallest font in the panel, in reference units. The test converts it.</summary>
        public static int SmallestFont => DumpFont;
    }
}
