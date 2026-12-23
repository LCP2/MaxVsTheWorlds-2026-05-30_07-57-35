using System;
using UnityEngine;

namespace MaxWorlds.UI
{
    /// <summary>
    /// Fire-and-forget event hub the HUD (YT-30) listens on for combat overlays, so
    /// gameplay can announce hits/kills without depending on any HUD type. Emitters
    /// (e.g. <c>RobotEnemy</c>) call the <c>Emit*</c> helpers; the <c>HudController</c>
    /// subscribes while enabled and unsubscribes on teardown. All events are null-safe
    /// with no subscribers (so headless tests that damage enemies stay silent).
    /// </summary>
    public static class HudSignals
    {
        /// <summary>A damageable took a hit. (worldPos, amount, crit)</summary>
        public static event Action<Vector3, float, bool> DamageDealt;

        /// <summary>Max himself took a hit (MV-722) — the health bar moving was the only feedback he
        /// had. (worldPos, hitDirection, isContact) — isContact is PlayerHealth's own resolved read of
        /// whether this hit landed hot on the heels of the last one (a crowd/boss/beam signature) or in
        /// isolation, so a listener can raise a different, SUBTLE effect for each without needing to
        /// know which enemy or attack dealt it.</summary>
        public static event Action<Vector3, Vector3, bool> PlayerHit;

        /// <summary>A pickup/reward dropped. (worldPos, label, colour)</summary>
        public static event Action<Vector3, string, Color> Pickup;

        /// <summary>A Supercell was collected (MV-519) — grants its cells instantly, no bank/cash-in
        /// step. (worldPos, cellsBefore, cellsAfter) — HudController drives its self-terminating burst +
        /// "+10" flyup + readout count-up event off this, since a plain floating toast (see
        /// <see cref="Pickup"/>) can't carry the readout's own before/after values.</summary>
        public static event Action<Vector3, int, int> SupercellCollected;

        /// <summary>An enemy died — HUD converts to a SPARKS pickup. (worldPos)</summary>
        public static event Action<Vector3> EnemyKilled;

        /// <summary>A real factory came online — HUD stops driving the arena tracker off kills
        /// and waits for <see cref="FactoryDestroyed"/> instead (YT-37).</summary>
        public static event Action FactoryRegistered;

        /// <summary>A factory was destroyed — HUD advances the arena tracker for real. (worldPos)</summary>
        public static event Action<Vector3> FactoryDestroyed;

        /// <summary>A real boss exists — HUD stops driving the boss bar off the kill stand-in (YT-27).</summary>
        public static event Action BossRegistered;

        /// <summary>The boss engaged — show the bar + name card. (name, phases)</summary>
        public static event Action<string, int> BossEngaged;

        /// <summary>The boss's HP changed. (normalized 0..1)</summary>
        public static event Action<float> BossHealthChanged;

        /// <summary>The boss's SPAWN LEVEL changed (MV-588) — how far the brood volley's composition
        /// has escalated. (level 1..4, progress 0..1 toward the next level)</summary>
        public static event Action<int, float> BossSpawnLevelChanged;

        /// <summary>The boss was defeated — hide the bar.</summary>
        public static event Action BossDefeated;

        /// <summary>A single boss died (MV-721). Distinct from <see cref="BossDefeated"/>, which fires
        /// only once every boss IN ITS AREA is down (MV-591): this fires for every boss's own death, so
        /// a boss that falls with company still gets its own spectacle. (worldPos) — carries where it
        /// died so a listener (<c>BossSpectacle</c>, <c>BossDebris</c>) never has to hunt for the
        /// instance via <c>FindFirstObjectByType</c>, which finds an arbitrary boss once more than one
        /// exists and finds none at all once the dying one deactivates itself.</summary>
        public static event Action<Vector3> BossKilled;

        /// <summary>The boss-death payoff has run its course (YT-152) — Max walked out through the exit
        /// gate, or the sequence timed out. This is the cue to finally show the results card, decoupled
        /// from <see cref="BossDefeated"/> so the blow-up, the flung parts and the walk-out can play
        /// first instead of the run cutting straight to results.</summary>
        public static event Action BossPayoffFinished;

        /// <summary>The final area has been cleared of everything (MV-591) — every robot dead, none
        /// still queued to arrive, and no boss there alive. This — not a boss dying — is what ends the
        /// run; a boss can fall mid-run (a12, a20) without this ever firing.</summary>
        public static event Action RunComplete;

        /// <summary>World 1's finale Weapon Core (MV-698) was just placed on the ground — the run-seal
        /// counterpart to <see cref="RunComplete"/>: <c>RunTracker</c> must not show results while a
        /// dropped core is still uncollected, so it starts waiting the moment this fires (and stops
        /// waiting once <see cref="WeaponCoreCollected"/> answers it, a real walk-over only
        /// (MV-1556: no auto-collect).</summary>
        public static event Action WeaponCoreDropped;

        /// <summary>The dropped Weapon Core was collected — a real walk-over
        /// (<c>PickupDirector.Collect</c>) only (MV-1556: never auto-collected),
        /// so a listener never has to care which.</summary>
        public static event Action WeaponCoreCollected;

        /// <summary>MV-1679: an area was cleared and its leftover kill-budget Parts (the argument) were paid as a burst round Max.</summary>
        public static event Action<int> AreaCleared;
        public static void EmitAreaCleared(int parts) => AreaCleared?.Invoke(parts);

        /// <summary>Max walked through the world's finale exit (MV-915), once <c>WorldFinaleGate</c>
        /// opened it — distinct from <see cref="BossPayoffFinished"/>/<see cref="RunComplete"/>: a run
        /// whose finale drops a Weapon Core must wait for this too before <c>RunTracker</c> seals
        /// Victory, so the player has to actually reach and cross the gate rather than have results
        /// appear the instant the final area empties.</summary>
        public static event Action FinaleGateCrossed;

        /// <summary>MV-1078: override the bottom objective line (ordinarily "FACTORIES x/y" or
        /// "REPLICATORS x/y", <see cref="MaxWorlds.UI.HudController.ArenaLabelText"/>) during a world's
        /// finale clean-up — fired with "ROBOTS LEFT n" by <c>WorldFinaleGate</c> while the Core is taken
        /// but the final area isn't empty yet, and with null once it is, to go back to the ordinary
        /// count. (text, null clears the override)</summary>
        public static event Action<string> ArenaLabelOverride;

        /// <summary>MV-1131: the top-centre objective strip — a dark pill with a coloured border, one
        /// line of bold text, shown while the bottom arena label is hidden. <c>WorldFinaleGate</c> fires
        /// this with "TAKE THE CORE" (cyan border) while the finale's Weapon Core waits on the ground;
        /// null text clears it. (text, borderColor) — borderColor is meaningless when text is null.</summary>
        public static event Action<string, Color> Objective;

        /// <summary>A Blinker just teleported (MV-330). (fromWorldPos, toWorldPos) — the reposition in
        /// <c>RobotEnemy.TickTeleport</c> is a same-frame snap, so this carries BOTH points rather than
        /// just one: unlike a death or a hit, the VFX has to land at two places, not one.</summary>
        public static event Action<Vector3, Vector3> BlinkerTeleported;

        /// <summary>Max himself teleported (MV-338). (fromWorldPos, toWorldPos) — same two-point shape
        /// as <see cref="BlinkerTeleported"/>, kept as a distinct event rather than reusing it: Max's own
        /// blink drives both a bigger VFX beat and a brief time-slow (<c>GameFeel</c>), neither of which
        /// should fire off an enemy's teleport.</summary>
        public static event Action<Vector3, Vector3> MaxTeleported;

        /// <summary>A Sentinel's teleport-in arrival just started (MV-1159) — the frame the light
        /// column/ring appears. Fired from <c>Sentinel.BeginArrival</c> itself, not from either deploy
        /// caller, so every source that spawns a Sentinel through that same arrival (the SENTINEL
        /// button, and the dev capture path) gets the one big "vroom" cue. (worldPos)</summary>
        public static event Action<Vector3> SentinelArrived;

        /// <summary>A homing missile detonated — a direct hit OR an out-of-fuel ground impact
        /// (MV-349). (worldPos, damage) — damage is 0 when the blast landed on empty ground, so
        /// listeners can tell a real hit from a miss without a second event.</summary>
        public static event Action<Vector3, float> MissileImpact;

        /// <summary>A homing missile just ran out of fuel and is sputtering before it drops
        /// (MV-349 AC3). (worldPos)</summary>
        public static event Action<Vector3> MissileSputtering;

        /// <summary>An out-of-fuel missile bounced off the ground (MV-349 AC3). (worldPos)</summary>
        public static event Action<Vector3> MissileBounced;

        /// <summary>LIGHT MISSILE (MV-1211): a ball's own contact beat — fired at the contact point
        /// alongside the generic <see cref="DamageDealt"/> every weapon already raises, so a listener can
        /// layer this weapon's own brief magenta burst on top of the gold hit-spark rather than replacing
        /// it. (worldPos)</summary>
        public static event Action<Vector3> LightMissileHit;

        /// <summary>LIGHT MISSILE (MV-1211): a ball found no target before its fizzle timeout and burned
        /// out mid-air — a small violet puff at the point it gave up, distinct from a hit. (worldPos)</summary>
        public static event Action<Vector3> LightMissileFizzled;

        /// <summary>The LPPE's own 4th-hit Shock pulse landed (MV-770) — (worldPos). Fired only for the
        /// hit that actually lands Shock, never a plain pulse hit, so a listener (<c>GameFeel</c>) can
        /// wire hitstop/shake to "the punctuation hit" without re-deriving <c>PulseLaser</c>'s own
        /// streak-of-4 rule.</summary>
        public static event Action<Vector3> ShockPulseLanded;

        /// <summary>A Shoulder Rack rocket detonated — a direct hit or an out-of-fuel ground impact,
        /// same "either way" shape as <see cref="MissileImpact"/> (MV-770). (worldPos, damage).</summary>
        public static event Action<Vector3, float> RocketImpact;

        /// <summary>MV-1281: a Shielded elite's front-arc plate deflected a hit entirely (x0 damage) —
        /// fired instead of <see cref="DamageDealt"/>, never alongside it, so a listener (<c>CombatVfx</c>)
        /// can show the plate's own spark burst rather than the ordinary gold hit-spark. (worldPos,
        /// hitDirection — same source-to-target travel convention every other <c>DamageInfo</c> site
        /// uses, so a listener can orient the spark off <c>-hitDirection</c>.)</summary>
        public static event Action<Vector3, Vector3> ShieldDeflected;

        /// <summary>MV-1284 point 2: a Shield Projector's dome deflected a hit entirely (x0 damage)
        /// — fired instead of <see cref="DamageDealt"/>, never alongside it, so a listener
        /// (<c>CombatVfx</c>) can ripple the dome at the hit point rather than show the ordinary
        /// gold hit-spark. (worldPos = the hit's own <c>DamageInfo.Point</c>.)</summary>
        public static event Action<Vector3> DomeBlocked;

        /// <summary>MV-1309: a hit landed on GRIDLOCK while a live pylon still feeds her shield —
        /// blocked entirely (x0 damage), same "fired instead of DamageDealt" footing as
        /// <see cref="ShieldDeflected"/>/<see cref="DomeBlocked"/>. Two listeners: <c>GridlockRig</c>
        /// flashes her shield ring, <c>HudController</c> shows the "SHIELDED" floating text. (worldPos.)</summary>
        public static event Action<Vector3> GridlockShieldBlocked;

        /// <summary>One rocket left the tube (MV-770) — fired once per rocket in a staggered
        /// <c>ShoulderRack</c> salvo, not once per salvo, so "each with its own muzzle flash" (spec)
        /// falls out of firing this once per launch rather than needing a count parameter.
        /// (worldPos, forward)</summary>
        public static event Action<Vector3, Vector3> RocketMuzzle;

        /// <summary>The LPPE fired one pulse (MV-770) — fired once per <c>PulseLaser.FireTick</c>, the
        /// weapon-recoil hook (<c>MaxRig</c> kicks the gun back on this) rather than a HUD/VFX concern,
        /// same "one per shot" shape as <see cref="RocketMuzzle"/>. (worldPos, forward)</summary>
        public static event Action<Vector3, Vector3> LppePulseFired;

        /// <summary>Teleport's joystick started being aimed (MV-371) — (the ability's full blink
        /// distance at the current level, metres). The camera-zoom controller listens rather than
        /// taking a direct reference, so the joystick control doesn't have to know the camera zoom
        /// exists.</summary>
        public static event Action<float> TeleportAimStarted;

        /// <summary>Teleport's joystick aim ended — release (fired or aborted) or the control was
        /// disabled mid-aim.</summary>
        public static event Action TeleportAimEnded;

        /// <summary>Force Field was raised — a real activation (<c>PlayerAbilities.TryActivateForceField</c>),
        /// not the dev-tuning "hold up" affordance (MV-1007: the audio cue is a gameplay tell, and the
        /// tuning path already fires repeatedly while a slider is dragged). (worldPos)</summary>
        public static event Action<Vector3> ForceFieldRaised;

        /// <summary>Force Field popped — budget exhausted, <c>PlayerAbilities.PopForceField</c>
        /// (MV-1007). (worldPos)</summary>
        public static event Action<Vector3> ForceFieldPopped;

        /// <summary>MV-1543: Max's LAST STAND window just opened (one short warning sound).</summary>
        public static event Action<Vector3> LastStandOpened;
        public static void EmitLastStandOpened(Vector3 worldPos) => LastStandOpened?.Invoke(worldPos);

        /// <summary>A mobile shed (MV-548, shed roadmap stage 3) began its lift-off. (worldPos) — the
        /// hook a future VFX/audio pass hangs the dust-burst and rumble on, same decoupling as
        /// <see cref="FactoryDestroyed"/>; this greybox slice fires it and drives the body's own tint
        /// pulse directly, no particle system yet.</summary>
        public static event Action<Vector3> ShedLiftOff;

        /// <summary>A deployed Sentinel was recalled — a redeploy at the Slots cap freed its slot by
        /// recalling the furthest one instead of refusing (MV-604). (worldPos) — deliberately NOT
        /// <see cref="EnemyKilled"/>'s shape or any death signal: a recall is not a death, so listeners
        /// must give it its own despawn beat rather than reusing the kill/death VFX.</summary>
        public static event Action<Vector3> SentinelRecalled;

        /// <summary>A shed's corner weapon fitting (MV-547, shed roadmap stage 2) was destroyed —
        /// whether by its own health reaching zero or its shed going down and taking it with it.
        /// Deliberately NOT <see cref="EnemyKilled"/>: a fitting is authored structure hazard, not a
        /// robot, so it must never feed the run's kill stat or economy listeners
        /// <see cref="EnemyKilled"/> also drives — its own signal, its own small VFX beat, nothing else.</summary>
        public static event Action<Vector3> FittingDestroyed;

        /// <summary>An explosive canister's fuse ran out and it blasted (MV-1296) — worldPos is the
        /// blast centre. Deliberately NOT <see cref="FittingDestroyed"/>/<see cref="EnemyKilled"/>: a
        /// canister's ground mark fades in the ticket's own 5 s, far short of every other scorch's shared
        /// <c>decalLife</c>, so it needs its own signal to carry that distinct lifetime to
        /// <see cref="MaxWorlds.VFX.AmbienceVfx"/>.</summary>
        public static event Action<Vector3> CanisterDetonated;

        /// <summary>MV-1478: a Parts Cache's shield just shattered (its area was cleared).</summary>
        public static event Action<Vector3> PartsCacheUnsealed;
        public static void EmitPartsCacheUnsealed(Vector3 worldPos) => PartsCacheUnsealed?.Invoke(worldPos);

        /// <summary>MV-1482: an AreaGate took a primary hit (throttled by the gate), crossed 66%/33% HP, or opened
        /// (a SubZoneGate opening also raises GateOpened).</summary>
        public static event Action<Vector3> GateHit;
        public static void EmitGateHit(Vector3 worldPos) => GateHit?.Invoke(worldPos);
        public static event Action<Vector3> GateStrained;
        public static void EmitGateStrained(Vector3 worldPos) => GateStrained?.Invoke(worldPos);
        public static event Action<Vector3> GateOpened;
        public static void EmitGateOpened(Vector3 worldPos) => GateOpened?.Invoke(worldPos);

        /// <summary>MV-1605: ZERO POINT's three sound beats - the DRAW build (0.7 s), the SLAM and the WAVE.</summary>
        public static event Action<Vector3> ZeroPointDraw;
        public static void EmitZeroPointDraw(Vector3 worldPos) => ZeroPointDraw?.Invoke(worldPos);
        public static event Action<Vector3> ZeroPointSlam;
        public static void EmitZeroPointSlam(Vector3 worldPos) => ZeroPointSlam?.Invoke(worldPos);
        public static event Action<Vector3> ZeroPointWave;
        public static void EmitZeroPointWave(Vector3 worldPos) => ZeroPointWave?.Invoke(worldPos);

        /// <summary>MV-1426: an ARC STRIKER's lightning column landed at this ground point (the crack cue).</summary>
        public static event Action<Vector3> ArcStrikeLanded;

        /// <summary>MV-706: which word the bottom banner counter should use — true for "REPLICATORS",
        /// false for "FACTORIES". Fired once by <see cref="MaxWorlds.Arena.Map.MapRuntime.Build"/> after
        /// a level finishes building, since only the map — not the HUD, built earlier — knows whether
        /// this world's sources are sheds or Replicators.
        ///
        /// MV-741: <c>BackyardPath.Awake</c> calls <c>MapRuntime.Build</c> — which fires this — from ITS
        /// OWN <c>Awake</c>, and Unity runs every object's <c>Awake</c> before any object's <c>OnEnable</c>
        /// (where <c>HudController</c> subscribes). So this always fires before anything is listening,
        /// and a plain event alone would drop it. <see cref="LastWorldFactoryWording"/> latches the value
        /// so a subscriber that attaches after the fact can catch up instead of missing it — the bug this
        /// ticket fixes: World 1's default (false) happened to already match "FACTORIES", so nobody
        /// noticed the signal was never actually arriving until World 2 needed it to read true.</summary>
        /// MV-1201: a second arg carries the noun itself (default "REPLICATORS") — the City's own
        /// "RELAYS", read off <see cref="MaxWorlds.Arena.Map.MapData.replicatorNoun"/>, so a world whose
        /// Replicators are dressed as something else entirely is never stuck with World 2's word.
        public static event Action<bool, string> WorldFactoryWording;

        private static (bool isReplicatorWorld, string noun)? _lastWorldFactoryWording;

        /// <summary>The value <see cref="WorldFactoryWording"/> most recently fired with, for a
        /// subscriber that attaches after the emit already happened (MV-741). Null before any level has
        /// ever built.</summary>
        public static (bool isReplicatorWorld, string noun)? LastWorldFactoryWording => _lastWorldFactoryWording;

        /// <summary>MV-741: this world's Invasion Dial wording (<c>HudController.BuildInvasionDial</c>/
        /// <c>UpdateInvasionDial</c>) — a fixed noun for the current pressure and the permanent caption
        /// beneath it, read off <see cref="MaxWorlds.Arena.Map.MapData.pressureNoun"/>/
        /// <see cref="MaxWorlds.Arena.Map.MapData.pressureCaption"/>. Both empty means "not authored" —
        /// World 1's default three-band INVASION/INFESTATION/DOMINATION cycle and its caption. Fired at
        /// the same point, and subject to the exact same Awake-before-OnEnable race, as
        /// <see cref="WorldFactoryWording"/> above — see <see cref="LastPressureWording"/>.</summary>
        public static event Action<string, string> PressureWording;

        private static (string noun, string caption)? _lastPressureWording;

        /// <summary>The value <see cref="PressureWording"/> most recently fired with (MV-741) — same
        /// late-subscriber catch-up as <see cref="LastWorldFactoryWording"/>.</summary>
        public static (string noun, string caption)? LastPressureWording => _lastPressureWording;

        public static void EmitDamage(Vector3 worldPos, float amount, bool crit = false)
            => DamageDealt?.Invoke(worldPos, amount, crit);

        public static void EmitPlayerHit(Vector3 worldPos, Vector3 direction, bool isContact)
            => PlayerHit?.Invoke(worldPos, direction, isContact);

        public static void EmitPickup(Vector3 worldPos, string label, Color color)
            => Pickup?.Invoke(worldPos, label, color);

        public static void EmitSupercellCollected(Vector3 worldPos, int cellsBefore, int cellsAfter)
            => SupercellCollected?.Invoke(worldPos, cellsBefore, cellsAfter);

        public static void EmitEnemyKilled(Vector3 worldPos)
            => EnemyKilled?.Invoke(worldPos);

        public static void EmitFactoryRegistered()
            => FactoryRegistered?.Invoke();

        public static void EmitFactoryDestroyed(Vector3 worldPos)
            => FactoryDestroyed?.Invoke(worldPos);

        /// <summary>MV-1573: the machine whose destroy signal is firing right now - set only for the duration of the
        /// <see cref="FactoryDestroyed"/> dispatch so a handler can match its tether by reference, not by position.</summary>
        public static Transform DestroyedMachine { get; private set; }

        public static void EmitFactoryDestroyed(Vector3 worldPos, Transform machine)
        {
            DestroyedMachine = machine;
            try { FactoryDestroyed?.Invoke(worldPos); }
            finally { DestroyedMachine = null; }
        }

        public static void EmitShedLiftOff(Vector3 worldPos)
            => ShedLiftOff?.Invoke(worldPos);

        public static void EmitSentinelRecalled(Vector3 worldPos)
            => SentinelRecalled?.Invoke(worldPos);

        public static void EmitFittingDestroyed(Vector3 worldPos)
            => FittingDestroyed?.Invoke(worldPos);

        public static void EmitArcStrikeLanded(Vector3 worldPos)
            => ArcStrikeLanded?.Invoke(worldPos);

        public static void EmitCanisterDetonated(Vector3 worldPos)
            => CanisterDetonated?.Invoke(worldPos);

        public static void EmitWorldFactoryWording(bool isReplicatorWorld, string noun = "REPLICATORS")
        {
            string resolvedNoun = string.IsNullOrEmpty(noun) ? "REPLICATORS" : noun;
            _lastWorldFactoryWording = (isReplicatorWorld, resolvedNoun);
            WorldFactoryWording?.Invoke(isReplicatorWorld, resolvedNoun);
        }

        public static void EmitPressureWording(string noun, string caption)
        {
            _lastPressureWording = (noun ?? string.Empty, caption ?? string.Empty);
            PressureWording?.Invoke(noun ?? string.Empty, caption ?? string.Empty);
        }

        public static void EmitBossRegistered()
            => BossRegistered?.Invoke();

        public static void EmitBossEngaged(string name, int phases)
            => BossEngaged?.Invoke(name, phases);

        public static void EmitBossHealth(float normalized)
            => BossHealthChanged?.Invoke(normalized);

        public static void EmitBossSpawnLevel(int level, float progress01)
            => BossSpawnLevelChanged?.Invoke(level, progress01);

        public static void EmitBossDefeated()
            => BossDefeated?.Invoke();

        public static void EmitBossKilled(Vector3 worldPos)
            => BossKilled?.Invoke(worldPos);

        public static void EmitBossPayoffFinished()
            => BossPayoffFinished?.Invoke();

        public static void EmitRunComplete()
            => RunComplete?.Invoke();

        public static void EmitWeaponCoreDropped()
            => WeaponCoreDropped?.Invoke();

        public static void EmitWeaponCoreCollected()
            => WeaponCoreCollected?.Invoke();

        public static void EmitFinaleGateCrossed()
            => FinaleGateCrossed?.Invoke();

        public static void EmitArenaLabelOverride(string text)
            => ArenaLabelOverride?.Invoke(text);

        public static void EmitObjective(string text, Color borderColor)
            => Objective?.Invoke(text, borderColor);

        public static void EmitBlinkerTeleported(Vector3 from, Vector3 to)
            => BlinkerTeleported?.Invoke(from, to);

        public static void EmitMaxTeleported(Vector3 from, Vector3 to)
            => MaxTeleported?.Invoke(from, to);

        public static void EmitSentinelArrived(Vector3 worldPos)
            => SentinelArrived?.Invoke(worldPos);

        public static void EmitMissileImpact(Vector3 worldPos, float damage)
            => MissileImpact?.Invoke(worldPos, damage);

        public static void EmitMissileSputtering(Vector3 worldPos)
            => MissileSputtering?.Invoke(worldPos);

        public static void EmitMissileBounced(Vector3 worldPos)
            => MissileBounced?.Invoke(worldPos);

        public static void EmitShockPulseLanded(Vector3 worldPos)
            => ShockPulseLanded?.Invoke(worldPos);

        public static void EmitLightMissileHit(Vector3 worldPos)
            => LightMissileHit?.Invoke(worldPos);

        public static void EmitLightMissileFizzled(Vector3 worldPos)
            => LightMissileFizzled?.Invoke(worldPos);

        public static void EmitRocketImpact(Vector3 worldPos, float damage)
            => RocketImpact?.Invoke(worldPos, damage);

        public static void EmitShieldDeflected(Vector3 worldPos, Vector3 hitDirection)
            => ShieldDeflected?.Invoke(worldPos, hitDirection);

        public static void EmitDomeBlocked(Vector3 worldPos)
            => DomeBlocked?.Invoke(worldPos);

        public static void EmitGridlockShieldBlocked(Vector3 worldPos)
            => GridlockShieldBlocked?.Invoke(worldPos);

        public static void EmitRocketMuzzle(Vector3 worldPos, Vector3 forward)
            => RocketMuzzle?.Invoke(worldPos, forward);

        public static void EmitLppePulseFired(Vector3 worldPos, Vector3 forward)
            => LppePulseFired?.Invoke(worldPos, forward);

        public static void EmitTeleportAimStarted(float maxRangeMetres)
            => TeleportAimStarted?.Invoke(maxRangeMetres);

        public static void EmitTeleportAimEnded()
            => TeleportAimEnded?.Invoke();

        public static void EmitForceFieldRaised(Vector3 worldPos)
            => ForceFieldRaised?.Invoke(worldPos);

        public static void EmitForceFieldPopped(Vector3 worldPos)
            => ForceFieldPopped?.Invoke(worldPos);
    }
}
