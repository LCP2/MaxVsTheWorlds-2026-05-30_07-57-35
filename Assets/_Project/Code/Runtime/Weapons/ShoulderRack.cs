using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.VFX;

namespace MaxWorlds.Weapons
{
    /// <summary>
    /// World 2's Shoulder Rack (MV-694) — a mini rocket launcher on Max's shoulder that fires itself at
    /// the nearest awake robot in range, one thumb never leaving the stick. Self-attaches from
    /// <see cref="MaxWorlds.Player.PlayerController.Awake"/>, same code-driven-scenes rule
    /// <see cref="PlayerAbilities"/> follows, and is a total no-op while
    /// <see cref="WeaponSystemState.SecondaryKind"/> still reads <see cref="SecondaryKind.WaterBalloon"/>
    /// (World 1) or the rack's own root track (<c>s_rkt</c>) is unowned — MV-689's morph and THE RIG
    /// purchase are what flip those, neither of which this ticket implements.
    ///
    /// <c>s_clu</c> (cluster bomblets on impact) has its own dedicated RIG node on
    /// <c>rig_board.world2.json</c>, a child of <c>s_rld</c> (MV-768: this comment was true of World 1's
    /// board only — World 2's board defines <c>s_clu</c>, and this class had never been updated to read
    /// it, so the bomblet code below ran off a maxed Salvo track instead and the node itself did
    /// nothing).
    ///
    /// MV-702 resolves the deviation this class used to carry: the mount mesh now lives on
    /// <see cref="MaxWorlds.VFX.MaxRig"/> (built once in <see cref="MaxWorlds.VFX.MaxBody.Build"/>,
    /// alongside the LPPE gadget it's welded to), reading <see cref="IsBought"/>/
    /// <see cref="ReloadFraction01"/> off this component instead of owning a placeholder GameObject
    /// itself — which also fixes the tint bug the old placeholder had (built on Max's own
    /// <c>IDamageable</c> GameObject, <see cref="MaxWorlds.Rendering.CharacterSkinDirector"/> repainted
    /// it flat with him; <c>MaxRig</c> is a scene-root object outside any <c>IDamageable</c>, exactly
    /// the trap its own class doc warns about).
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    [MaxWorlds.Core.PerfSection("weapons")]
    public sealed class ShoulderRack : MonoBehaviour
    {
        private const float RangeMeters = 12f;
        private const float RocketSpeed = 12f;   // MV-1025: was 10 (MV-1003) — Lee wants the rocket to read as a visual event, not the original 14

        /// <summary>MV-842: the fallback muzzle offset off Max's root — "the rack's tube tips on Max
        /// ... if a tip transform is not available, use Max's root + 0.5m to his right + 0.6m up."
        /// <see cref="MaxWorlds.VFX.MaxRig"/> doesn't expose its rack mesh's own tube-tip transforms, so
        /// this is the documented substitute rather than new plumbing across the Weapons/VFX seam.</summary>
        private const float MuzzleRightOffset = 0.5f;
        private const float MuzzleUpOffset = 0.6f;

        // Starts at the base reload so the very first salvo waits a full reload window rather than
        // firing on the first tick — a field initializer, not Awake, since EditMode never runs Awake
        // (MV694ShoulderRackTests adds this component directly).
        private float _reloadCooldown = AbilityTuning.DefaultShoulderRackBaseReloadSeconds;

        /// <summary>Whether the rack is bought — <c>s_rkt</c> reaches L1 — the resolved value
        /// <see cref="MaxWorlds.VFX.MaxRig"/> reads to show/hide its mount mesh (AC2, carried over from
        /// MV-694's own placeholder).</summary>
        public bool IsBought => WeaponSystemState.ShoulderRackTrackLevel(ShoulderRackTrackKind.RocketDamage) >= 1;

        /// <summary>0 right after a salvo fires, 1 once the reload window has fully elapsed — what
        /// <c>MaxRig</c> lerps its tube glow across ("tubes glow as they reload"). 0 while unbought.</summary>
        public float ReloadFraction01
        {
            get
            {
                if (!IsBought) return 0f;
                float total = ReloadSecondsNow(WeaponSystemState.ShoulderRackTrackLevel(ShoulderRackTrackKind.RocketDamage));
                return total <= 0f ? 1f : 1f - Mathf.Clamp01(_reloadCooldown / total);
            }
        }

        private void Update() => Tick(Time.deltaTime);

        /// <summary>A salvo rocket queued to leave the tube later than its siblings (MV-770) — the
        /// staggered-launch state a real <see cref="Update"/>/<see cref="Tick"/> loop needs that a
        /// single same-frame for-loop never did.</summary>
        private struct PendingLaunch
        {
            public float Delay;
            public Transform Target;
            public float Damage;
            public float Splash;
            public bool Cluster;

            /// <summary>MV-842: alternates right/left per rocket in the salvo (see
            /// <see cref="QueueSalvo"/>) so successive rockets fan out on opposite sides of the aim
            /// line instead of all leaving on the same offset arc.</summary>
            public bool LaunchRight;
        }

        private readonly List<PendingLaunch> _pending = new List<PendingLaunch>();

        /// <summary>The auto-fire salvo loop, pulled out of <see cref="Update"/> as an explicit-dt
        /// method so a test can drive deterministic time without a live PlayerLoop — same split
        /// <see cref="MaxWorlds.Arena.Sentinel"/>'s own fire-cooldown tick uses. Public for
        /// <c>MV694ShoulderRackTests</c>, same visibility <see cref="MaxWorlds.Enemies.HomingMissile.ClearTrailForRespawn"/>
        /// uses for its own test-only entry point.</summary>
        public void Tick(float dt)
        {
            TickFireDecision(dt);

            // Runs AFTER the decision above, not before: a fresh salvo's own delay-0 first rocket must
            // leave on this SAME Tick call, matching the pre-MV-770 immediate-fire timing exactly (see
            // MV694ShoulderRackTests's own float-overshoot margin, which assumes exactly that).
            ProcessPendingLaunches(dt);
        }

        private void TickFireDecision(float dt)
        {
            int rocketLevel = WeaponSystemState.ShoulderRackTrackLevel(ShoulderRackTrackKind.RocketDamage);

            if (WeaponSystemState.SecondaryKind != SecondaryKind.ShoulderRack) return;
            if (rocketLevel < 1) return;   // s_rkt unowned — the rack isn't bought yet

            _reloadCooldown -= dt;
            if (_reloadCooldown > 0f) return;

            RobotEnemy target = NearestAwakeRobotInRange();
            if (target == null) return;   // no target — stays loaded, doesn't burn parts waiting

            // A salvo costs one cell; with none left the rack stays silent (HUD reads EMPTY) — but the
            // reload window still elapsed, so the next attempt is another full ReloadSeconds away, not
            // a busy-retry every frame.
            if (!PickupWallet.TrySpendPowerCellSecondary())
            {
                _reloadCooldown = ReloadSecondsNow(rocketLevel);
                return;
            }

            QueueSalvo(target, rocketLevel);
            _reloadCooldown = ReloadSecondsNow(rocketLevel);
        }

        /// <summary>Counts every queued launch's delay down and fires the ones that have come due.
        /// Runs every <see cref="Tick"/> regardless of whether the rack is still equipped/bought —
        /// once a salvo is decided, the rockets already committed to leaving finish leaving.</summary>
        private void ProcessPendingLaunches(float dt)
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                PendingLaunch p = _pending[i];
                p.Delay -= dt;
                if (p.Delay > 0f)
                {
                    _pending[i] = p;
                    continue;
                }

                _pending.RemoveAt(i);
                Vector3 origin = MuzzleOrigin();
                PlayerRocket.Fire(origin, p.Target, RocketSpeed, p.Damage, p.Splash, p.Cluster, p.LaunchRight);

                Vector3 aim = p.Target != null ? p.Target.position - origin : transform.forward;
                HudSignals.EmitRocketMuzzle(origin, aim);   // MV-770: one flash per rocket
            }
        }

        /// <summary>MV-842 item 1: the rack's tube tips on Max, not his root — see the fallback offset's
        /// own doc comment above for why this is a fixed offset rather than a rig-sourced transform.</summary>
        private Vector3 MuzzleOrigin() =>
            MaxWorlds.VFX.MaxSockets.SecondaryOrigin(this,   // MV-1609: the rack's real tube tips when Max has a rig
                transform.position + transform.right * MuzzleRightOffset + transform.up * MuzzleUpOffset);

        private static float ReloadSecondsNow(int rocketLevel) => AbilityTuning.ShoulderRackReloadSeconds(
            WeaponSystemState.ShoulderRackTrackLevel(ShoulderRackTrackKind.Reload),
            AbilityTuning.DefaultShoulderRackBaseReloadSeconds,
            AbilityTuning.DefaultShoulderRackReloadFloorSeconds,
            WeaponCatalog.MaxLevel(ShoulderRackTrackKind.Reload));

        /// <summary>MV-1028: the "never fires" bug MV-832 fixed for the Sentinel, reproduced here —
        /// a 12m <c>Physics.OverlapSphereNonAlloc</c> against every layer into a 16-slot buffer let a
        /// cluttered World 3 room (pillars, walls, deck slabs, dressing, Sentinels) fill every slot
        /// before a single robot was ever returned, so the rack almost never found a target despite
        /// awake robots standing right next to Max. Candidates now come from
        /// <see cref="RobotEnemy.Active"/>, filtered exactly as before (alive, not dormant,
        /// <see cref="CombatLevel.SameLevel"/>, within <see cref="RangeMeters"/>) — no physics query,
        /// no allocation per call.
        ///
        /// MV-1048: a candidate also needs a clear <see cref="HomingSteering.BlockedByGeometry"/> segment
        /// from the rack's own muzzle to the robot's centre — the same geometry test
        /// <see cref="PlayerRocket"/> dies on in flight, so selection and flight can't disagree. Without
        /// this, a robot locked behind a closed gate or wall burned every rocket in the salvo on the
        /// obstruction instead of ever reaching it.</summary>
        private RobotEnemy NearestAwakeRobotInRange()
        {
            float rangeSq = RangeMeters * RangeMeters;
            MapData map = EnemyNavigation.Map;
            Vector3 origin = MuzzleOrigin();
            RobotEnemy best = null;
            float bestSq = float.MaxValue;

            IReadOnlyList<RobotEnemy> active = RobotEnemy.Active;
            for (int i = 0; i < active.Count; i++)
            {
                RobotEnemy robot = active[i];
                if (robot == null || !robot.IsAlive || robot.IsDormant) continue;
                // MV-1559: a hidden (non-damageable) Grate Lurker is invisible to the rack.
                if (!robot.IsDamageable) continue;
                // MV-1089: never lock a robot a TRAP is holding or has converted — held is still
                // Team.Enemy (IsTrapHeld catches it), captured flips to Team.Player (the Team check
                // catches it), same two-part exclusion WaterBlaster/Undertow already apply.
                if (robot.Team != Team.Enemy || robot.IsTrapHeld) continue;
                // MV-1642: a robot standing outside its own area (behind a wall, in the void) is never a target.
                if (robot.IsOutsideOwnArea) continue;
                // MV-944: the rack never locks a robot standing on the other combat level.
                if (!CombatLevel.SameLevel(map, transform.position, robot.transform.position)) continue;

                float d = (robot.transform.position - transform.position).sqrMagnitude;
                if (d > rangeSq) continue;
                if (PlayerRocket.CruisePathBlocked(origin, robot.transform.position)) continue; // MV-1562
                if (d < bestSq) { bestSq = d; best = robot; }
            }
            return best;
        }

        /// <summary>Decides the salvo's numbers once and queues its rockets to leave staggered across
        /// <see cref="CombatVfxTuning.ShoulderRackSalvoWindowSeconds"/> (MV-770) rather than firing them
        /// all on this frame — spread evenly across the window by count, not at a fixed interval, so
        /// the window stays this exact length whatever <c>s_sal</c>'s current level is worth.</summary>
        private void QueueSalvo(RobotEnemy target, int rocketLevel)
        {
            int salvoLevel = WeaponSystemState.ShoulderRackTrackLevel(ShoulderRackTrackKind.Salvo);
            int salvoCount = AbilityTuning.ShoulderRackSalvoCount(salvoLevel, AbilityTuning.DefaultShoulderRackMaxSalvoCount);

            // MV-1106: World 3's own (lower) rocket damage, read off RigBoard.ActiveWorldIndex the same
            // way RigFusionState already scopes itself to the active world — World 1/2 are untouched.
            int worldIndex = RigBoard.ActiveWorldIndex;
            float damage = AbilityTuning.ShoulderRackRocketDamageAt(worldIndex, rocketLevel);

            // Shared with the Water Balloon (both are SECONDARY-family splash weapons off s_spl) — see
            // ShoulderRackTrackKind's class doc for why this reads WaterBalloonTrackLevel directly
            // rather than a fourth Shoulder Rack track.
            float splash = AbilityTuning.ShoulderRackSplashRadius(
                WeaponSystemState.WaterBalloonTrackLevel(WaterBalloonTrackKind.SplashArea),
                AbilityTuning.DefaultShoulderRackBaseSplashRadius, AbilityTuning.DefaultShoulderRackMaxSplashRadius,
                WeaponCatalog.MaxLevel(WaterBalloonTrackKind.SplashArea));

            // MV-768: gated on s_clu's own level, the same way s_spl/s_sal/s_rld are read -- not a
            // maxed Salvo track (the stale pre-fix shape this class's own doc used to describe).
            bool cluster = WeaponSystemState.ShoulderRackTrackLevel(ShoulderRackTrackKind.Cluster) >= 1;

            float spacing = salvoCount > 1
                ? CombatVfxTuning.ShoulderRackSalvoWindowSeconds / (salvoCount - 1)
                : 0f;

            for (int i = 0; i < salvoCount; i++)
            {
                _pending.Add(new PendingLaunch
                {
                    Delay = spacing * i,
                    Target = target.transform,
                    Damage = damage,
                    Splash = splash,
                    Cluster = cluster,
                    LaunchRight = i % 2 == 0,   // MV-842: alternates right/left across the salvo
                });
            }
        }
    }
}
