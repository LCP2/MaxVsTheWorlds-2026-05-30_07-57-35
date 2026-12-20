using System;
using UnityEngine;

namespace MaxWorlds.Core
{
    /// <summary>
    /// Session overrides for the combat-feel numbers, driven by the in-game Settings panel (YT-120,
    /// originally YT-105).
    ///
    /// Why this layer exists at all: the authored numbers live in <c>const</c> classes on purpose
    /// (see <see cref="MaxWorlds.Combat.BlasterTuning"/> — serialized fields got baked into
    /// Backyard_Slice.unity and silently outranked the code). Consts can't be written at runtime,
    /// and promoting them to mutable statics would throw away exactly the property that made them
    /// trustworthy. So the authored value stays a const and this sits in front of it: gameplay asks
    /// <see cref="Or"/> for the number, and gets the authored one unless the Settings panel has
    /// dialled an override.
    ///
    /// A fresh session starts with every override null, so <see cref="Or"/> returns the authored
    /// value until a slider is actually moved. No dev flag gates this any more (YT-120): the panel
    /// is always compiled in, so a moved slider always takes effect. That is the point of it.
    ///
    /// A moved slider is still throwaway by default — it dies with the session unless the panel's
    /// "Save settings" button explicitly commits it via <see cref="Save"/> (YT-201). That's the
    /// difference from "Copy current values": Copy is for carrying a good set back into the authored
    /// consts as new defaults; Save is for making the current tuning stick, app-wide, without a
    /// rebuild, and it survives a full quit because <see cref="ApplyOnLaunch"/> reloads it before any
    /// scene's own Awake runs.
    /// </summary>
    public static class DevTuning
    {
        /// <summary>Camera pull-back in metres. Shares the knob with the [ / ] nudge keys (YT-82).</summary>
        public static float? CameraDistance { get; set; }

        /// <summary>MV-1566: overrides the CURRENT world's camera-distance multiplier (Feel tab "World zoom").</summary>
        public static float? WorldZoomScale { get; set; }

        /// <summary>Camera pitch, degrees (MV-450). Shares the knob with the ; / ' nudge keys. Unlike
        /// every other knob here, its Settings-panel slider only exists while <see cref="DevMode"/> is
        /// on (<see cref="MaxWorlds.UI.SettingsPanel.ShouldShowPitchKnob"/>) — the shipped 72° is a
        /// craft-bible constant, not a player-facing setting, so this is a look-and-read-off tool for
        /// Lee rather than a real feature like the others.</summary>
        public static float? CameraPitch { get; set; }

        /// <summary>Max's planar move speed, m/s.</summary>
        public static float? PlayerMoveSpeed { get; set; }

        /// <summary>MV-1475: robot move-speed MULTIPLIER (x0.5-x2.0, default x1), applied on top of every
        /// kind's own authored speed. Never replaces it. Applies to live robots and to anything spawned after.</summary>
        public static float? RobotMoveSpeedMultiplier { get; set; }

        /// <summary>Seconds between robot spawns, overriding the whole start→min ramp with one flat
        /// rate. Read live every frame by <see cref="MaxWorlds.Enemies.EnemySpawner.CurrentInterval"/>,
        /// so moving the slider changes emergence cadence for every factory immediately (YT-170).</summary>
        public static float? SpawnInterval { get; set; }

        /// <summary>Big Bermuda's reposition speed, m/s. Charge speed is left alone.</summary>
        public static float? BossMoveSpeed { get; set; }

        /// <summary>Max's maximum HP.</summary>
        public static float? PlayerMaxHealth { get; set; }

        /// <summary>Each Mower Hutch's max HP — how much spray it takes to destroy (YT-126).</summary>
        public static float? FactoryHealth { get; set; }

        /// <summary>Big Bermuda's max HP (YT-126).</summary>
        public static float? BossHealth { get; set; }

        /// <summary>Seconds between the boss's brood volleys — its side-hatch add-spawner (YT-157). Read
        /// live, so the Settings BOSS tab retimes the waves mid-fight.</summary>
        public static float? BossVolleyInterval { get; set; }

        /// <summary>Robots flung per brood volley (YT-157). Rounded to a whole robot at the point of use.</summary>
        public static float? BossAddsPerVolley { get; set; }

        /// <summary>The ceiling on brood adds alive at once (YT-157) — the kiteability knob for the boss
        /// fight, where nothing else caps the robot count.</summary>
        public static float? BossMaxAdds { get; set; }

        /// <summary>The spawn telegraph length — how long the hatches gape before the fling (YT-157). The
        /// player's window to read the volley and reposition.</summary>
        public static float? BossVolleyWindup { get; set; }

        /// <summary>How long the Hydro burst frees Max from the tap, seconds (YT-215) — the "free of
        /// the hose!" prize window, self-supplied and burning power cells the same as before.</summary>
        public static float? HydroBurstSeconds { get; set; }

        /// <summary>Cooldown after a Hydro burst ends before it can fire again, seconds (YT-215).</summary>
        public static float? HydroBurstCooldown { get; set; }

        /// <summary>Max power cells the reserve holds — the meter's full mark (YT-137).</summary>
        public static float? PowerCellCapacity { get; set; }

        // --- upgrade-part effect magnitudes (YT-138 Weapons tab) ---

        /// <summary>Each nozzle's cone multiplier — smaller narrows the beam more.</summary>
        public static float? NozzleConeMultiplier { get; set; }

        /// <summary>Extra reach in metres the Power nozzle adds.</summary>
        public static float? PowerNozzleRange { get; set; }

        /// <summary>Extra reach in metres the Range Extender adds on top of the Power nozzle (YT-164).</summary>
        public static float? RangeExtenderBonus { get; set; }

        /// <summary>The Wide-Bore's own cone multiplier, stacked on top of the nozzles (YT-164).</summary>
        public static float? WideBoreConeMultiplier { get; set; }

        /// <summary>Water-capacity bonus the Augmentation harness adds.</summary>
        public static float? HarnessCapacity { get; set; }

        /// <summary>Move-speed multiplier the Acceleration engine gives.</summary>
        public static float? AccelSpeed { get; set; }

        // --- Invasion Level / escalation (YT-181 DifficultyDirector) ---

        /// <summary>Invasion Level at the run's start, before any time or shed kills have counted.</summary>
        public static float? EscalationStart { get; set; }

        /// <summary>How fast the Invasion Level climbs over time — units per second.</summary>
        public static float? EscalationRate { get; set; }

        /// <summary>Seconds the Invasion Level clock SKIPS FORWARD each time a factory shed is
        /// destroyed (YT-210) — aggression shortens the run rather than padding the level.</summary>
        public static float? EscalationPerShedBump { get; set; }

        /// <summary>The ceiling the Invasion Level climbs to.</summary>
        public static float? EscalationMax { get; set; }

        /// <summary>How long a run is authored to last, seconds (YT-210) — the Invasion Level
        /// reaches <see cref="EscalationMax"/> at this point with no shed kills, and
        /// <c>BigBermudaBoss</c> erupts the moment it does.</summary>
        public static float? RunLengthSeconds { get; set; }

        // --- Death-throes surge (YT-182) — the wreck's last wave on shed destruction ---

        /// <summary>Robots the death-throes surge spawns when a factory shed is destroyed. Overrides
        /// the Invasion-Level curve outright — a pinned value doesn't grow bigger over a run, same
        /// contract as <see cref="SpawnInterval"/> overriding the spawn-cadence ramp.</summary>
        public static float? DeathSurgeBurstSize { get; set; }

        /// <summary>Chance [0,1] the death-throes surge includes one "elite" (a Bruiser) crawling out
        /// of the wreck. Overrides the Invasion-Level curve outright, same contract as
        /// <see cref="DeathSurgeBurstSize"/>.</summary>
        public static float? DeathSurgeEliteChance { get; set; }

        // --- Swarm pacing (YT-194) — the front-of-curve fix: a couple of robots at run start, not a
        // swarm; a more intuitive production unit; and a real toughness knob now that the field-wide
        // cap (YT-186) means late-game danger has to come from durability rather than raw numbers. ---

        /// <summary>Robots this factory allows alive at RUN START — ramps up to its authored
        /// <c>maxLiveEnemies</c> as <see cref="MaxWorlds.Enemies.DifficultyDirector.Normalized"/>
        /// climbs, so the opening reads as a couple of robots rather than the full swarm on frame
        /// one.</summary>
        public static float? StartingRobots { get; set; }

        /// <summary>Steady-state robots produced per MINUTE — the same number
        /// <see cref="SpawnInterval"/> expresses as raw seconds, but in the unit a player actually
        /// thinks in. Converted to seconds (60 / value) at the point of use; only replaces the
        /// steady-state end of the ramp, so the opening ease-in and the Invasion Level's
        /// <see cref="MaxWorlds.Enemies.DifficultyDirector.SpawnIntervalMultiplier"/> both still
        /// apply on top — unlike <see cref="SpawnInterval"/>, which pins a flat number outright.</summary>
        public static float? RobotProductionPerMinute { get; set; }

        /// <summary>Multiplies every archetype's base health (before the Invasion Level's own
        /// toughening). 1 = the authored default; the panel's "Robot health" knob.</summary>
        public static float? RobotHealthMultiplier { get; set; }

        /// <summary>Minimum spacing (metres) a chasing robot keeps from its nearest neighbours
        /// (MV-321) — the panel's "Robot min spacing" knob. See
        /// <see cref="MaxWorlds.Enemies.EnemySeparation"/> for the authored default and the steering
        /// maths it feeds.</summary>
        public static float? RobotMinSeparation { get; set; }

        // --- weapon/ability backbone (WV-230) ---

        /// <summary>Water Balloon's base cooldown, seconds.</summary>
        public static float? WaterBalloonCooldownSeconds { get; set; }

        /// <summary>Teleport's base cooldown, seconds.</summary>
        public static float? TeleportCooldownSeconds { get; set; }

        /// <summary>Velocity (m/s) each spray hit shoves a robot — a near-zero cosmetic stagger
        /// only (WV-225), not the positional launch it used to be.</summary>
        public static float? SprayKnockback { get; set; }

        /// <summary>Primary weapon energy drain, per second (<see cref="MaxWorlds.Combat.BlasterTuning.EnergyPerSecond"/>).
        /// The WEAPONS settings tab knob for MV-319 — the authored base is the number this overrides.</summary>
        public static float? PrimaryDepletionRate { get; set; }

        // --- ability effects (WV-231) ---

        /// <summary>Water Balloon's splash damage as a percentage of the target's own max health.</summary>
        public static float? WaterBalloonDamagePct { get; set; }

        /// <summary>How long a Water Balloon splash halts the robots it hits, seconds.</summary>
        public static float? WaterBalloonStopDurationSeconds { get; set; }

        /// <summary>Fraction each Speed ability level adds to Max's walk speed.</summary>
        public static float? SpeedMultiplierPerLevel { get; set; }

        /// <summary>Water Balloon's throw distance at Level 1, metres (WV-234, spec §9
        /// <c>waterBalloonBaseDistance</c>) — was an authored-only constant until now.</summary>
        public static float? WaterBalloonBaseDistance { get; set; }

        /// <summary>Extra Water Balloon throw distance per level beyond L1 (<c>waterBalloonDistancePerLevel</c>).</summary>
        public static float? WaterBalloonDistancePerLevel { get; set; }

        /// <summary>Water Balloon splash radius as a multiple of the large robot's own footprint
        /// radius, at Splash Area track Level 1 (<c>waterBalloonSplashMult</c>).</summary>
        public static float? WaterBalloonSplashMult { get; set; }

        /// <summary>Fraction each Splash Area track level above 1 widens the Water Balloon splash
        /// radius (MV-370).</summary>
        public static float? WaterBalloonSplashAreaPerLevel { get; set; }

        /// <summary>Fraction each Repeat Fire track level cuts the Water Balloon's throw cooldown
        /// (MV-370).</summary>
        public static float? WaterBalloonRepeatFirePerLevel { get; set; }

        /// <summary>Teleport's blink distance at Level 1, metres (MV-292).</summary>
        public static float? TeleportBaseDistance { get; set; }

        /// <summary>Extra Teleport blink distance at its Level 2 cap (MV-292).</summary>
        public static float? TeleportDistancePerLevel { get; set; }

        /// <summary>Force Field's absorb cap at Level 1, damage (MV-361).</summary>
        public static float? ForceFieldAbsorbCap { get; set; }

        /// <summary>Extra Force Field absorb cap each level beyond L1 adds (MV-361).</summary>
        public static float? ForceFieldAbsorbCapPerLevel { get; set; }

        /// <summary>Force Field's base cooldown, seconds, before any Weapon Cooldown reduction (MV-361).</summary>
        public static float? ForceFieldCooldownSeconds { get; set; }

        /// <summary>Force Field's bubble radius, metres (MV-361).</summary>
        public static float? ForceFieldRadius { get; set; }

        /// <summary>Power cells Force Field spends on activation (MV-361).</summary>
        public static float? ForceFieldActivationCost { get; set; }

        /// <summary>MV-1604 ZERO POINT override: Radius (null = the RIG-derived value).</summary>
        public static float? ZeroPointRadius { get; set; }

        /// <summary>MV-1604 ZERO POINT override: DamagePct (null = the RIG-derived value).</summary>
        public static float? ZeroPointDamagePct { get; set; }

        /// <summary>MV-1604 ZERO POINT override: StunSeconds (null = the RIG-derived value).</summary>
        public static float? ZeroPointStunSeconds { get; set; }

        /// <summary>MV-1604 ZERO POINT override: RechargeSeconds (null = the RIG-derived value).</summary>
        public static float? ZeroPointRechargeSeconds { get; set; }

        /// <summary>Damage the level-3 Force Field pop deals to everything touching the bubble (MV-361).</summary>
        public static float? ForceFieldPopDamage { get; set; }

        /// <summary>Outward knockback speed, m/s, the level-3 Force Field pop applies (MV-361).</summary>
        public static float? ForceFieldPopKnockbackSpeed { get; set; }

        // --- Force Field shimmer shader (MV-455) — mirrors ForceFieldShield.shader's own
        // Properties block 1:1 so the Settings panel's Feel-tab sliders and the shader's compiled-
        // in defaults never drift apart; see that shader's file header for the maths each one
        // feeds. ---

        /// <summary>Fresnel exponent for the rim (<c>_RimPower</c>).</summary>
        public static float? ForceFieldRimPower { get; set; }

        /// <summary>Fresnel rim brightness multiplier (<c>_RimStrength</c>).</summary>
        public static float? ForceFieldRimStrength { get; set; }

        /// <summary>Travelling shimmer band's sweeps per second (<c>_ShimmerBandSpeed</c>).</summary>
        public static float? ForceFieldShimmerBandSpeed { get; set; }

        /// <summary>Travelling shimmer band's width, as a fraction of the sweep axis (<c>_ShimmerBandWidth</c>).</summary>
        public static float? ForceFieldShimmerBandWidth { get; set; }

        /// <summary>Hard ceiling on the dome's BODY alpha, away from the rim (<c>_AlphaCeiling</c>).</summary>
        public static float? ForceFieldAlphaCeiling { get; set; }

        /// <summary>Dev-tuning affordance (MV-455), stored 0/1 like <see cref="GateRequiresClear"/>:
        /// while &gt;= 0.5, an active bubble refills instead of popping when its absorb cap hits
        /// zero, so Lee can leave the shield raised indefinitely while dialling the sliders above
        /// instead of re-triggering it after every hit. See <see cref="MaxWorlds.Weapons.PlayerAbilities"/>.</summary>
        public static float? ForceFieldHoldUp { get; set; }

        // --- robot composition/accumulation (WV-234, spec §1-2/§9) — settings only for now, ready
        // for WV-222/223/224 (the gated-arena + robot-accumulation tickets) to spend. ---

        /// <summary>Large robots roaming Area 1 at run start (<c>startLargeCount</c>).</summary>
        public static float? StartLargeCount { get; set; }

        /// <summary>Small robots roaming Area 1 at run start (<c>startSmallCount</c>).</summary>
        public static float? StartSmallCount { get; set; }

        /// <summary>Percent population growth per area, compounding (<c>areaGrowthPct</c>).</summary>
        public static float? AreaGrowthPct { get; set; }

        /// <summary>Base large:small population ratio at Area 1 (<c>largeToSmallRatio</c>).</summary>
        public static float? LargeToSmallRatio { get; set; }

        /// <summary>How much the large share of the population drifts upward per area
        /// (<c>largeShareDriftPerArea</c>).</summary>
        public static float? LargeShareDriftPerArea { get; set; }

        /// <summary>Concurrent robots on screen, field-wide (<c>maxActiveRobots</c>).</summary>
        public static float? MaxActiveRobots { get; set; }

        /// <summary>The one field-wide live-robot budget every spawn AND placement path shares
        /// (MV-612) — see <see cref="MaxWorlds.Enemies.RobotCompositionTuning.DefaultGlobalRobotBudget"/>
        /// for the authored default and why it's set where it is. Unlike <see cref="MaxActiveRobots"/>
        /// (a PER-AREA concurrent cap), this bounds the TOTAL live count across every area and every
        /// factory shed at once.</summary>
        public static float? GlobalRobotBudget { get; set; }

        /// <summary>Per-area robot-HP multiplier, on top of the base archetype HP
        /// (<c>robotHpPerAreaMult</c>).</summary>
        public static float? RobotHpPerAreaMult { get; set; }

        /// <summary>The area the Heavy tier starts appearing in (<c>heavyIntroArea</c>).</summary>
        public static float? HeavyIntroArea { get; set; }

        /// <summary>The area the Brute tier starts appearing in (<c>bruteIntroArea</c>).</summary>
        public static float? BruteIntroArea { get; set; }

        /// <summary>Percent of large slots a tough tier (Heavy/Brute) substitutes for once
        /// introduced (<c>toughSubstitutionPct</c>).</summary>
        public static float? ToughSubstitutionPct { get; set; }

        /// <summary>Seconds between contact-damage ticks for Bruiser/Heavy/Brute while touching Max
        /// (MV-428) — these kinds no longer lunge, so this is the per-robot cooldown that stands in
        /// for it. The Settings FEEL tab's "Contact cooldown" knob.</summary>
        public static float? ContactDamageCooldown { get; set; }

        /// <summary>MV-1543: the most Max can lose in any rolling 1 s, as a percent of his max HP.</summary>
        public static float? DamageCapPercentPerSecond { get; set; }
        /// <summary>MV-1568: sludge damage to Max, percent of his current max HP per second (default 4).</summary>
        public static float? SludgePercentOfMaxPerSecond { get; set; }
        /// <summary>MV-1563: the speed (m/s) at which Max can shove a robot he walks into.</summary>
        public static float? RobotPushSpeed { get; set; }
        /// <summary>MV-1563: health Max pays while shoving a robot, percent of max HP per second.</summary>
        public static float? RobotPushDamagePercentPerSecond { get; set; }
        /// <summary>MV-1543: LAST STAND opens when health first falls below this fraction of max.</summary>
        public static float? LastStandThreshold { get; set; }
        /// <summary>MV-1543: damage multiplier while LAST STAND is open.</summary>
        public static float? LastStandDamageMultiplier { get; set; }
        /// <summary>MV-1543: seconds LAST STAND stays open.</summary>
        public static float? LastStandSeconds { get; set; }
        /// <summary>MV-1543: health fraction Max must climb back to before LAST STAND re-arms.</summary>
        public static float? LastStandRearm { get; set; }

        /// <summary>How many Rusher/Blinker-kind robots may be mid-Telegraph or mid-Lunge at once
        /// (MV-428) — the readability fix's attack-token cap. The Settings ENEMIES tab's "Lunge
        /// token cap" knob.</summary>
        public static float? LungeTokenCap { get; set; }

        // --- World & Difficulty Framework dials (MV-269/270, Confluence MVW 34439170 §8) — the
        // level-config's own high-leverage levers. Read live by WorldConfig.SolveComposition /
        // WorldToughnessCurve.ToEngineCurve, so a moved slider retunes composition from the next
        // area filled on, the same Or() idiom as every other knob. ---

        /// <summary>Overrides the loaded world's <c>dials.baseThreat</c>.</summary>
        public static float? WorldBaseThreat { get; set; }

        /// <summary>Overrides the loaded world's <c>dials.threatGrowth</c>.</summary>
        public static float? WorldThreatGrowth { get; set; }

        /// <summary>MV-1661: overrides the loaded world's <c>dials.threatRampEnd</c> - the challenge ramp
        /// ceiling the Area Threat multipliers climb to by the world's last area.</summary>
        public static float? ThreatRampEnd { get; set; }

        /// <summary>MV-1661: overrides the loaded world's <c>dials.threatDamageRampEnd</c> - the ramp ceiling on
        /// robot DAMAGE (default 1.0: damage only keeps pace with Max's effective health).</summary>
        public static float? ThreatDamageRampEnd { get; set; }

        /// <summary>Overrides the loaded world's <c>dials.toughnessCurve.heavyFromArea</c>.</summary>
        public static float? WorldHeavyFromArea { get; set; }

        /// <summary>Overrides the loaded world's <c>dials.toughnessCurve.bruteFromArea</c>.</summary>
        public static float? WorldBruteFromArea { get; set; }

        /// <summary>Overrides the loaded world's <c>dials.toughnessCurve.tankShareEnd</c>.</summary>
        public static float? WorldTankShareEnd { get; set; }

        /// <summary>Power cells a large-robot kill drops, guaranteed (WV-226, spec §5/§9
        /// <c>cellsPerLargeKill</c>) — small robots drop nothing at all, so this is combat's only
        /// cell source.</summary>
        public static float? CellsPerLargeKill { get; set; }

        /// <summary>How many Power Cells (MV-672's new secondary currency) drop for every Parts pickup
        /// dropped — overrides <see cref="MaxWorlds.Pickups.CellEconomyTuning.DefaultPowerCellDropRatio"/>.
        /// Read live by <see cref="MaxWorlds.Pickups.PickupDirector"/>'s fractional accumulator, so a
        /// moved slider changes the very next kill's drop math.</summary>
        public static float? PowerCellDropRatio { get; set; }

        /// <summary>World 3's per-area parts-faucet multiplier (MV-1029) — overrides
        /// <see cref="MaxWorlds.Pickups.CellEconomyTuning.DefaultReefPartsMultiplier"/>. Read live by
        /// <see cref="MaxWorlds.Pickups.CellEconomyTuning.WorldPartsMultiplier"/>, so a moved slider
        /// changes the very next World 3 large kill's drop math. World 1/2 never read this.</summary>
        public static float? ReefPartsMultiplier { get; set; }

        // --- gated arena (WV-234, spec §1/§9) ---

        /// <summary>Sustained primary fire, seconds, to break a gate (<c>gateBreakSeconds</c>).</summary>
        public static float? GateBreakSeconds { get; set; }

        /// <summary>Whether a gate requires its room cleared of robots before it can be attacked
        /// (<c>gateRequiresClear</c>) — stored as 0/1, a boolean has no other slider shape in this
        /// panel (YT-205's piecewise mapping still centres correctly at Default==Min==0).</summary>
        public static float? GateRequiresClear { get; set; }

        // --- Mobile URP tier GPU-bandwidth knobs (MV-662) — applied LIVE to the active
        // UniversalRenderPipelineAsset via MaxWorlds.Rendering.MobileRenderTuning, so Lee can bisect
        // the iOS thermal issue on-device without a rebuild. See that class for the authored
        // defaults, mirrored from Assets/Settings/Mobile_RPAsset.asset. ---

        /// <summary>Render scale on the active URP asset (<c>renderScale</c>).</summary>
        public static float? MobileRenderScale { get; set; }

        /// <summary>Shadow draw distance on the active URP asset, metres (<c>shadowDistance</c>).</summary>
        public static float? MobileShadowDistance { get; set; }

        /// <summary>Whether soft shadows are enabled on the active URP asset
        /// (<c>supportsSoftShadows</c>) — stored as 0/1, same idiom as <see cref="GateRequiresClear"/>.</summary>
        public static float? MobileSoftShadows { get; set; }

        /// <summary>Master volume for every synthesised sound effect (MV-1007), 0..1 — the Settings
        /// panel's "SFX volume" knob. Default <see cref="MaxWorlds.Audio.SfxDirector.DefaultSfxVolume"/> (0.8).</summary>
        public static float? SfxVolume { get; set; }

        /// <summary>Master volume for the procedural music loop (MV-1008), 0..1 — the Settings panel's
        /// "Music volume" knob, beside <see cref="SfxVolume"/>. Default
        /// <see cref="MaxWorlds.Audio.MusicDirector.DefaultMusicVolume"/> (0.5).</summary>
        public static float? MusicVolume { get; set; }

        /// <summary>MV-1437: the Settings SOUND tab's "Ambience volume" knob (0..1, default 0.5).</summary>
        public static float? AmbienceVolume { get; set; }

        /// <summary>Bitmask of muted SFX cues, ordinals 0-23 (MV-1009): bit <c>1 &lt;&lt; (int)cue</c>
        /// set means that cue is OFF. Default 0 (every cue ON) — a float's mantissa only represents
        /// integers exactly up to 2^24, so this covers ordinals 0-23 and
        /// <see cref="MutedSfxCuesMaskHigh"/> (MV-1237) covers the rest. See
        /// <see cref="MaxWorlds.Audio.SfxDirector.IsCueMuted"/>.</summary>
        public static float? MutedSfxCuesMask { get; set; }

        /// <summary>MV-1237: the muted-cue bitmask's overflow half — bit <c>1 &lt;&lt; (ordinal - 24)</c>
        /// for every <see cref="MaxWorlds.Audio.SfxCueLibrary.Cue"/> ordinal 24 and up. Needed once the
        /// Mothership's own cues pushed the cue count past 32 (<see cref="MutedSfxCuesMask"/> alone
        /// can address only ordinals 0-31 before <c>1 &lt;&lt; (int)cue</c> wraps and collides with a
        /// low cue, and only 0-23 before it loses float-exact precision) — a second mask, not a wider
        /// int, keeps every existing player's saved low-mask bits valid as-is.</summary>
        public static float? MutedSfxCuesMaskHigh { get; set; }

        /// <summary>Music on/off (MV-1009), 0/1 like <see cref="GateRequiresClear"/>. Default 1 (on) —
        /// the Settings panel's SOUND-tab Music toggle, beside <see cref="MusicVolume"/>.</summary>
        public static float? MusicOn { get; set; }

        /// <summary>Ambience bed on/off (MV-1467), 0/1, default 1.</summary>
        public static float? AmbienceOn { get; set; }

        /// <summary>Master "All sound" switch (MV-1467), 0/1, default 1. OFF = AudioListener.volume 0.</summary>
        public static float? AllSoundOn { get; set; }

        // --- ORBITAL (MV-1344) — the light-missile spiral shooter's test knobs. Each one is read live
        // through MaxWorlds.Enemies.OrbitalTuning, so a moved slider affects live missiles and robots at
        // once. Authored defaults live on OrbitalTuning, not here. ---

        public static float? OrbitalMissileSpeed { get; set; }

        public static float? OrbitalTurnAtLaunch { get; set; }

        public static float? OrbitalTurnGrowth { get; set; }

        public static float? OrbitalLife { get; set; }

        public static float? OrbitalFireInterval { get; set; }

        public static float? OrbitalMaxInFlight { get; set; }

        public static float? OrbitalOuterAngle { get; set; }

        public static float? OrbitalInnerAngle { get; set; }

        public static float? OrbitalDamage { get; set; }
        public static float? OrbitalHitPercent { get; set; }     // MV-1505: x shield radius
        public static float? OrbitalPushRadii { get; set; }     // MV-1505: x shield radius

        public static float? OrbitalTrailSeconds { get; set; }
        public static float? RelayRatePercent { get; set; }     // MV-1508
        public static float? RelayCycleSeconds { get; set; }    // MV-1508
        public static float? TwinNoRelaySeconds { get; set; }   // MV-1508
        public static float? RepairBayRecharge { get; set; }    // MV-1507: seconds

        public static float? OrbitalRobotHp { get; set; }

        /// <summary>MV-1503: seconds ranged robots lose their lock after Max teleports (default 1, 0-3).</summary>
        public static float? TeleportLoseLockSeconds { get; set; }

        /// <summary>
        /// The number gameplay should actually use: the override if the Settings panel has set one,
        /// otherwise the authored value.
        ///
        /// No longer gated on any dev flag (YT-120). The Settings panel is now a real, always-present
        /// feature compiled into every build, so a slider the player moved must take effect — the
        /// whole point of it is to change the game live. Until a slider is touched the override is
        /// null and this returns the authored constant on the first comparison, so a fresh session
        /// still plays exactly as authored and the cost is one HasValue read.
        /// </summary>
        public static float Or(float? over, float authored) =>
            over.HasValue ? over.Value : authored;

        /// <summary>True if any knob has been moved this session. Used by the panel's readout.</summary>
        public static bool AnyOverride =>
            CameraDistance.HasValue || WorldZoomScale.HasValue || CameraPitch.HasValue || PlayerMoveSpeed.HasValue || RobotMoveSpeedMultiplier.HasValue ||
            SpawnInterval.HasValue ||
            BossMoveSpeed.HasValue || PlayerMaxHealth.HasValue ||
            FactoryHealth.HasValue || BossHealth.HasValue ||
            BossVolleyInterval.HasValue || BossAddsPerVolley.HasValue || BossMaxAdds.HasValue ||
            BossVolleyWindup.HasValue ||
            HydroBurstSeconds.HasValue || HydroBurstCooldown.HasValue || PowerCellCapacity.HasValue ||
            NozzleConeMultiplier.HasValue || PowerNozzleRange.HasValue || RangeExtenderBonus.HasValue ||
            WideBoreConeMultiplier.HasValue || HarnessCapacity.HasValue || AccelSpeed.HasValue ||
            EscalationStart.HasValue || EscalationRate.HasValue || EscalationPerShedBump.HasValue ||
            EscalationMax.HasValue || RunLengthSeconds.HasValue ||
            DeathSurgeBurstSize.HasValue || DeathSurgeEliteChance.HasValue ||
            StartingRobots.HasValue || RobotProductionPerMinute.HasValue || RobotHealthMultiplier.HasValue ||
            RobotMinSeparation.HasValue ||
            WaterBalloonCooldownSeconds.HasValue ||
            TeleportCooldownSeconds.HasValue ||
            SprayKnockback.HasValue || PrimaryDepletionRate.HasValue ||
            WaterBalloonDamagePct.HasValue || WaterBalloonStopDurationSeconds.HasValue ||
            SpeedMultiplierPerLevel.HasValue ||
            WaterBalloonBaseDistance.HasValue || WaterBalloonDistancePerLevel.HasValue ||
            WaterBalloonSplashMult.HasValue || WaterBalloonSplashAreaPerLevel.HasValue ||
            WaterBalloonRepeatFirePerLevel.HasValue ||
            TeleportBaseDistance.HasValue || TeleportDistancePerLevel.HasValue ||
            ForceFieldAbsorbCap.HasValue || ForceFieldAbsorbCapPerLevel.HasValue ||
            ForceFieldCooldownSeconds.HasValue || ForceFieldRadius.HasValue ||
            ForceFieldActivationCost.HasValue || ForceFieldPopDamage.HasValue ||
            ZeroPointRadius.HasValue || ZeroPointDamagePct.HasValue || ZeroPointStunSeconds.HasValue || ZeroPointRechargeSeconds.HasValue ||
            ForceFieldPopKnockbackSpeed.HasValue ||
            ForceFieldRimPower.HasValue || ForceFieldRimStrength.HasValue ||
            ForceFieldShimmerBandSpeed.HasValue || ForceFieldShimmerBandWidth.HasValue ||
            ForceFieldAlphaCeiling.HasValue || ForceFieldHoldUp.HasValue ||
            StartLargeCount.HasValue || StartSmallCount.HasValue || AreaGrowthPct.HasValue ||
            LargeToSmallRatio.HasValue || LargeShareDriftPerArea.HasValue || MaxActiveRobots.HasValue ||
            GlobalRobotBudget.HasValue ||
            RobotHpPerAreaMult.HasValue || HeavyIntroArea.HasValue || BruteIntroArea.HasValue ||
            ToughSubstitutionPct.HasValue || CellsPerLargeKill.HasValue || PowerCellDropRatio.HasValue ||
            ReefPartsMultiplier.HasValue ||
            GateBreakSeconds.HasValue || GateRequiresClear.HasValue ||
            WorldBaseThreat.HasValue || WorldThreatGrowth.HasValue || ThreatRampEnd.HasValue || ThreatDamageRampEnd.HasValue || WorldHeavyFromArea.HasValue ||
            WorldBruteFromArea.HasValue || WorldTankShareEnd.HasValue ||
            ContactDamageCooldown.HasValue || LungeTokenCap.HasValue ||
            DamageCapPercentPerSecond.HasValue || SludgePercentOfMaxPerSecond.HasValue || RobotPushSpeed.HasValue || RobotPushDamagePercentPerSecond.HasValue || LastStandThreshold.HasValue || LastStandDamageMultiplier.HasValue ||
            LastStandSeconds.HasValue || LastStandRearm.HasValue ||
            MobileRenderScale.HasValue || MobileShadowDistance.HasValue || MobileSoftShadows.HasValue ||
            SfxVolume.HasValue || MusicVolume.HasValue || AmbienceVolume.HasValue ||
            MutedSfxCuesMask.HasValue || MutedSfxCuesMaskHigh.HasValue || MusicOn.HasValue || AmbienceOn.HasValue || AllSoundOn.HasValue ||
            OrbitalMissileSpeed.HasValue ||
            OrbitalTurnAtLaunch.HasValue ||
            OrbitalTurnGrowth.HasValue ||
            OrbitalLife.HasValue ||
            OrbitalFireInterval.HasValue ||
            OrbitalMaxInFlight.HasValue ||
            OrbitalOuterAngle.HasValue ||
            OrbitalInnerAngle.HasValue ||
            OrbitalDamage.HasValue ||
            OrbitalHitPercent.HasValue ||
            OrbitalPushRadii.HasValue ||
            OrbitalTrailSeconds.HasValue ||
            RelayRatePercent.HasValue || RelayCycleSeconds.HasValue || TwinNoRelaySeconds.HasValue ||
            RepairBayRecharge.HasValue ||
            OrbitalRobotHp.HasValue ||
            TeleportLoseLockSeconds.HasValue;

        /// <summary>Drop every override, back to the authored numbers.</summary>
        public static void Reset()
        {
            CameraDistance = null;
            WorldZoomScale = null;
            CameraPitch = null;
            PlayerMoveSpeed = null;
            RobotMoveSpeedMultiplier = null;
            SpawnInterval = null;
            BossMoveSpeed = null;
            PlayerMaxHealth = null;
            FactoryHealth = null;
            BossHealth = null;
            BossVolleyInterval = null;
            BossAddsPerVolley = null;
            BossMaxAdds = null;
            BossVolleyWindup = null;
            HydroBurstSeconds = null;
            HydroBurstCooldown = null;
            PowerCellCapacity = null;
            NozzleConeMultiplier = null;
            PowerNozzleRange = null;
            RangeExtenderBonus = null;
            WideBoreConeMultiplier = null;
            HarnessCapacity = null;
            AccelSpeed = null;
            EscalationStart = null;
            EscalationRate = null;
            EscalationPerShedBump = null;
            EscalationMax = null;
            RunLengthSeconds = null;
            DeathSurgeBurstSize = null;
            DeathSurgeEliteChance = null;
            StartingRobots = null;
            RobotProductionPerMinute = null;
            RobotHealthMultiplier = null;
            RobotMinSeparation = null;
            WaterBalloonCooldownSeconds = null;
            TeleportCooldownSeconds = null;
            SprayKnockback = null;
            PrimaryDepletionRate = null;
            WaterBalloonDamagePct = null;
            WaterBalloonStopDurationSeconds = null;
            SpeedMultiplierPerLevel = null;
            WaterBalloonBaseDistance = null;
            WaterBalloonDistancePerLevel = null;
            WaterBalloonSplashMult = null;
            WaterBalloonSplashAreaPerLevel = null;
            WaterBalloonRepeatFirePerLevel = null;
            TeleportBaseDistance = null;
            TeleportDistancePerLevel = null;
            ForceFieldAbsorbCap = null;
            ForceFieldAbsorbCapPerLevel = null;
            ForceFieldCooldownSeconds = null;
            ForceFieldRadius = null;
            ForceFieldActivationCost = null;
            ZeroPointRadius = null;
            ZeroPointDamagePct = null;
            ZeroPointStunSeconds = null;
            ZeroPointRechargeSeconds = null;
            ForceFieldPopDamage = null;
            ForceFieldPopKnockbackSpeed = null;
            ForceFieldRimPower = null;
            ForceFieldRimStrength = null;
            ForceFieldShimmerBandSpeed = null;
            ForceFieldShimmerBandWidth = null;
            ForceFieldAlphaCeiling = null;
            ForceFieldHoldUp = null;
            StartLargeCount = null;
            StartSmallCount = null;
            AreaGrowthPct = null;
            LargeToSmallRatio = null;
            LargeShareDriftPerArea = null;
            MaxActiveRobots = null;
            GlobalRobotBudget = null;
            RobotHpPerAreaMult = null;
            HeavyIntroArea = null;
            BruteIntroArea = null;
            ToughSubstitutionPct = null;
            CellsPerLargeKill = null;
            PowerCellDropRatio = null;
            ReefPartsMultiplier = null;
            GateBreakSeconds = null;
            GateRequiresClear = null;
            WorldBaseThreat = null;
            WorldThreatGrowth = null;
            ThreatRampEnd = null;
            ThreatDamageRampEnd = null;
            WorldHeavyFromArea = null;
            WorldBruteFromArea = null;
            WorldTankShareEnd = null;
            ContactDamageCooldown = null;
            DamageCapPercentPerSecond = null;
            SludgePercentOfMaxPerSecond = null;
            RobotPushSpeed = null;
            RobotPushDamagePercentPerSecond = null;
            LastStandThreshold = null;
            LastStandDamageMultiplier = null;
            LastStandSeconds = null;
            LastStandRearm = null;
            LungeTokenCap = null;
            MobileRenderScale = null;
            MobileShadowDistance = null;
            MobileSoftShadows = null;
            SfxVolume = null;
            MusicVolume = null;
            AmbienceVolume = null;
            MutedSfxCuesMask = null;
            MutedSfxCuesMaskHigh = null;
            MusicOn = null;
            AmbienceOn = null;
            AllSoundOn = null;
            OrbitalMissileSpeed = null;
            OrbitalTurnAtLaunch = null;
            OrbitalTurnGrowth = null;
            OrbitalLife = null;
            OrbitalFireInterval = null;
            OrbitalMaxInFlight = null;
            OrbitalOuterAngle = null;
            OrbitalInnerAngle = null;
            OrbitalDamage = null;
            OrbitalHitPercent = null;
            OrbitalPushRadii = null;
            OrbitalTrailSeconds = null;
            RelayRatePercent = null; RelayCycleSeconds = null; TwinNoRelaySeconds = null;
            RepairBayRecharge = null;
            OrbitalRobotHp = null;
            TeleportLoseLockSeconds = null;
        }

        // ------------------------------------------------------------------ persistence (YT-201)

        private const string PrefsPrefix = "DevTuning.";
        // Distinguishes "never saved" from "saved with every knob back at its authored default" —
        // the latter is a real, deliberate save (e.g. after Reset then Save) and must still load.
        private const string SavedMarkerKey = PrefsPrefix + "Saved";
        private const string LegacyRobotMoveSpeedKey = PrefsPrefix + "RobotMoveSpeed";   // MV-1475: absolute m/s, retired

        /// <summary>Every override paired with its PlayerPrefs key, so Save/Load/Clear share one
        /// loop instead of thirty-three near-identical lines apiece.</summary>
        private static readonly (string Key, Func<float?> Get, Action<float?> Set)[] Persisted =
        {
            (PrefsPrefix + nameof(CameraDistance), () => CameraDistance, v => CameraDistance = v),
            (PrefsPrefix + nameof(WorldZoomScale), () => WorldZoomScale, v => WorldZoomScale = v),
            (PrefsPrefix + nameof(PlayerMoveSpeed), () => PlayerMoveSpeed, v => PlayerMoveSpeed = v),
            (PrefsPrefix + nameof(RobotMoveSpeedMultiplier), () => RobotMoveSpeedMultiplier, v => RobotMoveSpeedMultiplier = v),
            (PrefsPrefix + nameof(SpawnInterval), () => SpawnInterval, v => SpawnInterval = v),
            (PrefsPrefix + nameof(BossMoveSpeed), () => BossMoveSpeed, v => BossMoveSpeed = v),
            (PrefsPrefix + nameof(PlayerMaxHealth), () => PlayerMaxHealth, v => PlayerMaxHealth = v),
            (PrefsPrefix + nameof(FactoryHealth), () => FactoryHealth, v => FactoryHealth = v),
            (PrefsPrefix + nameof(BossHealth), () => BossHealth, v => BossHealth = v),
            (PrefsPrefix + nameof(BossVolleyInterval), () => BossVolleyInterval, v => BossVolleyInterval = v),
            (PrefsPrefix + nameof(BossAddsPerVolley), () => BossAddsPerVolley, v => BossAddsPerVolley = v),
            (PrefsPrefix + nameof(BossMaxAdds), () => BossMaxAdds, v => BossMaxAdds = v),
            (PrefsPrefix + nameof(BossVolleyWindup), () => BossVolleyWindup, v => BossVolleyWindup = v),
            (PrefsPrefix + nameof(HydroBurstSeconds), () => HydroBurstSeconds, v => HydroBurstSeconds = v),
            (PrefsPrefix + nameof(HydroBurstCooldown), () => HydroBurstCooldown, v => HydroBurstCooldown = v),
            (PrefsPrefix + nameof(PowerCellCapacity), () => PowerCellCapacity, v => PowerCellCapacity = v),
            (PrefsPrefix + nameof(NozzleConeMultiplier), () => NozzleConeMultiplier, v => NozzleConeMultiplier = v),
            (PrefsPrefix + nameof(PowerNozzleRange), () => PowerNozzleRange, v => PowerNozzleRange = v),
            (PrefsPrefix + nameof(RangeExtenderBonus), () => RangeExtenderBonus, v => RangeExtenderBonus = v),
            (PrefsPrefix + nameof(WideBoreConeMultiplier), () => WideBoreConeMultiplier, v => WideBoreConeMultiplier = v),
            (PrefsPrefix + nameof(HarnessCapacity), () => HarnessCapacity, v => HarnessCapacity = v),
            (PrefsPrefix + nameof(AccelSpeed), () => AccelSpeed, v => AccelSpeed = v),
            (PrefsPrefix + nameof(EscalationStart), () => EscalationStart, v => EscalationStart = v),
            (PrefsPrefix + nameof(EscalationRate), () => EscalationRate, v => EscalationRate = v),
            (PrefsPrefix + nameof(EscalationPerShedBump), () => EscalationPerShedBump, v => EscalationPerShedBump = v),
            (PrefsPrefix + nameof(EscalationMax), () => EscalationMax, v => EscalationMax = v),
            (PrefsPrefix + nameof(RunLengthSeconds), () => RunLengthSeconds, v => RunLengthSeconds = v),
            (PrefsPrefix + nameof(DeathSurgeBurstSize), () => DeathSurgeBurstSize, v => DeathSurgeBurstSize = v),
            (PrefsPrefix + nameof(DeathSurgeEliteChance), () => DeathSurgeEliteChance, v => DeathSurgeEliteChance = v),
            (PrefsPrefix + nameof(StartingRobots), () => StartingRobots, v => StartingRobots = v),
            (PrefsPrefix + nameof(RobotProductionPerMinute), () => RobotProductionPerMinute, v => RobotProductionPerMinute = v),
            (PrefsPrefix + nameof(RobotHealthMultiplier), () => RobotHealthMultiplier, v => RobotHealthMultiplier = v),
            (PrefsPrefix + nameof(RobotMinSeparation), () => RobotMinSeparation, v => RobotMinSeparation = v),
            (PrefsPrefix + nameof(WaterBalloonCooldownSeconds), () => WaterBalloonCooldownSeconds, v => WaterBalloonCooldownSeconds = v),
            (PrefsPrefix + nameof(TeleportCooldownSeconds), () => TeleportCooldownSeconds, v => TeleportCooldownSeconds = v),
            (PrefsPrefix + nameof(SprayKnockback), () => SprayKnockback, v => SprayKnockback = v),
            (PrefsPrefix + nameof(PrimaryDepletionRate), () => PrimaryDepletionRate, v => PrimaryDepletionRate = v),
            (PrefsPrefix + nameof(WaterBalloonDamagePct), () => WaterBalloonDamagePct, v => WaterBalloonDamagePct = v),
            (PrefsPrefix + nameof(WaterBalloonStopDurationSeconds), () => WaterBalloonStopDurationSeconds, v => WaterBalloonStopDurationSeconds = v),
            (PrefsPrefix + nameof(SpeedMultiplierPerLevel), () => SpeedMultiplierPerLevel, v => SpeedMultiplierPerLevel = v),
            (PrefsPrefix + nameof(WaterBalloonBaseDistance), () => WaterBalloonBaseDistance, v => WaterBalloonBaseDistance = v),
            (PrefsPrefix + nameof(WaterBalloonDistancePerLevel), () => WaterBalloonDistancePerLevel, v => WaterBalloonDistancePerLevel = v),
            (PrefsPrefix + nameof(WaterBalloonSplashMult), () => WaterBalloonSplashMult, v => WaterBalloonSplashMult = v),
            (PrefsPrefix + nameof(WaterBalloonSplashAreaPerLevel), () => WaterBalloonSplashAreaPerLevel, v => WaterBalloonSplashAreaPerLevel = v),
            (PrefsPrefix + nameof(WaterBalloonRepeatFirePerLevel), () => WaterBalloonRepeatFirePerLevel, v => WaterBalloonRepeatFirePerLevel = v),
            (PrefsPrefix + nameof(TeleportBaseDistance), () => TeleportBaseDistance, v => TeleportBaseDistance = v),
            (PrefsPrefix + nameof(TeleportDistancePerLevel), () => TeleportDistancePerLevel, v => TeleportDistancePerLevel = v),
            (PrefsPrefix + nameof(ForceFieldAbsorbCap), () => ForceFieldAbsorbCap, v => ForceFieldAbsorbCap = v),
            (PrefsPrefix + nameof(ForceFieldAbsorbCapPerLevel), () => ForceFieldAbsorbCapPerLevel, v => ForceFieldAbsorbCapPerLevel = v),
            (PrefsPrefix + nameof(ForceFieldCooldownSeconds), () => ForceFieldCooldownSeconds, v => ForceFieldCooldownSeconds = v),
            (PrefsPrefix + nameof(ForceFieldRadius), () => ForceFieldRadius, v => ForceFieldRadius = v),
            (PrefsPrefix + nameof(ForceFieldActivationCost), () => ForceFieldActivationCost, v => ForceFieldActivationCost = v),
            (PrefsPrefix + nameof(ZeroPointRadius), () => ZeroPointRadius, v => ZeroPointRadius = v),
            (PrefsPrefix + nameof(ZeroPointDamagePct), () => ZeroPointDamagePct, v => ZeroPointDamagePct = v),
            (PrefsPrefix + nameof(ZeroPointStunSeconds), () => ZeroPointStunSeconds, v => ZeroPointStunSeconds = v),
            (PrefsPrefix + nameof(ZeroPointRechargeSeconds), () => ZeroPointRechargeSeconds, v => ZeroPointRechargeSeconds = v),
            (PrefsPrefix + nameof(ForceFieldPopDamage), () => ForceFieldPopDamage, v => ForceFieldPopDamage = v),
            (PrefsPrefix + nameof(ForceFieldPopKnockbackSpeed), () => ForceFieldPopKnockbackSpeed, v => ForceFieldPopKnockbackSpeed = v),
            (PrefsPrefix + nameof(ForceFieldRimPower), () => ForceFieldRimPower, v => ForceFieldRimPower = v),
            (PrefsPrefix + nameof(ForceFieldRimStrength), () => ForceFieldRimStrength, v => ForceFieldRimStrength = v),
            (PrefsPrefix + nameof(ForceFieldShimmerBandSpeed), () => ForceFieldShimmerBandSpeed, v => ForceFieldShimmerBandSpeed = v),
            (PrefsPrefix + nameof(ForceFieldShimmerBandWidth), () => ForceFieldShimmerBandWidth, v => ForceFieldShimmerBandWidth = v),
            (PrefsPrefix + nameof(ForceFieldAlphaCeiling), () => ForceFieldAlphaCeiling, v => ForceFieldAlphaCeiling = v),
            (PrefsPrefix + nameof(ForceFieldHoldUp), () => ForceFieldHoldUp, v => ForceFieldHoldUp = v),
            (PrefsPrefix + nameof(StartLargeCount), () => StartLargeCount, v => StartLargeCount = v),
            (PrefsPrefix + nameof(StartSmallCount), () => StartSmallCount, v => StartSmallCount = v),
            (PrefsPrefix + nameof(AreaGrowthPct), () => AreaGrowthPct, v => AreaGrowthPct = v),
            (PrefsPrefix + nameof(LargeToSmallRatio), () => LargeToSmallRatio, v => LargeToSmallRatio = v),
            (PrefsPrefix + nameof(LargeShareDriftPerArea), () => LargeShareDriftPerArea, v => LargeShareDriftPerArea = v),
            (PrefsPrefix + nameof(MaxActiveRobots), () => MaxActiveRobots, v => MaxActiveRobots = v),
            (PrefsPrefix + nameof(GlobalRobotBudget), () => GlobalRobotBudget, v => GlobalRobotBudget = v),
            (PrefsPrefix + nameof(RobotHpPerAreaMult), () => RobotHpPerAreaMult, v => RobotHpPerAreaMult = v),
            (PrefsPrefix + nameof(HeavyIntroArea), () => HeavyIntroArea, v => HeavyIntroArea = v),
            (PrefsPrefix + nameof(BruteIntroArea), () => BruteIntroArea, v => BruteIntroArea = v),
            (PrefsPrefix + nameof(ToughSubstitutionPct), () => ToughSubstitutionPct, v => ToughSubstitutionPct = v),
            (PrefsPrefix + nameof(CellsPerLargeKill), () => CellsPerLargeKill, v => CellsPerLargeKill = v),
            (PrefsPrefix + nameof(PowerCellDropRatio), () => PowerCellDropRatio, v => PowerCellDropRatio = v),
            (PrefsPrefix + "World" + "3PartsMultiplier" /* persisted key: unchanged on purpose (MV-1549) */, () => ReefPartsMultiplier, v => ReefPartsMultiplier = v),
            (PrefsPrefix + nameof(GateBreakSeconds), () => GateBreakSeconds, v => GateBreakSeconds = v),
            (PrefsPrefix + nameof(GateRequiresClear), () => GateRequiresClear, v => GateRequiresClear = v),
            (PrefsPrefix + nameof(WorldBaseThreat), () => WorldBaseThreat, v => WorldBaseThreat = v),
            (PrefsPrefix + nameof(WorldThreatGrowth), () => WorldThreatGrowth, v => WorldThreatGrowth = v),
            (PrefsPrefix + nameof(ThreatRampEnd), () => ThreatRampEnd, v => ThreatRampEnd = v),
            (PrefsPrefix + nameof(ThreatDamageRampEnd), () => ThreatDamageRampEnd, v => ThreatDamageRampEnd = v),
            (PrefsPrefix + nameof(WorldHeavyFromArea), () => WorldHeavyFromArea, v => WorldHeavyFromArea = v),
            (PrefsPrefix + nameof(WorldBruteFromArea), () => WorldBruteFromArea, v => WorldBruteFromArea = v),
            (PrefsPrefix + nameof(WorldTankShareEnd), () => WorldTankShareEnd, v => WorldTankShareEnd = v),
            (PrefsPrefix + nameof(ContactDamageCooldown), () => ContactDamageCooldown, v => ContactDamageCooldown = v),
            (PrefsPrefix + nameof(DamageCapPercentPerSecond), () => DamageCapPercentPerSecond, v => DamageCapPercentPerSecond = v),
            (PrefsPrefix + nameof(SludgePercentOfMaxPerSecond), () => SludgePercentOfMaxPerSecond, v => SludgePercentOfMaxPerSecond = v),
            (PrefsPrefix + nameof(RobotPushSpeed), () => RobotPushSpeed, v => RobotPushSpeed = v),
            (PrefsPrefix + nameof(RobotPushDamagePercentPerSecond), () => RobotPushDamagePercentPerSecond, v => RobotPushDamagePercentPerSecond = v),
            (PrefsPrefix + nameof(LastStandThreshold), () => LastStandThreshold, v => LastStandThreshold = v),
            (PrefsPrefix + nameof(LastStandDamageMultiplier), () => LastStandDamageMultiplier, v => LastStandDamageMultiplier = v),
            (PrefsPrefix + nameof(LastStandSeconds), () => LastStandSeconds, v => LastStandSeconds = v),
            (PrefsPrefix + nameof(LastStandRearm), () => LastStandRearm, v => LastStandRearm = v),
            (PrefsPrefix + nameof(LungeTokenCap), () => LungeTokenCap, v => LungeTokenCap = v),
            (PrefsPrefix + nameof(MobileRenderScale), () => MobileRenderScale, v => MobileRenderScale = v),
            (PrefsPrefix + nameof(MobileShadowDistance), () => MobileShadowDistance, v => MobileShadowDistance = v),
            (PrefsPrefix + nameof(MobileSoftShadows), () => MobileSoftShadows, v => MobileSoftShadows = v),
            (PrefsPrefix + nameof(SfxVolume), () => SfxVolume, v => SfxVolume = v),
            (PrefsPrefix + nameof(MusicVolume), () => MusicVolume, v => MusicVolume = v),
            (PrefsPrefix + nameof(AmbienceVolume), () => AmbienceVolume, v => AmbienceVolume = v),
            (PrefsPrefix + nameof(MutedSfxCuesMask), () => MutedSfxCuesMask, v => MutedSfxCuesMask = v),
            (PrefsPrefix + nameof(MutedSfxCuesMaskHigh), () => MutedSfxCuesMaskHigh, v => MutedSfxCuesMaskHigh = v),
            (PrefsPrefix + nameof(MusicOn), () => MusicOn, v => MusicOn = v),
            (PrefsPrefix + nameof(AmbienceOn), () => AmbienceOn, v => AmbienceOn = v),
            (PrefsPrefix + nameof(AllSoundOn), () => AllSoundOn, v => AllSoundOn = v),
            (PrefsPrefix + nameof(OrbitalMissileSpeed), () => OrbitalMissileSpeed, v => OrbitalMissileSpeed = v),
            (PrefsPrefix + nameof(OrbitalTurnAtLaunch), () => OrbitalTurnAtLaunch, v => OrbitalTurnAtLaunch = v),
            (PrefsPrefix + nameof(OrbitalTurnGrowth), () => OrbitalTurnGrowth, v => OrbitalTurnGrowth = v),
            (PrefsPrefix + nameof(OrbitalLife), () => OrbitalLife, v => OrbitalLife = v),
            (PrefsPrefix + nameof(OrbitalFireInterval), () => OrbitalFireInterval, v => OrbitalFireInterval = v),
            (PrefsPrefix + nameof(OrbitalMaxInFlight), () => OrbitalMaxInFlight, v => OrbitalMaxInFlight = v),
            (PrefsPrefix + nameof(OrbitalOuterAngle), () => OrbitalOuterAngle, v => OrbitalOuterAngle = v),
            (PrefsPrefix + nameof(OrbitalInnerAngle), () => OrbitalInnerAngle, v => OrbitalInnerAngle = v),
            (PrefsPrefix + nameof(OrbitalDamage), () => OrbitalDamage, v => OrbitalDamage = v),
            (PrefsPrefix + nameof(OrbitalHitPercent), () => OrbitalHitPercent, v => OrbitalHitPercent = v),
            (PrefsPrefix + nameof(OrbitalPushRadii), () => OrbitalPushRadii, v => OrbitalPushRadii = v),
            (PrefsPrefix + nameof(OrbitalTrailSeconds), () => OrbitalTrailSeconds, v => OrbitalTrailSeconds = v),
            (PrefsPrefix + nameof(RelayRatePercent), () => RelayRatePercent, v => RelayRatePercent = v),
            (PrefsPrefix + nameof(RelayCycleSeconds), () => RelayCycleSeconds, v => RelayCycleSeconds = v),
            (PrefsPrefix + nameof(TwinNoRelaySeconds), () => TwinNoRelaySeconds, v => TwinNoRelaySeconds = v),
            (PrefsPrefix + nameof(RepairBayRecharge), () => RepairBayRecharge, v => RepairBayRecharge = v),
            (PrefsPrefix + nameof(OrbitalRobotHp), () => OrbitalRobotHp, v => OrbitalRobotHp = v),
            (PrefsPrefix + nameof(TeleportLoseLockSeconds), () => TeleportLoseLockSeconds, v => TeleportLoseLockSeconds = v),
        };

        /// <summary>True once a save has actually happened. Lets the panel and tests tell "never
        /// saved" apart from "saved, and every knob happened to be at its authored default".</summary>
        public static bool HasSaved => PlayerPrefs.HasKey(SavedMarkerKey);

        /// <summary>Writes every current override to PlayerPrefs, keyed app-wide rather than to any
        /// save slot — every game, existing saves and brand-new ones, picks it up from the next
        /// launch on.</summary>
        public static void Save()
        {
            foreach (var f in Persisted)
            {
                float? v = f.Get();
                if (v.HasValue) PlayerPrefs.SetFloat(f.Key, v.Value);
                else PlayerPrefs.DeleteKey(f.Key);
            }
            PlayerPrefs.SetInt(SavedMarkerKey, 1);
            PlayerPrefs.Save();
        }

        /// <summary>Applies whatever was last saved on top of the current overrides. Runs
        /// automatically before any scene loads (see <see cref="ApplyOnLaunch"/>); exposed publicly
        /// so a test can simulate a relaunch without actually restarting the process.</summary>
        public static void LoadSaved()
        {
            if (!HasSaved) return;
            // MV-1475: "DevTuning.RobotMoveSpeed" used to persist ONE absolute m/s that replaced every
            // kind's speed; it is now a multiplier under a new key, so drop any stale absolute value.
            PlayerPrefs.DeleteKey(LegacyRobotMoveSpeedKey);
            foreach (var f in Persisted)
                if (PlayerPrefs.HasKey(f.Key)) f.Set(PlayerPrefs.GetFloat(f.Key));
        }

        /// <summary>Drops the persisted set entirely. The panel's "Reset to defaults" calls this
        /// too, so a relaunch after a reset doesn't quietly bring the old saved numbers back.</summary>
        public static void ClearSaved()
        {
            foreach (var f in Persisted) PlayerPrefs.DeleteKey(f.Key);
            PlayerPrefs.DeleteKey(LegacyRobotMoveSpeedKey);
            PlayerPrefs.DeleteKey(SavedMarkerKey);
            PlayerPrefs.Save();
        }

        /// <summary>Loads the saved settings before any scene's own Awake runs, so the home screen
        /// and every game — new or resumed — inherit them from frame one, with nothing hard-coded
        /// into a scene to make that happen (YT-201).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ApplyOnLaunch() => LoadSaved();
    }
}
