using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Player;

namespace MaxWorlds.Weapons
{
    /// <summary>
    /// Pure formulas for the ability backbone (WV-230), free of any live ability state so they're
    /// testable without touching <see cref="WeaponSystemState"/>.
    /// </summary>
    public static class AbilityTuning
    {
        /// <summary>Water Balloon's throw distance at Level 1 (v0.5 recut spec §9:
        /// <c>waterBalloonBaseDistance</c>), metres.</summary>
        public const float DefaultWaterBalloonBaseDistance = 4f;

        /// <summary>Extra throw distance per Range track level beyond L1 (<c>waterBalloonDistancePerLevel</c>)
        /// — MV-370: Water Balloon's Range track (formerly its only track under the old single-level
        /// ability, spec §6a "level = throw DISTANCE").</summary>
        public const float DefaultWaterBalloonDistancePerLevel = 1.5f;

        /// <summary>How far a Range-track Level <paramref name="level"/> Water Balloon throws, in
        /// metres — what the on-screen arc/landing-circle (WV-241) sizes itself from, so the picture
        /// never promises a throw the add-on doesn't have. Every track starts at Level 1 (MV-370: owned
        /// from run start, like the RCDA's own tracks), so this does not treat level 0 specially.</summary>
        public static float WaterBalloonDistance(int level, float baseDistance, float perLevel) =>
            baseDistance + perLevel * Mathf.Max(0, level - 1);

        /// <summary>MV-992: the shortest distance a Water Balloon may actually land at — LOB is a
        /// RADIUS (0 to the full throw distance), not a fixed lob, so a target standing almost on top
        /// of Max still gets a landing point that reads as a thrown balloon rather than one dropped at
        /// his own feet.</summary>
        public const float MinThrowDistance = 1.5f;

        /// <summary>The splash's size relative to the large ("second") robot's own footprint radius at
        /// Splash Area Level 1 (<c>waterBalloonSplashMult</c>, spec §6a: "an area ≈ 2× the large
        /// robot's footprint") — 2.0 means the splash's radius is twice the robot's, i.e. its diameter
        /// matches the robot's own.</summary>
        public const float DefaultWaterBalloonSplashMult = 2f;

        /// <summary>Fraction each Splash Area track level ABOVE 1 widens the splash radius (MV-370) —
        /// same linear "roughly-equal step" shape as <see cref="WeaponCatalog.EffectiveDamagePerTick"/>,
        /// so Splash Area reads as a real upgrade rather than the fixed multiple of the large robot's
        /// footprint the splash used to be stuck at regardless of ability level.</summary>
        public const float DefaultWaterBalloonSplashAreaPerLevel = 0.5f;

        /// <summary>The splash VFX's radius, metres, at a given Splash Area track level, given the
        /// large robot's own footprint radius — level 1 is the unmodified <paramref name="splashMult"/>
        /// multiple spec §6a originally pinned, each level above it widens further.</summary>
        public static float WaterBalloonSplashRadius(float largeRobotFootprintRadius, int level, float splashMult, float perLevel) =>
            Mathf.Max(0f, largeRobotFootprintRadius) * Mathf.Max(0f, splashMult) *
            (1f + Mathf.Max(0f, perLevel) * Mathf.Max(0, level - 1));

        /// <summary>Fraction each Repeat Fire track level CUTS the Water Balloon's throw cooldown
        /// (MV-370) — same inverse shape as <see cref="WeaponCatalog.EffectiveDrainPerSecond"/>: level
        /// 1 is the unmodified base cooldown, each level above it raises balloons-per-minute by
        /// shortening the wait between throws rather than growing a magnitude.</summary>
        public const float DefaultWaterBalloonRepeatFirePerLevel = 0.2f;

        /// <summary>The Water Balloon's throw cooldown at a given Repeat Fire track level, seconds —
        /// floored at 20% of the base (MV-1540; was 40%) so a maxed track buys noticeably faster fire, never a near-instant
        /// spam (every throw still costs a cell regardless, MV-370's actual spam brake).</summary>
        public static float WaterBalloonCooldownSeconds(int repeatFireLevel, float baseCooldown, float perLevel) =>
            Mathf.Max(0f, baseCooldown) * Mathf.Max(0.2f, 1f - perLevel * (Mathf.Max(1, repeatFireLevel) - 1));

        /// <summary>Water Balloon's damage as a percentage of the ROBOT'S OWN max health (spec §9:
        /// <c>waterBalloonDamagePct</c>) — a percentage rather than a flat number, so one fixed-size
        /// splash still threatens the WV-224 Heavy/Brute tiers without needing its own scaling curve.
        /// MV-596 (Lee, 26 Aug 2026: "damage done to be less (-25%)") cuts the old 50% by a quarter to
        /// 37.5%; since this is a percentage of each robot's own max health, the cut applies
        /// proportionally across every robot type with no per-type retuning needed.</summary>
        public const float DefaultWaterBalloonDamagePct = 37.5f;

        /// <summary>The splash's damage against one target, given ITS OWN max health and the
        /// Water Balloon damage-percent setting — extracted out of <c>PlayerAbilities.Land</c>'s
        /// per-target loop (MV-596) so the percentage-of-max-health math is covered by an EditMode
        /// test without needing physics/a live scene.</summary>
        public static float WaterBalloonDamage(float targetMaxHealth, float damagePct) =>
            Mathf.Max(0f, targetMaxHealth) * Mathf.Max(0f, damagePct) * 0.01f;

        /// <summary>How long the splash halts the robots it hits, seconds (spec §9:
        /// <c>waterBalloonStopDuration</c> — spec names the setting but doesn't pin a number; an
        /// authored placeholder, same as the cooldowns above until Lee tunes it).</summary>
        public const float DefaultWaterBalloonStopDurationSeconds = 1.5f;

        /// <summary>DELUGE (MV-426 fusion <c>f_del</c>, Primary+Secondary, HUD slot B): "Balloon splash
        /// leaves a puddle" — seconds a <see cref="WaterPuddle"/> lingers at the splash point before
        /// popping, authored placeholder same status as <see cref="DefaultWaterBalloonStopDurationSeconds"/>
        /// until Lee tunes it on device.</summary>
        public const float DefaultPuddleDurationSeconds = 4f;

        // ---------------------------------------------------------------- Shoulder Rack (MV-694)

        /// <summary>Per-rocket damage at Rocket Damage (<c>s_rkt</c>) Level 1 — the AC's own pinned
        /// number.</summary>
        public const float DefaultShoulderRackBaseDamage = 30f;

        /// <summary>Flat damage each Rocket Damage level above 1 adds (the AC's own "+6/level").</summary>
        public const float DefaultShoulderRackDamagePerLevel = 6f;

        /// <summary>A rocket's damage at a given Rocket Damage track level — same flat base-plus-step
        /// shape as <see cref="SentinelDamagePerShot"/>.</summary>
        public static float ShoulderRackRocketDamage(int level, float baseDamage, float perLevel) =>
            Mathf.Max(0f, baseDamage) + Mathf.Max(0f, perLevel) * Mathf.Max(0, level - 1);

        /// <summary>MV-1106 (Lee, 2026-10-06): "rockets are too powerful... Review damage" — originally
        /// "World 3" (the Reef) only, 20 + 4/level (was 30 + 6). MV-1329: the City was inserted at index
        /// 2 later, so the lower rate now applies from the City on; World 1/2 (Stormdrain) is untouched.</summary>
        public const float DefaultShoulderRackBaseDamageWorld3 = 20f;

        /// <summary>MV-1106 counterpart to <see cref="DefaultShoulderRackBaseDamageWorld3"/>.</summary>
        public const float DefaultShoulderRackDamagePerLevelWorld3 = 4f;

        /// <summary>The Shoulder Rack's base rocket damage for <paramref name="worldIndex"/> (0-based,
        /// same convention as <see cref="MaxWorlds.Pickups.CellEconomyTuning.WorldPartsMultiplier"/>) —
        /// the City and every world from it on read the lower number (MV-1106, moved onto the City by
        /// MV-1329 once the City was inserted at index 2); Stormdrain keeps
        /// <see cref="DefaultShoulderRackBaseDamage"/>.</summary>
        public static float ShoulderRackBaseDamageForWorld(int worldIndex) =>
            worldIndex >= WorldCatalog.IndexOf(WorldIds.City) ? DefaultShoulderRackBaseDamageWorld3 : DefaultShoulderRackBaseDamage;

        /// <summary>The Shoulder Rack's per-level rocket damage step for <paramref name="worldIndex"/> —
        /// see <see cref="ShoulderRackBaseDamageForWorld"/>.</summary>
        public static float ShoulderRackDamagePerLevelForWorld(int worldIndex) =>
            worldIndex >= WorldCatalog.IndexOf(WorldIds.City) ? DefaultShoulderRackDamagePerLevelWorld3 : DefaultShoulderRackDamagePerLevel;

        /// <summary>MV-1492: the last ROCKETS level on the old 20 + 4/level curve (City on).</summary>
        public const int CityRocketLateLevelsFrom = 4;

        /// <summary>MV-1492: flat damage each ROCKETS level past <see cref="CityRocketLateLevelsFrom"/> adds
        /// in the City and later (L5 42 ... L8 72).</summary>
        public const float CityRocketLateDamagePerLevel = 10f;

        /// <summary>MV-1492: a rocket's damage at <paramref name="level"/> in <paramref name="worldIndex"/> —
        /// the world's own base + step, plus (City on) +10 per level beyond level 4. World 1/2 unchanged.</summary>
        public static float ShoulderRackRocketDamageAt(int worldIndex, int level)
        {
            float baseDmg = ShoulderRackBaseDamageForWorld(worldIndex);
            float step = ShoulderRackDamagePerLevelForWorld(worldIndex);
            if (worldIndex < WorldCatalog.IndexOf(WorldIds.City) || level <= CityRocketLateLevelsFrom)
                return ShoulderRackRocketDamage(level, baseDmg, step);
            return ShoulderRackRocketDamage(CityRocketLateLevelsFrom, baseDmg, step)
                + CityRocketLateDamagePerLevel * (level - CityRocketLateLevelsFrom);
        }

        /// <summary>Rockets fired per salvo at a maxed Salvo (<c>s_sal</c>) track — the AC's own
        /// "SalvoCount (1, s_sal -&gt; 3)".</summary>
        public const int DefaultShoulderRackMaxSalvoCount = 3;

        /// <summary>Rockets fired per salvo at a given Salvo track level — 1 at Level 1, one more per
        /// level up to the track's own cap (unlike every other track here, the level number itself IS
        /// the count, so this needs no separate perLevel constant).</summary>
        public static int ShoulderRackSalvoCount(int level, int maxCount) =>
            Mathf.Clamp(Mathf.Max(1, level), 1, Mathf.Max(1, maxCount));

        /// <summary>Seconds between Shoulder Rack salvos at Reload (<c>s_rld</c>) Level 0/1 — the AC's
        /// own "every ReloadSeconds (1.8s, s_rld -&gt; 1.0)".</summary>
        public const float DefaultShoulderRackBaseReloadSeconds = 1.8f;

        /// <summary>The reload floor a maxed Reload track reaches — the AC's own "s_rld -&gt; 1.0".</summary>
        public const float DefaultShoulderRackReloadFloorSeconds = 1.0f;

        /// <summary>The salvo reload interval at a given Reload track level, seconds — linearly
        /// interpolated from the base (Level 1 or below) down to the floor (the track's own max level),
        /// same "level = fraction of the way there" shape <see cref="WeaponCatalog.VisualStrengthFraction"/>
        /// uses.</summary>
        public static float ShoulderRackReloadSeconds(int level, float baseSeconds, float floorSeconds, int maxLevel) =>
            Mathf.Lerp(Mathf.Max(0f, baseSeconds), Mathf.Max(0f, floorSeconds),
                WeaponCatalog.VisualStrengthFraction(Mathf.Max(1, level), Mathf.Max(1, maxLevel)));

        /// <summary>Splash radius, metres, at Splash Area (<c>s_spl</c>) Level 1 — the AC's own "splash
        /// 2 m". Shared with the Water Balloon's own <c>s_spl</c> node, but interpreted through this
        /// weapon's own absolute-metres curve rather than <see cref="WaterBalloonSplashRadius"/>'s
        /// robot-footprint-relative one — the two weapons read the same level, each through its own
        /// authored numbers.</summary>
        public const float DefaultShoulderRackBaseSplashRadius = 2f;

        /// <summary>Splash radius at a maxed Splash Area track — the AC's own "s_spl -&gt; 3.5".</summary>
        public const float DefaultShoulderRackMaxSplashRadius = 3.5f;

        /// <summary>The rocket's splash radius at a given Splash Area track level, metres — same
        /// linear interpolation shape as <see cref="ShoulderRackReloadSeconds"/>.</summary>
        public static float ShoulderRackSplashRadius(int level, float baseRadius, float maxRadius, int maxLevel) =>
            Mathf.Lerp(Mathf.Max(0f, baseRadius), Mathf.Max(0f, maxRadius),
                WeaponCatalog.VisualStrengthFraction(Mathf.Max(1, level), Mathf.Max(1, maxLevel)));

        /// <summary>Fraction each Speed level adds to Max's walk speed. The spec's settings list
        /// (§9) doesn't name this one explicitly the way it does Water Balloon/Power
        /// Efficiency/Weapon Cooldown; authored the same per-level-multiplier shape as those.</summary>
        public const float DefaultSpeedMultiplierPerLevel = 0.15f;

        /// <summary>Teleport's blink distance at Level 1, metres (MV-292) — the long, infrequent
        /// escape/engage tool.</summary>
        public const float DefaultTeleportBaseDistance = 8f;

        /// <summary>Extra blink distance per Teleport level beyond L1 (MV-292 AC3: a level-up must be
        /// a felt difference) — 8m -> 12m -> 16m -> 20m across the 4 levels (MV-339 widened the cap
        /// from 2 to 4; same per-level step, now with two more felt jumps).</summary>
        public const float DefaultTeleportDistancePerLevel = 4f;

        /// <summary>How far a Level <paramref name="level"/> Teleport blinks, in metres — same linear
        /// shape as <see cref="WaterBalloonDistance"/>.</summary>
        public static float TeleportDistance(int level, float baseDistance, float perLevel) =>
            baseDistance + perLevel * Mathf.Max(0, level - 1);

        /// <summary>SKIRMISH (MV-426 fusion <c>f_skr</c>, Move+Support, HUD slot U): "Teleport snaps to
        /// a live [Sentinel] at any range" — once forged, a blink with a deployed sentinel nearby lands
        /// beside it instead of the normal short aimed hop. Returns a point offset from
        /// <paramref name="sentinelPosition"/> toward <paramref name="from"/> by <paramref name="standoff"/>
        /// metres, so Max lands next to the turret rather than inside its collider. Pure so the landing
        /// point is unit-testable without a live <see cref="MaxWorlds.Arena.Sentinel"/>.</summary>
        public static Vector3 SkirmishSnapPoint(Vector3 sentinelPosition, Vector3 from, float standoff)
        {
            Vector3 delta = from - sentinelPosition; delta.y = 0f;
            Vector3 dir = delta.sqrMagnitude > 1e-4f ? delta.normalized : Vector3.forward;
            return sentinelPosition + dir * standoff;
        }

        /// <summary>How far beside the sentinel a SKIRMISH snap-teleport lands, metres — clear of its
        /// own collider without reading as "landed somewhere else".</summary>
        public const float DefaultSkirmishSnapStandoff = 2f;

        /// <summary>Max's walk-speed multiplier at a given Speed level — 1x at level 0 (not owned).</summary>
        public static float SpeedMultiplier(int level, float perLevel) =>
            1f + Mathf.Max(0, level) * Mathf.Max(0f, perLevel);

        // --- Force Field (MV-361) ---

        /// <summary>Damage the bubble absorbs before popping at Level 1 (MV-1156, Lee playing World 1:
        /// "the Force Field fails too quickly. Just make it start at 100") — 20% of Max's 500 HP
        /// (MV-658). Was 40 (MV-677's "20% strong to begin with"), which was 20% of Max's then-200 HP;
        /// MV-658 later raised Max's HP to 500 without this being retuned, so 40 had quietly drifted
        /// down to 8%.</summary>
        public const float DefaultForceFieldAbsorbCap = 100f;

        /// <summary>Extra absorb cap each Force Field level beyond L1 adds (MV-677, Lee: "at full
        /// power needs to be about 50% stronger than current full power") — unchanged by MV-1156
        /// ("57 per level addition is fine"). Real top levels: World 1 L8 = 100 + 57.5*7 = 502.5;
        /// Worlds 2 and 3 L10 = 100 + 57.5*9 = 617.5 (<c>e_ff</c>'s maxLevel is 8 in
        /// <c>rig_board.json</c>, 10 in <c>rig_board.world2.json</c> and <c>rig_board.world3.json</c>).</summary>
        public const float DefaultForceFieldAbsorbCapPerLevel = 57.5f;

        /// <summary>MV-1536: each HEALTH (<c>e_hp</c>, ENERGY) level raises Max's maximum health by this
        /// fraction of his authored base — 8 levels = +50% (500 -> 750). Deliberately capped at +50%.</summary>
        public const float HealthBonusPerLevel = 0.0625f;

        /// <summary>MV-1536: the multiplier on Max's base max health at a given HEALTH (<c>e_hp</c>) level.</summary>
        public static float PlayerMaxHealthMultiplier(int level) => 1f + HealthBonusPerLevel * Mathf.Max(0, level);

        /// <summary>Radius of the bubble at Level 1, metres (DECISION #3, MV-361) — originally pinned
        /// to the live world's normal gate width (3 m diameter) and never leveled; MV-422 ("Force
        /// Field radius now levels... levels raise absorb AND radius together") made this the
        /// Level-1 starting point of a leveled axis instead of a permanent hard lock — see
        /// <see cref="ForceFieldRadius"/>. MV-583 (Lee, 26 Aug 2026 DECISION: "smaller than SG2, try
        /// 50% of current size") halved it to 0.75 m (1.5 m diameter), which then read as too small.
        /// MV-602 (Lee, 26 Aug 2026, after MV-583 shipped: "force field is now tiny... Make it 2.5x
        /// [Max's body width]") re-expresses it as a ratio to Max instead of a bare number. Max's
        /// measured world body width is 1.0 m: "Max (Greybox)" in Backyard_Slice.unity carries a
        /// CharacterController with m_Radius 0.5 on a root transform (no parent scale) at localScale
        /// (1,1,1) — world radius 0.5 m, doubled = 1.0 m; its CapsuleCollider (also m_Radius 0.5,
        /// m_Height 2) and the default Capsule primitive mesh corroborate the same figure from the
        /// renderer side. That is materially different from Lee's own ~0.83 m estimate, so per the
        /// ticket's own "trust the measurement" instruction: 1.25 * 1.0 m = 1.25 m (2.5 m diameter),
        /// not the ~1.04 m the estimate implied. Measured 28 Aug 2026 — do not compute this at
        /// runtime from Max's live bounds; a stable authored number must not shift if Max's model is
        /// ever retouched.</summary>
        public const float DefaultForceFieldRadius = 1.25f;

        /// <summary>Extra bubble radius each Force Field level beyond L1 adds — MV-422 originally set
        /// this to 0.25 (so a maxed L5 bubble read as 2.5 m); MV-583 (Lee: "it should not grow in
        /// size... as it gets more powerful, increase the shimmer speed") zeroes it. The field no
        /// longer widens with level at all — <see cref="ForceFieldBubble.ApplyShimmerOverrides"/>'s
        /// leveled shimmer speed is the replacement "more powerful" cue. Do not re-raise growth-by-
        /// level; kept as a live parameter (not deleted) only because <see cref="ForceFieldRadius"/>
        /// itself stays intact.</summary>
        public const float DefaultForceFieldRadiusPerLevel = 0f;

        /// <summary>The bubble's radius at a given Force Field level — level 1 is the DECISION's
        /// pinned 0.75 m (MV-583); with <see cref="DefaultForceFieldRadiusPerLevel"/> now 0, every
        /// level returns the same base radius, but the per-level term is kept live (rather than
        /// deleted) in case a future ticket revives leveled growth.</summary>
        public static float ForceFieldRadius(int level, float baseRadius, float perLevel) =>
            Mathf.Max(0f, baseRadius) + Mathf.Max(0f, perLevel) * Mathf.Max(0, level - 1);

        /// <summary>Power cells Force Field spends on activation (DECISION #2, MV-361; retuned to
        /// free by MV-523) — fixed, not leveled, same reasoning as <see cref="DefaultForceFieldRadius"/>.
        /// </summary>
        public const int DefaultForceFieldActivationCost = 0;

        /// <summary>Damage the level-3 pop deals to everything touching the bubble when it bursts
        /// (DECISION #4: "confirmed in scope", no number pinned) — an authored placeholder until Lee
        /// tunes it, same status <see cref="DefaultWaterBalloonStopDurationSeconds"/> had before its
        /// own number was dialled in.</summary>
        public const float DefaultForceFieldPopDamage = 40f;

        /// <summary>Outward knockback speed, m/s, the level-3 pop shoves every robot touching the
        /// bubble with (DECISION #4) — a real launch, not <see cref="MaxWorlds.Core.DevTuning.SprayKnockback"/>'s
        /// near-zero cosmetic stagger, since this is meant to read as a counter-attack. Authored
        /// placeholder, same status as <see cref="DefaultForceFieldPopDamage"/>.</summary>
        public const float DefaultForceFieldPopKnockbackSpeed = 8f;

        /// <summary>The bubble's absorb cap at a given Force Field level — level 1 is the DECISION's
        /// pinned 60, each level above it adds <paramref name="perLevel"/> more headroom.</summary>
        public static float ForceFieldAbsorbCap(int level, float baseCap, float perLevel) =>
            Mathf.Max(0f, baseCap) + Mathf.Max(0f, perLevel) * Mathf.Max(0, level - 1);

        /// <summary>True once Force Field is leveled enough for its pop to deal damage and knock back
        /// everything touching the bubble (DECISION #4: "stays exactly where the Upgrade track already
        /// scoped it, level 3").</summary>
        public static bool ForceFieldPopDealsDamage(int level) => level >= 3;

        /// <summary>Shimmer band speed at Force Field Level 1 (MV-583, SG1's baseline reading) — same
        /// value as <c>ForceFieldShield.shader</c>'s compiled-in <c>_ShimmerBandSpeed</c> default and
        /// <c>SettingsPanel</c>'s "Shimmer speed" knob default, all three left unchanged by MV-583's
        /// bake (SG1 read 99%, i.e. "unchanged").</summary>
        public const float DefaultForceFieldShimmerBandSpeed = 0.35f;

        /// <summary>Hard ceiling a leveled shimmer speed may reach (MV-583) — mirrors the shader's own
        /// declared <c>_ShimmerBandSpeed ("Shimmer Band Speed", Range(0, 2))</c>; raising this without
        /// also widening that Range would clamp silently at the shader instead of the formula.</summary>
        public const float ForceFieldShimmerBandSpeedCeiling = 2f;

        /// <summary>The bubble's shimmer band speed at a given Force Field level (MV-583: "as it gets
        /// more powerful, increase the shimmer speed" — the visual language that replaces the retired
        /// per-level radius growth, see <see cref="DefaultForceFieldRadiusPerLevel"/>). Level 1 reads
        /// exactly <paramref name="baselineAtLevel1"/>, rising linearly to <paramref name="ceiling"/>
        /// at <paramref name="maxLevel"/> — never above it, since a maxed track lands exactly on the
        /// ceiling rather than overshooting.</summary>
        public static float ForceFieldShimmerBandSpeed(int level, float baselineAtLevel1, float ceiling, int maxLevel)
        {
            int clampedMax = Mathf.Max(1, maxLevel);
            if (clampedMax <= 1) return baselineAtLevel1;
            int clampedLevel = Mathf.Clamp(level, 1, clampedMax);
            float t = (clampedLevel - 1) / (float)(clampedMax - 1);
            return Mathf.Lerp(baselineAtLevel1, ceiling, t);
        }

        /// <summary>BLINKGUARD (MV-426 fusion <c>f_bgd</c>, Energy+Move, HUD slot B): "Teleport leaves
        /// the Force Field behind you, and it pops where you left" — seconds the stationary bubble left
        /// at the departure point survives before popping on its own, since (unlike Max's own bubble)
        /// nothing ever pops it early by absorbing damage down to zero on this slice.</summary>
        public const float DefaultBlinkguardBubbleDurationSeconds = 5f;

        /// <summary>
        /// Applies <paramref name="incoming"/> damage against the bubble's remaining absorb budget.
        /// Pure and side-effect free so the cap-then-leak maths is unit-testable without a live
        /// <see cref="PlayerAbilities"/>: everything up to <paramref name="remainingCap"/> is eaten,
        /// anything past it leaks through to <see cref="MaxWorlds.Player.PlayerHealth"/> unabsorbed —
        /// the field never goes negative and never blocks more than it has left.
        /// </summary>
        public static (float Absorbed, float Leaked) ForceFieldAbsorb(float incoming, float remainingCap)
        {
            float safeIncoming = Mathf.Max(0f, incoming);
            float safeCap = Mathf.Max(0f, remainingCap);
            float absorbed = Mathf.Min(safeIncoming, safeCap);
            return (absorbed, safeIncoming - absorbed);
        }

        // --- The Sentinel (MV-362, restructured MV-422) ---
        //
        // MV-422 deletes the Wall (Blocker) entirely — one sentinel only, the Gunner, now just
        // "Sentinel" — and replaces the old three tracks (Wall Strength/Gunner Power/Deployment
        // Count) with six axes under the RIG's u_sen node: Damage, Range, Health (children of
        // u_sen), then Move, Cost, Slots (children of Damage/Range/Health respectively). Every axis
        // below is keyed by its RIG id, not an enum — see RigState.

        /// <summary>Parts deploying the sentinel costs at u_cst Level 0 (not yet leveled) — 20
        /// (DECISION, Lee 6 Oct 2026, MV-1117: "increase the budget for a sentinel to at least 20"),
        /// superseding MV-623's 5. MV-1117 also moves the currency itself off Power Cells (the scarce
        /// secondary bank Water Balloon/Force Field drain) onto Parts (<see cref="MaxWorlds.Pickups.PickupWallet.PowerCells"/>) —
        /// Lee's own diagnosis: Magneto auto-pulls every Power Cell straight into the Shoulder
        /// Rack/Balloon before a deploy ever gets a chance to spend one, so the ability was
        /// permanently unaffordable with Magneto on. MV-579/MV-623's "do not re-raise [a 0 base cost]"
        /// no longer applies at this base either.</summary>
        public const int DefaultSentinelCost = 20;

        /// <summary>Fraction each Cost (u_cst) level CUTS the deploy cost — same inverse "spend a
        /// level, pay less" shape as <see cref="DefaultRcdaDepletionRatePerLevel"/>. Floored (see
        /// <see cref="SentinelCost"/>) so a maxed track buys a much cheaper deploy, never a free one —
        /// meaningless now the base cost is 0 (MV-579), but left intact for when a future ticket wants
        /// a non-zero base again.</summary>
        public const float DefaultSentinelCostReductionPerLevel = 0.15f;

        /// <summary>The sentinel's deploy cost, power cells, at a given Cost (u_cst) level — level 0
        /// (not yet leveled, u_cst is a stat so this is its un-owned starting point) is the
        /// unmodified base; each level above it shaves off <paramref name="perLevel"/>, floored at
        /// 40% of base. MV-579: no longer floored at a minimum of 1 — a 0 base cost must stay exactly
        /// 0 at every level, not round up to a phantom charge.</summary>
        public static int SentinelCost(int level, int baseCost, float perLevel) =>
            Mathf.RoundToInt(Mathf.Max(0, baseCost) * Mathf.Max(0.4f, 1f - perLevel * Mathf.Max(0, level)));

        /// <summary>The sentinel's HP at Health (u_hp) Level 0 (not yet leveled) — deliberately BELOW
        /// Max's own 200 max HP ("trades durability for damage", the old Gunner's own baseline): a
        /// couple of Bruiser hits (28 dmg each, <see cref="MaxWorlds.Enemies.EnemyArchetype.Bruiser"/>)
        /// or a single Launcher splash (<see cref="MaxWorlds.Enemies.EnemyArchetype.Launcher"/>) puts a
        /// real dent in it.</summary>
        public const float DefaultSentinelBaseHp = 120f;

        /// <summary>Extra HP each Health (u_hp) level adds — same additive "level = bigger number"
        /// shape as <see cref="DefaultForceFieldAbsorbCapPerLevel"/>. u_hp is a stat (spendable from
        /// level 0), unlike the old Wall Strength cap, so level 0 is a real, un-upgraded state, not
        /// an unreachable one.</summary>
        public const float DefaultSentinelHpPerLevel = 30f;

        /// <summary>The sentinel's max HP at a given Health (u_hp) level.</summary>
        public static float SentinelMaxHp(int level, float baseHp, float perLevel) =>
            Mathf.Max(1f, baseHp) + Mathf.Max(0f, perLevel) * Mathf.Max(0, level);

        /// <summary>Sentinel damage per shot at Damage (u_dmg) Level 0 (MV-653) — REPEALS the prior
        /// rule that sentinel damage was always a fraction of Max's CURRENT primary damage, "enforced
        /// structurally, not by a cap that could drift out of date". That rule made the whole u_dmg
        /// track imperceptible once <c>Mathf.RoundToInt</c> display rounded adjacent levels to the same
        /// integer (Lee, device, 2026-09-02: primary reading 4.4, u_dmg maxed 5/5, sentinels still
        /// landing 3). Sentinel damage is now flat and fully independent of Max's Damage track: 2 at
        /// level 0 rising by <see cref="DefaultSentinelDamagePerLevel"/> per level to 7 at level 5.</summary>
        public const float DefaultSentinelBaseDamage = 2f;

        /// <summary>Extra damage each Damage (u_dmg) level adds (MV-653) — flat integer step, no cap
        /// against Max's own output; see <see cref="DefaultSentinelBaseDamage"/>.</summary>
        public const float DefaultSentinelDamagePerLevel = 1f;

        /// <summary>The sentinel's actual per-shot damage right now (MV-653) — flat base plus a flat
        /// per-level step, independent of Max's primary damage. Lands on an integer at every level so
        /// the HUD's <c>Mathf.RoundToInt</c> display is lossless.</summary>
        public static float SentinelDamagePerShot(int level, float baseDamage, float perLevel) =>
            Mathf.Max(0f, baseDamage) + Mathf.Max(0f, perLevel) * Mathf.Max(0, level);

        /// <summary>How far the sentinel's auto-fire reaches at Range (u_rng) Level 0 — a little past
        /// the primary's own authored base reach (<see cref="MaxWorlds.Combat.WaterBlaster.DefaultRange"/>,
        /// 5 m) so a placed turret threatens the space around it, not just an adjacent robot.</summary>
        public const float DefaultSentinelRange = 7f;

        /// <summary>Extra auto-fire reach each Range (u_rng) level adds.</summary>
        public const float DefaultSentinelRangePerLevel = 1.5f;

        /// <summary>The sentinel's auto-fire reach at a given Range (u_rng) level.</summary>
        public static float SentinelRange(int level, float baseRange, float perLevel) =>
            Mathf.Max(0f, baseRange) + Mathf.Max(0f, perLevel) * Mathf.Max(0, level);

        /// <summary>Seconds between sentinel shots — fixed, not one of the six leveled axes.</summary>
        public const float DefaultSentinelFireInterval = 0.35f;

        /// <summary>OVERCHARGE (MV-426 fusion <c>f_ovc</c>, Energy+Support, HUD slot U): "the Sentinel
        /// runs off your cells: double rate of fire while you have charge to spend" — half the normal
        /// interval between shots while forged AND at least one power cell is banked, the ordinary
        /// interval otherwise. Pure so the halving rule is unit-testable without a live
        /// <see cref="MaxWorlds.Arena.Sentinel"/>.</summary>
        public static float SentinelFireInterval(float baseInterval, bool overchargeActive) =>
            overchargeActive ? baseInterval * 0.5f : baseInterval;

        /// <summary>How fast the sentinel follows Max at a given Move (u_mov, RIG label "SPEED")
        /// level, m/s — per-level rate above the level-1 floor (MV-675: "let's have them move to
        /// begin with", so a sentinel now follows even before a player spends on this axis).</summary>
        public const float DefaultSentinelMoveSpeedPerLevel = 1.2f;

        /// <summary>True once the sentinel should follow Max at all (Move level &gt;= 1).</summary>
        public static bool SentinelCanMove(int level) => level >= 1;

        /// <summary>The sentinel's follow speed at a given Move (u_mov) level, m/s — MV-675: level 0
        /// now yields the same rate as level 1 (a floor, not a fresh slope step), rising linearly
        /// above it exactly as before.</summary>
        public static float SentinelMoveSpeed(int level, float perLevel) =>
            Mathf.Max(0f, perLevel) * Mathf.Max(1, level);

        /// <summary>How far behind Max the sentinel holds station while following, metres — close
        /// enough to stay useful, far enough that it never crowds his own hitbox/aim.</summary>
        public const float DefaultSentinelStandoffDistance = 2.5f;

        /// <summary>One frame of the sentinel's follow-at-a-standoff-distance movement (MV-422) — pure
        /// so the step is unit-testable without a live Transform. Moves <paramref name="current"/>
        /// toward <paramref name="target"/> at <paramref name="speed"/>, but only far enough to close
        /// to <paramref name="standoff"/> metres away — it never walks into Max's own feet, and holds
        /// still (no overshoot/jitter) once already within the standoff band.</summary>
        public static Vector3 SentinelStandoffStep(Vector3 current, Vector3 target, float standoff, float speed, float dt)
        {
            Vector3 toTarget = target - current;
            float distance = toTarget.magnitude;
            float excess = distance - Mathf.Max(0f, standoff);
            if (excess <= 0f || speed <= 0f || dt <= 0f) return current;

            float step = Mathf.Min(excess, speed * dt);
            return current + toTarget.normalized * step;
        }

        /// <summary>How close Max has to walk before a sentinel steps aside (MV-579, Lee's playtest
        /// ask: "it should react to Max walking towards it"). Independent of the Move (u_mov) axis —
        /// even a sentinel that hasn't earned the follow behaviour still owes Max a dodge; only actual
        /// blocking is what <c>Physics.IgnoreCollision</c> at deploy time guarantees against.</summary>
        public const float DefaultSentinelReactDistance = 1.5f;

        /// <summary>How far a sentinel's reactive sidestep carries it — comfortably past
        /// <see cref="DefaultSentinelReactDistance"/> so it doesn't immediately re-trigger the moment
        /// the step finishes.</summary>
        public const float DefaultSentinelSidestepDistance = 1.2f;

        /// <summary>How fast the reactive sidestep itself plays out, m/s — quicker than the ordinary
        /// follow speed (<see cref="DefaultSentinelMoveSpeedPerLevel"/>'s level-1 rate is 1.2 m/s) so
        /// the dodge reads as a deliberate "get out of the way", not a lazy drift.</summary>
        public const float DefaultSentinelSidestepSpeed = 4f;

        /// <summary>Where a sidestep carries the sentinel to, clear of Max's path (MV-579) — pure so
        /// the dodge direction is unit-testable without a live Transform. Steps perpendicular to
        /// <paramref name="approacherForward"/> (Max's own facing — the direction he is walking INTO,
        /// not merely the direction he happens to stand relative to the sentinel), toward whichever
        /// side the sentinel already leans, so a sentinel standing slightly left of Max's path steps
        /// further left rather than crossing in front of him. All maths flattened to the XZ plane —
        /// this is a top-down game and Y is never meant to move.</summary>
        public static Vector3 SentinelSidestepTarget(Vector3 sentinelPos, Vector3 approacherPos,
            Vector3 approacherForward, float sidestepDistance)
        {
            Vector3 toSentinel = new Vector3(sentinelPos.x - approacherPos.x, 0f, sentinelPos.z - approacherPos.z);

            Vector3 forward = new Vector3(approacherForward.x, 0f, approacherForward.z);
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
            forward.Normalize();

            Vector3 right = new Vector3(forward.z, 0f, -forward.x); // 90 degrees clockwise, XZ plane
            float side = Vector3.Dot(toSentinel, right) >= 0f ? 1f : -1f;

            return sentinelPos + right * side * Mathf.Max(0f, sidestepDistance);
        }

        /// <summary>One frame of mutual separation among sentinels (MV-615): the standoff-follow step
        /// (<see cref="SentinelStandoffStep"/>) puts every following sentinel on the SAME ring around
        /// Max with no regard for where its neighbours already are, so two placed close together
        /// converge onto the same point on that ring — the placement clearance check only ever ran at
        /// spawn time. If <paramref name="current"/> is closer than <paramref name="minSeparation"/> to
        /// any position in <paramref name="others"/>, steps directly away from the NEAREST such
        /// neighbour at <paramref name="speed"/> m/s — nearest first, one at a time, rather than summing
        /// every neighbour's push, so a sentinel boxed in by two others still moves toward daylight
        /// instead of stalling on a cancelling sum. Two exactly-coincident positions (distance 0, no
        /// direction to normalize) push along a fixed <see cref="Vector3.right"/> rather than producing
        /// a NaN. Pure so it's testable without a live Transform, same shape as
        /// <see cref="SentinelStandoffStep"/>.</summary>
        public static Vector3 SentinelSeparationStep(Vector3 current, IReadOnlyList<Vector3> others,
            float minSeparation, float speed, float dt)
        {
            if (speed <= 0f || dt <= 0f || others == null) return current;

            Vector3 nearestAway = Vector3.zero;
            float nearestDist = float.MaxValue;
            bool tooClose = false;

            for (int i = 0; i < others.Count; i++)
            {
                Vector3 away = current - others[i]; away.y = 0f;
                float dist = away.magnitude;
                if (dist >= minSeparation) continue;
                if (dist < nearestDist)
                {
                    nearestDist = dist;
                    nearestAway = dist > 1e-4f ? away.normalized : Vector3.right;
                    tooClose = true;
                }
            }

            if (!tooClose) return current;

            float step = Mathf.Min(minSeparation - nearestDist, speed * dt);
            return current + nearestAway * step;
        }

        /// <summary>How many sentinels Max may have deployed at once, at a given Slots (u_slt) level.
        /// MV-623: <c>1 + max(0, level)</c>, replacing the old <c>Mathf.Max(1, level)</c> shape whose
        /// level 0-&gt;1 step bought nothing (the unlock itself already granted 1 slot, so level 1 also
        /// read as 1). Every level now buys exactly one slot, no dead step.</summary>
        public static int SentinelDeploymentSlots(int level) => 1 + Mathf.Max(0, level);

        // --- Magneto (MV-422, e_mag) ---

        /// <summary>Cell pull radius at Magneto Level 1, metres (MV-422: "3 m at level 1").</summary>
        public const float DefaultMagnetoPullRadiusBase = 3f;

        /// <summary>Extra pull radius each Magneto level beyond L1 adds (MV-422: "+2 m per level to
        /// 11 m at level 5" — 3 + 2*4 = 11).</summary>
        public const float DefaultMagnetoPullRadiusPerLevel = 2f;

        /// <summary>How fast a caught power cell flies to Max, m/s — fast enough to read as "pulled",
        /// not a lazy drift.</summary>
        public const float DefaultMagnetoPullSpeed = 10f;

        /// <summary>Magneto's pull radius at a given level — 0 while unowned (level 0), so an
        /// un-drafted Magneto pulls nothing.</summary>
        public static float MagnetoPullRadius(int level, float baseRadius, float perLevel) =>
            level <= 0 ? 0f : Mathf.Max(0f, baseRadius) + Mathf.Max(0f, perLevel) * Mathf.Max(0, level - 1);

        /// <summary>Seconds a sentinel must go without taking a hit before its passive regen starts
        /// (MV-398, same-day reversal of MV-362's "no repair" DECISION — passive only, still no
        /// player-triggered repair). The ticket asked for a rate "consistent with the game's existing
        /// pacing" rather than a fresh number, so this aliases <see cref="PlayerTuning.RegenDelay"/>
        /// outright — Max's own out-of-combat regen (YT-80) IS that pacing.</summary>
        public const float DefaultSentinelRegenDelaySeconds = PlayerTuning.RegenDelay;

        /// <summary>HP/sec a sentinel heals at Health (u_hp)'s own top level, once the delay has
        /// elapsed (MV-398) — same reuse as <see cref="DefaultSentinelRegenDelaySeconds"/>, aliasing
        /// <see cref="PlayerTuning.RegenPerSec"/>. MV-633 retargeted this from a flat, always-on rate
        /// to the CEILING of <see cref="SentinelRegenPerSec"/>'s level scale — Lee: "They recover life
        /// too quickly (even when the sentinel health ability has not been obtained)." A flat rate
        /// rather than a percentage means a beefier upgraded Wall takes longer to top up than a fresh
        /// one — more HP costs more time to heal, same as it costs more to whittle down.</summary>
        public const float DefaultSentinelRegenPerSec = PlayerTuning.RegenPerSec;

        /// <summary>HP/sec a sentinel heals at Health (u_hp) Level 1 — the floor of
        /// <see cref="SentinelRegenPerSec"/>'s level scale (MV-633).</summary>
        public const float DefaultSentinelRegenPerSecAtLevel1 = 1.0f;

        /// <summary>The sentinel's regen rate (HP/sec) at a given Health (u_hp) level (MV-633) — gated
        /// behind actually having drafted the ability: an un-leveled (level 0) sentinel does not regen
        /// at all, where before <see cref="MaxWorlds.Arena.Sentinel"/>'s <c>Update</c> passed the flat
        /// <see cref="DefaultSentinelRegenPerSec"/> ceiling regardless of whether Health had ever been
        /// picked. Scales linearly from <paramref name="atLevel1"/> at level 1 up to
        /// <paramref name="atMaxLevel"/> at <paramref name="maxLevel"/> (u_hp's own cap from
        /// <c>rig_board.json</c>, read live via <see cref="RigBoard.MaxLevel"/> rather than hardcoded,
        /// so a future retune of u_hp's cap can't silently miss this ceiling) — same
        /// "scale the per-level step to the board's own cap" shape the ticket asked for.</summary>
        public static float SentinelRegenPerSec(int level, int maxLevel, float atLevel1, float atMaxLevel)
        {
            if (level <= 0) return 0f;
            int levelSpan = Mathf.Max(1, maxLevel - 1);
            float step = (atMaxLevel - atLevel1) / levelSpan;
            return atLevel1 + step * Mathf.Max(0, level - 1);
        }

        // ---------------------------------------------------------------- Orbitals (MV-1236)

        /// <summary>Orb count at ORBS (<c>s_orb</c>) Level 1 — the ticket's own "orbs 2,3,4,5" table.</summary>
        public const int DefaultOrbitalsBaseOrbCount = 2;

        /// <summary>One more orb each ORBS level above 1, up to the board's own cap (5 orbs total at
        /// Level 4) — the ticket's own "Cap: At most 5 orbs".</summary>
        public const int DefaultOrbitalsOrbCountPerLevel = 1;

        /// <summary>How many orbs circle Max at a given ORBS track level — same flat base-plus-step
        /// shape as <see cref="ShoulderRackRocketDamage"/>. Every track here is owned from level 1
        /// (<see cref="OrbitalsTrackKind"/>'s class doc), so this does not treat level 0 specially.</summary>
        public static int OrbitalsOrbCount(int level, int baseCount, int perLevel) =>
            Mathf.Max(0, baseCount) + Mathf.Max(0, perLevel) * Mathf.Max(0, Mathf.Max(1, level) - 1);

        /// <summary>Orbit radius, metres, at REACH (<c>s_rad</c>) Level 1 — the ticket's own
        /// "1.8, 2.2, 2.6, 3.0 m".</summary>
        public const float DefaultOrbitalsBaseReachMetres = 1.8f;

        /// <summary>Extra orbit radius each REACH level above 1 — the ticket's own +0.4m/level.</summary>
        public const float DefaultOrbitalsReachPerLevel = 0.4f;

        /// <summary>The orbit radius at a given REACH track level, metres.</summary>
        public static float OrbitalsReachMetres(int level, float baseMetres, float perLevel) =>
            Mathf.Max(0f, baseMetres) + Mathf.Max(0f, perLevel) * Mathf.Max(0, Mathf.Max(1, level) - 1);

        /// <summary>Damage dealt per touch at POWER (<c>s_odm</c>) Level 1 — the ticket's own
        /// "10,14,18,22,26 a touch".</summary>
        public const float DefaultOrbitalsBaseTouchDamage = 10f;

        /// <summary>Extra touch damage each POWER level above 1 — the ticket's own +4/level.</summary>
        public const float DefaultOrbitalsTouchDamagePerLevel = 4f;

        /// <summary>Damage dealt when an orb touches an enemy, at a given POWER track level.</summary>
        public static float OrbitalsTouchDamage(int level, float baseDamage, float perLevel) =>
            Mathf.Max(0f, baseDamage) + Mathf.Max(0f, perLevel) * Mathf.Max(0, Mathf.Max(1, level) - 1);

        /// <summary>Orbit speed, degrees/sec, at SPIN (<c>s_spd</c>) Level 1 — the ticket's own
        /// "180,220,260,300".</summary>
        public const float DefaultOrbitalsBaseSpinDegPerSec = 180f;

        /// <summary>Extra orbit speed each SPIN level above 1 — the ticket's own +40 deg/s/level.</summary>
        public const float DefaultOrbitalsSpinPerLevel = 40f;

        /// <summary>The orbit's angular speed at a given SPIN track level, degrees/sec.</summary>
        public static float OrbitalsSpinDegPerSec(int level, float baseDegPerSec, float perLevel) =>
            Mathf.Max(0f, baseDegPerSec) + Mathf.Max(0f, perLevel) * Mathf.Max(0, Mathf.Max(1, level) - 1);
    }
}
