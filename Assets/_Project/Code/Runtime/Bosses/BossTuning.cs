namespace MaxWorlds.Bosses
{
    /// <summary>
    /// Everything about how hard Big Bermuda hits, in one place (YT-94).
    ///
    /// These are deliberately NOT <c>[SerializeField]</c>s on <see cref="BigBermudaBoss"/>. They used
    /// to be, and the scene silently won: <c>Backyard_Slice.unity</c> carries a serialized copy of
    /// every one of them, so the boss the code described was not the boss anyone fought, and editing
    /// the C# default did nothing at all. The last person to change the boss's HP had to RENAME the
    /// field to make the new value take — that is the workaround this file exists to retire. Same
    /// reasoning, and the same story, as <see cref="MaxWorlds.Combat.BlasterTuning"/>.
    ///
    /// "Boss tuning values are easy to adjust" is an acceptance criterion of this ticket, so: they are
    /// here, they are named after what the player feels, and nothing can shadow them.
    ///
    /// WHY THE FIGHT WAS UNFAIR, in the two numbers that mattered:
    ///
    ///   * The wind-up was 0.75 s, and the brain scaled EVERY phase by 0.65 when enraged — so the tell
    ///     before an enraged charge lasted 0.49 s. In that time the boss crossed the gap at 22 m/s.
    ///     Human reaction is about a quarter of a second and Max moves at 6, so there was no window:
    ///     the charge was not dodged, it was survived or not.
    ///   * A blade zone TICKS. 12 damage every 0.4 s for 1.2 s of life is 36 damage from ONE blade,
    ///     three of them landed around the player every 1.4 s, on top of the charges.
    ///
    /// Both are fixed here, and <see cref="BossFight"/> is the arithmetic that says so.
    /// </summary>
    public static class BossTuning
    {
        // ---------------------------------------------------------------- wake rule (MV-1110)

        /// <summary>How close Max has to stand, with a clear line of sight, before a Dormant boss wakes
        /// (MV-1110) — shared by every boss in every world (<see cref="BigBermudaBoss"/> and
        /// <see cref="SludgequeenBoss"/> each read this directly rather than carrying their own copy).
        /// Entering the boss's authored area used to be the whole wake test, so a boss authored deep
        /// inside a large area (World 1's area 30 is 44x56 m) was already walking toward Max before he
        /// had even seen it (Lee, device, 2026-10-06). The area itself is no longer consulted at all —
        /// a boss now stands at its own authored post until Max is close enough to actually notice it.</summary>
        public const float WakeRadius = 16f;

        // ---------------------------------------------------------------- the fight's length

        /// <summary>Boss HP. THIS is the fight-length knob — the only one. At the DPS a player
        /// actually brings to the boss (see <see cref="BossFight"/>) it buys a fight of about two
        /// minutes, which is the YT-27 target this ticket asks to return to. Halve it for a one-minute
        /// duel; nothing else has to move.
        ///
        /// Recalibrated by MV-287 (was 4000): removing the per-run level/power ramp means Max's DPS
        /// on the way to the boss is now permanently the un-ramped base output — about the same as the
        /// old level-1 floor — so this is scaled down by the same ~2.32x the old level-7 ramp used to
        /// assume, preserving the original ~2 minute target rather than silently tripling the fight.</summary>
        public const float Health = 1725f;

        /// <summary>Below this fraction it enrages: faster, and it starts raining blades.</summary>
        public const float EnrageThreshold = 0.5f;

        // ---------------------------------------------------------------- movement

        /// <summary>MV-410: quartered from 3.6 — Lee's live-build report was "let's make it 1/4 the
        /// speed".</summary>
        public const float MoveSpeed = 0.9f;

        /// <summary>MV-588: the ram/charge is gone — the boss just walks at Max and stops this far
        /// out. Replaces the old <c>DesiredRange</c> circling. MV-1083: no longer what
        /// <see cref="BigBermudaBoss.TickApproach"/> actually stops at — see <see cref="StandoffMargin"/>
        /// below for the live, reach-derived replacement. Kept only as the generous upper-bound sanity
        /// check <c>MV590BossWallSteeringTests</c>/<c>MV667BossConcaveRoutingTests</c> already assert
        /// against ("closed to roughly standoff range"), since the real stop distance is now always
        /// comfortably inside it.</summary>
        public const float Standoff = 3f;

        public const float EnrageMoveScale = 1.2f;   // was 1.4

        // ---------------------------------------------------------------- contact damage (MV-720)
        //
        // MV-588 locked the boss body to deal no contact/melee damage at all. Lee reversed that
        // 2026-09-04 (device report: he could stand directly against Big Bermuda and take nothing) —
        // standing against the boss now has to hurt. This is a passive damaging PRESENCE, not an
        // attack move: the ram/charge MV-588 removed stays removed, and this is not an addition to
        // the brood volley, which remains the boss's only actual attack.

        /// <summary>Damage dealt to Max or a Sentinel per contact tick while touching the boss's
        /// body, at <see cref="ContactCooldown"/> — 15 dmg / 1.0 s = 15 dps, comfortably under the
        /// enrage blade-rain's own worst case (<see cref="BladeWorstCase"/> spread over
        /// <see cref="BladeLife"/> =~ 26.25 dps): meaningful pressure, not a burst. ~33.3 s to kill a
        /// full-health Max (500 HP, <see cref="MaxWorlds.Player.PlayerHealth"/>) standing in contact
        /// and never moving or being hit by anything else.</summary>
        public const float ContactDamagePerTick = 15f;

        /// <summary>Seconds between contact-damage ticks (MV-720) — same per-cooldown idiom as
        /// <see cref="MaxWorlds.Enemies.RobotCompositionTuning.DefaultContactCooldown"/>, kept as this
        /// boss's own knob rather than sharing the robots' one.</summary>
        public const float ContactCooldown = 1.0f;

        /// <summary>MV-1037: extra surface-to-surface margin added on top of the boss's and the
        /// target's own WORLD-space collider radii when resolving contact reach (see
        /// <see cref="BigBermudaBoss.TickContactDamage"/>) — the same "a hair of grace so touching
        /// doesn't require literal interpenetration" idea <c>MowerHutch</c>'s own pursuit standoff and
        /// <c>RobotEnemy.TickContactTouch</c> already give their own contact checks.</summary>
        public const float ContactSkin = 0.3f;

        /// <summary>MV-1083: how far inside the live contact reach <see cref="BigBermudaBoss.TickApproach"/>
        /// now stops — the approach's own stop distance is resolved per-tick as "contact reach minus
        /// this", never the old fixed <see cref="Standoff"/>, so "stopped" and "within reach" can never
        /// drift apart again. That drift is exactly what <see cref="Standoff"/> (3 m) did for a boss
        /// whose real world radius was under ~2.2 m: it parked outside its own contact reach and could
        /// never touch anything it circled (Lee, device, 2026-10-06: "just goes around Max in a
        /// circle").</summary>
        public const float StandoffMargin = 0.1f;

        // ---------------------------------------------------------------- the fight escalates on its own clock
        //
        // MV-588: the charge is gone entirely — "kill it before its army outgrows you" replaces it. The
        // brood volley's composition escalates purely with time alive since Wake, never with anything
        // the player does (see BigBermudaBrain.SpawnLevel / BroodSpawnLevels).

        /// <summary>Seconds alive before the spawn level steps up. Level = 1 + floor(aliveSeconds /
        /// this), capped at <see cref="MaxSpawnLevel"/>. MV-668: reverted to 30s (was raised to 60s by
        /// MV-614) at Lee's request, 2026-09-02. MV-1630: 30s -> 10s at Lee's 2026-12-14 request - he kills
        /// Big Bermuda in under ~40s, so the escalation (L2 at 10s, L3 at 20s, L4 at 30s) never showed.</summary>
        public const float SpawnLevelInterval = 10f;

        /// <summary>The ceiling the spawn level climbs to — L4 draws from the whole roster.</summary>
        public const int MaxSpawnLevel = 4;

        // ---------------------------------------------------------------- the blade rain (enrage) —
        // untouched by MV-588: the charge that USED to drop grass along its path is gone, but the
        // zone mechanics and their tuning are not this ticket's to move.

        /// <summary>Clippings the OLD charge used to drop along its path. Left authored, untouched
        /// (MV-588), even though nothing spawns one any more now the charge itself is gone.</summary>
        public const float GrassDamage = 4f;            // was 6
        public const float GrassInterval = 0.18f;
        public const float GrassRadius = 1.7f;
        public const float GrassLife = 1.2f;            // was 1.8 — one tick fewer to stand in
        public const float GrassArm = 0.2f;

        // ---------------------------------------------------------------- the blade rain (enrage)

        public const float BladeInterval = 2.6f;        // was 1.4
        public const int BladeCount = 2;                // was 3
        public const float BladeDamage = 7f;            // was 12
        public const float BladeRadius = 1.5f;
        public const float BladeSpread = 5f;
        public const float BladeLife = 0.8f;            // was 1.2 — 36 damage a blade became 14
        public const float BladeArm = 0.85f;            // was 0.55 — long enough to walk out of

        // ---------------------------------------------------------------- the brood volley (YT-157)
        //
        // Big Bermuda's SIGNATURE attack: it opens the side hatches and flings a volley of robots out
        // onto the lawn, so the fight is "kill it before its army outgrows you" (MV-588 removed the ram
        // entirely — this is now the boss's ONLY attack, not an addition to one). Every number here is a
        // feel call and lives in one place, exposed on the Settings panel's BOSS tab (YT-138) so it can
        // be swept live.

        /// <summary>Seconds between volleys before it enrages. The breather between waves — long enough
        /// that a volley is an event you brace for, not a constant drizzle.
        ///
        /// MV-410: halved from 7 to 3.5 — Lee's live-build report was "let's make it spawn robots much
        /// fast[er]". Enraged interval is this times <see cref="VolleyEnrageScale"/>, so 4.2s -> 2.1s.</summary>
        public const float VolleyInterval = 3.5f;

        /// <summary>Interval multiplier once enraged: the waves come ~40% faster as it reddens, so phase
        /// two is the boss leaning on the swarm harder — a &lt;1 "faster when angry" shape.</summary>
        public const float VolleyEnrageScale = 0.6f;

        /// <summary>The spawn TELL: how long the hatches crack and the cavity floods BEFORE the robots
        /// are flung — the player's window to reposition, long enough to see and act on.</summary>
        public const float VolleyWindup = 1.2f;

        /// <summary>How long the hatches stay gaping after the fling, as the swarm spills — the "it is
        /// emptying" beat before the shell closes.</summary>
        public const float VolleyOpenHold = 0.7f;

        /// <summary>Robots flung per volley before enrage. MV-1085: 2 -> 3 (Lee: "not enough robots"),
        /// made safe to raise by the same ticket's landing fix — every add now lands inside the boss's
        /// own area, so a bigger wave can never again jam the cap shut with stranded, undying adds.</summary>
        public const int RobotsPerVolley = 3;

        /// <summary>Robots flung per volley once enraged — a bigger wave on top of the faster cadence.
        /// MV-1085: 3 -> 4, same reasoning as <see cref="RobotsPerVolley"/>.</summary>
        public const int RobotsPerVolleyEnraged = 4;

        /// <summary>The ceiling on adds alive at once. The boss fight is the ONE time nothing else caps
        /// the robot count (every factory is dead by now), so this is the whole "kiteable, not a wall of
        /// bodies" guarantee (YT-63/74/80) — a volley that would breach it throws fewer, or none.
        /// MV-1085: 6 -> 10 (Lee: "not enough robots") — safe to raise alongside the per-volley counts
        /// above once a stranded add can no longer hold a slot forever (see
        /// <see cref="BigBermudaBoss.CountLandedAddsInArea"/>).</summary>
        public const int MaxConcurrentAdds = 10;

        /// <summary>Whether it flings adds in phase one, or only once enraged. True = a second threat
        /// from the opening; false = the swarm is the phase-two escalation. Ships true so the signature
        /// attack is taught early; flip for an enrage-only wave.</summary>
        public const bool VolleyFiresBeforeEnrage = true;

        // The throw itself — the arc a flung robot travels from a hatch to the lawn.

        /// <summary>How high, in metres, an add arcs above the straight line to its landing spot — the
        /// lift that reads as "thrown" at the 72° camera.</summary>
        public const float VolleyArcApex = 4f;

        /// <summary>Seconds an add spends in the air before it lands and turns into a normal robot.</summary>
        public const float VolleyArcTime = 0.8f;

        /// <summary>How far off the boss's flank a hatch mouth sits (metres) — where the throw starts.
        /// Matches the rig's hatch height so the robot leaves from the open shell, not the floor.</summary>
        public const float HatchMuzzleSide = 2.2f;
        public const float HatchMuzzleHeight = 1.7f;

        /// <summary>How far out to the flank an add lands, and how much further each successive robot of
        /// the same volley is thrown, so a two-or-three wave fans out instead of stacking on one spot.</summary>
        public const float VolleyLandingSide = 6f;
        public const float VolleyLandingSpread = 2.2f;
        public const float VolleyLandingForward = 1.5f;

        // ---------------------------------------------------------------- derived

        /// <summary>Worst case a single blade can do: it ticks for its whole life.</summary>
        public static float BladeWorstCase => BladeDamage * TicksIn(BladeLife);

        /// <summary>Worst case one patch of clippings can do.</summary>
        public static float GrassWorstCase => GrassDamage * TicksIn(GrassLife);

        /// <summary>How many times a zone bites if you stand in it for <paramref name="life"/>
        /// seconds. <see cref="DamageZone"/> ticks on a 0.4 s beat, and the first bite lands when it
        /// arms — which is what turned a 12-damage blade into a 36-damage one.</summary>
        public static int TicksIn(float life) => 1 + (int)(life / 0.4f);
    }
}
