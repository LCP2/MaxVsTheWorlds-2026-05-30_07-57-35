using System;
using System.Collections.Generic;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Save;

namespace MaxWorlds.Weapons
{
    /// <summary>
    /// The re-cut's weapon/ability backbone (WV-230). MV-422 collapses what used to be four separate
    /// per-enum dictionaries (<see cref="WeaponTrackKind"/>, the old <c>WaterBalloonTrackKind</c>
    /// dictionary, the old <c>SentinelTrackKind</c> dictionary, <see cref="AbilityKind"/>) into one
    /// shared node model, <see cref="RigState"/>, keyed by THE RIG's own string ids
    /// (<see cref="RigBoard"/>) — this class is now a thin, enum-typed compatibility layer over that
    /// single source of truth, so every existing call site (<c>WaterBlaster</c>, <c>WeaponsScreen</c>,
    /// <c>HudController</c>, ...) keeps compiling unchanged while the actual levels/gating live in one
    /// place. THE RIG's canonical <c>rig_board.json</c> names exactly 22 abilities (MV-597: 23 -&gt; 22,
    /// PIERCE deleted), none of them a global cooldown-reduction ability — the old Weapon Cooldown
    /// AbilityKind, which had no node here since MV-422 and so could never be acquired, was removed
    /// outright by MV-728 rather than left as permanent dead weight.
    /// </summary>
    public static class WeaponSystemState
    {
        // MV-333: the order abilities were actually granted in, not the catalog's fixed order — the
        // weapons screen's slots are keyed off this so a slot, once filled, never moves when a later
        // ability is acquired. RigState has no concept of "acquisition order" (it is a tree, not a
        // queue), so this stays local state here, alongside the enum<->id mapping.
        private static readonly List<AbilityKind> s_acquisitionOrder = new List<AbilityKind>();

        /// <summary>Fired whenever a track levels up, an ability is acquired, an ability levels up, or
        /// the state is reset. Systems that cache a derived value rebuild on this.</summary>
        public static event Action Changed;

        private static WeaponCatalog.PrimaryKind s_activePrimary = WeaponCatalog.PrimaryKind.Rcda;

        /// <summary>Which primary Max is currently firing (MV-708) — the RCDA from run start; MV-689
        /// flips this to <see cref="WeaponCatalog.PrimaryKind.Lppe"/> for the rest of the campaign once
        /// World 2 begins.</summary>
        public static WeaponCatalog.PrimaryKind ActivePrimary
        {
            get => s_activePrimary;
            set
            {
                if (s_activePrimary == value) return;
                s_activePrimary = value;
                Changed?.Invoke();
            }
        }

        private static SecondaryKind s_secondaryKind = SecondaryKind.WaterBalloon;

        /// <summary>Which weapon occupies the SECONDARY slot (MV-694) — the Water Balloon from run
        /// start, flipped to the Shoulder Rack by MV-689's morph once World 2 begins. Only one is ever
        /// live: <see cref="PlayerAbilities.TryThrowWaterBalloon"/> no-ops unless this reads
        /// <see cref="SecondaryKind.WaterBalloon"/>.</summary>
        public static SecondaryKind SecondaryKind
        {
            get => s_secondaryKind;
            set
            {
                if (s_secondaryKind == value) return;
                s_secondaryKind = value;
                Changed?.Invoke();
            }
        }

        // ---------------------------------------------------------------- enum <-> RIG id mapping

        private static string MapId(WeaponTrackKind kind) => kind switch
        {
            WeaponTrackKind.Range => "p_rng",
            WeaponTrackKind.Spread => "p_spr",
            WeaponTrackKind.Damage => "p_dmg",
            WeaponTrackKind.Capacity => "p_flw",
            _ => null,
        };

        private static string MapId(WaterBalloonTrackKind kind) => kind switch
        {
            WaterBalloonTrackKind.Range => "s_lob",
            WaterBalloonTrackKind.SplashArea => "s_spl",
            WaterBalloonTrackKind.RepeatFire => "s_rte",
            _ => null,
        };

        /// <summary>MV-694: the Shoulder Rack's own SECONDARY-family ids — see
        /// <see cref="ShoulderRackTrackKind"/>'s class doc for why splash isn't mapped here (it reuses
        /// <c>s_spl</c> via <see cref="WaterBalloonTrackLevel"/> directly).</summary>
        private static string MapId(ShoulderRackTrackKind kind) => kind switch
        {
            ShoulderRackTrackKind.RocketDamage => "s_rkt",
            ShoulderRackTrackKind.Salvo => "s_sal",
            ShoulderRackTrackKind.Reload => "s_rld",
            ShoulderRackTrackKind.Cluster => "s_clu",
            _ => null,
        };

        /// <summary>MV-768: the LPPE's own PRIMARY-family tracks with no legacy enum equivalent — see
        /// <see cref="LppeTrackKind"/>'s class doc for why these aren't folded into
        /// <see cref="MapId(WeaponTrackKind)"/>.</summary>
        private static string MapId(LppeTrackKind kind) => kind switch
        {
            LppeTrackKind.Rate => "p_rof",
            LppeTrackKind.Arc => "p_frk",
            LppeTrackKind.Capacity => "p_cap",
            _ => null,
        };

        /// <summary>MV-1195: the City's RICOCHET own PRIMARY-family tracks with no legacy enum
        /// equivalent — see <see cref="RicochetTrackKind"/>'s class doc for why these aren't folded
        /// into <see cref="MapId(WeaponTrackKind)"/>/<see cref="MapId(LppeTrackKind)"/>.</summary>
        private static string MapId(RicochetTrackKind kind) => kind switch
        {
            RicochetTrackKind.Ricochets => "p_ric",
            RicochetTrackKind.Aiming => "p_aim",
            RicochetTrackKind.Rate => "p_rof",
            RicochetTrackKind.Capacity => "p_cap",
            _ => null,
        };

        /// <summary>MV-1654: UNDERTOW's own PRIMARY-family tracks - see <see cref="UndertowTrackKind"/>.</summary>
        private static string MapId(UndertowTrackKind kind) => kind switch
        {
            UndertowTrackKind.Capacity => "p_cap",
            _ => null,
        };

        /// <summary>MV-1210: World 5's LIGHT MISSILE own PRIMARY-family tracks with no legacy enum
        /// equivalent — see <see cref="LightMissileTrackKind"/>'s class doc for why these aren't folded
        /// into <see cref="MapId(WeaponTrackKind)"/>/<see cref="MapId(RicochetTrackKind)"/>.</summary>
        private static string MapId(LightMissileTrackKind kind) => kind switch
        {
            LightMissileTrackKind.Count => "p_cnt",
            LightMissileTrackKind.Tracking => "p_trk",
            LightMissileTrackKind.Rate => "p_rof",
            LightMissileTrackKind.Capacity => "p_cap",
            _ => null,
        };

        /// <summary>MV-1236: World 5's Orbitals own SECONDARY-family ids — see
        /// <see cref="OrbitalsTrackKind"/>'s class doc for how this subtree replaces Shoulder Rack's on
        /// <c>rig_board.ship.json</c>.</summary>
        private static string MapId(OrbitalsTrackKind kind) => kind switch
        {
            OrbitalsTrackKind.OrbCount => "s_orb",
            OrbitalsTrackKind.Reach => "s_rad",
            OrbitalsTrackKind.Power => "s_odm",
            OrbitalsTrackKind.Spin => "s_spd",
            _ => null,
        };

        private static string MapId(AbilityKind kind) => kind switch
        {
            AbilityKind.Speed => "m_spd",
            AbilityKind.Teleport => "m_tp",
            AbilityKind.WaterBalloon => "s_bal",
            AbilityKind.ForceField => "e_ff",
            AbilityKind.Sentinels => "u_sen",
            _ => null,
        };

        // ---------------------------------------------------------------- RCDA tracks

        /// <summary>An RCDA track's current level — <c>p_dmg</c> starts at 1 (run start), the rest at
        /// 0 until reached/spent (MV-422: only <c>p_dmg</c> is owned at run start now; Range/Spread/
        /// Flow are stats that become spendable once their own parent is at level &gt;= 1).</summary>
        public static int TrackLevel(WeaponTrackKind kind) => RigState.Level(MapId(kind));

        /// <summary>Spend a part to raise a track by one level (WV-228). Fails if the underlying RIG
        /// node isn't reached yet (MV-422: e.g. Spread needs Range &gt;= 1 first) or is already at its
        /// cap.</summary>
        public static bool LevelUpTrack(WeaponTrackKind kind)
        {
            if (!RigState.RaiseLevel(MapId(kind))) return false;
            Changed?.Invoke();
            return true;
        }

        // ---------------------------------------------------------------- abilities

        /// <summary>0 if not yet acquired from a shed; 1..cap once owned.</summary>
        public static int AbilityLevel(AbilityKind kind)
        {
            string id = MapId(kind);
            return id == null ? 0 : RigState.Level(id);
        }

        public static bool IsAcquired(AbilityKind kind)
        {
            string id = MapId(kind);
            return id != null && RigState.IsOwned(id);
        }

        /// <summary>Every ability Max currently owns, in the order they were acquired (MV-333) — the
        /// weapons screen's Abilities section (WV-232) grows from this; unacquired abilities are never
        /// shown, no locked teasers. Acquisition order, not catalog order, so a slot never moves once
        /// filled.</summary>
        public static IEnumerable<AbilityKind> Acquired => s_acquisitionOrder;

        /// <summary>Abilities Max doesn't own yet AND are reached — the pool a destroyed shed draws
        /// from (WV-229). MV-380/MV-422: Auto-fire is never offered until Water Balloon itself is
        /// already owned — this used to be a hard-coded special case; now it falls straight out of
        /// <c>s_aut</c>'s RIG parent being <c>s_bal</c>, the same reached-ness rule every other node
        /// uses, no special-casing needed.</summary>
        public static IEnumerable<AbilityKind> Unacquired
        {
            get
            {
                foreach (var kind in WeaponCatalog.AllAbilityKinds)
                {
                    string id = MapId(kind);
                    if (id == null) continue;
                    if (RigState.IsOwned(id)) continue;
                    if (!RigState.IsReached(id)) continue;
                    yield return kind;
                }
            }
        }

        /// <summary>Grant an ability at Level 1 — a shed's device (WV-229; a Morphing Module draft in
        /// RIG terms). Idempotent: granting an already-owned ability, or one whose RIG node isn't
        /// reached, is a no-op (returns false); a shed should draw from <see cref="Unacquired"/> so
        /// this shouldn't normally happen.</summary>
        public static bool Acquire(AbilityKind kind)
        {
            string id = MapId(kind);
            if (id == null) return false;
            if (!RigState.AcquireCap(id)) return false;
            s_acquisitionOrder.Add(kind);
            Changed?.Invoke();
            return true;
        }

        /// <summary>Grant a RIG node by its own string id (MV-435) — THE RIG board's draft (both the
        /// on-board tap and the 1-candidate auto-grant in <see cref="MaxWorlds.UI.WeaponsScreen"/>)
        /// deals in ids, not <see cref="AbilityKind"/>. Routes through <see cref="Acquire"/> when the
        /// id maps to a legacy HUD-bearing kind, so acquisition order and <see cref="Changed"/> both
        /// fire exactly as a direct <see cref="Acquire"/> call would; for a RIG-only id with no
        /// AbilityKind equivalent (<c>e_cel</c>, <c>e_mag</c>) grants straight through
        /// <see cref="RigState.AcquireCap"/> and still fires <see cref="Changed"/>, just without an
        /// acquisition-order entry (there is no HUD control for these to reveal). This is meant to be
        /// THE RIG's only entry point into <see cref="RigState.AcquireCap"/> — no caller outside this
        /// class should call it directly, or the grant silently skips <see cref="Changed"/> and every
        /// HUD control gated on it never appears (the bug this method fixes).</summary>
        public static bool AcquireById(string id)
        {
            if (RigState.IsGrantOnly(id))   // MV-1606: the ZERO POINT plinth
            {
                if (!RigState.GrantDirect(id)) return false;
                Changed?.Invoke();
                return true;
            }
            AbilityKind? kind = KindForId(id);
            if (kind.HasValue) return Acquire(kind.Value);

            if (!RigState.AcquireCap(id)) return false;
            Changed?.Invoke();
            return true;
        }

        /// <summary>Raise an OWNED RIG node by id by one level, mirroring <see cref="AcquireById"/> for
        /// the raise-a-level path (MV-659). This is meant to be the RIG model layer's only entry point
        /// for a cell-bought level raise — a caller that calls <see cref="RigState.RaiseLevel"/> directly
        /// silently skips <see cref="Changed"/> and leaves anything gated on it (the reticle, the drawn
        /// stream, any HUD control keyed off a track level) stuck at whatever it was last built at.</summary>
        public static bool RaiseLevelById(string id)
        {
            if (!RigState.RaiseLevel(id)) return false;
            Changed?.Invoke();
            return true;
        }

        /// <summary>The inverse of <see cref="MapId(AbilityKind)"/> — every legacy HUD-bearing kind's
        /// RIG id, for <see cref="AcquireById"/> to route back onto <see cref="Acquire"/>.</summary>
        private static AbilityKind? KindForId(string id) => id switch
        {
            "m_spd" => AbilityKind.Speed,
            "m_tp" => AbilityKind.Teleport,
            "s_bal" => AbilityKind.WaterBalloon,
            "e_ff" => AbilityKind.ForceField,
            "u_sen" => AbilityKind.Sentinels,
            _ => null,
        };

        /// <summary>Spend a part to raise an OWNED ability by one level (WV-228), up to its RIG level
        /// cap. An unacquired ability can't be leveled (returns false) — "unowned/locked items can't
        /// be upgraded".</summary>
        public static bool LevelUpAbility(AbilityKind kind)
        {
            string id = MapId(kind);
            if (id == null) return false;
            if (!RigState.RaiseLevel(id)) return false;
            Changed?.Invoke();
            return true;
        }

        /// <summary>An ability's cooldown — the number its on-screen control (WV-240) sweeps against.
        /// Passive abilities have a base cooldown of 0 and always return 0. MV-728 removed the old
        /// Weapon Cooldown ability's per-level reduction multiplier this used to apply here — it was
        /// always a 1x no-op since Weapon Cooldown could never be acquired (MV-422).</summary>
        public static float EffectiveCooldownSeconds(AbilityKind kind) => WeaponCatalog.BaseCooldownSeconds(kind);

        // ---------------------------------------------------------------- Water Balloon tracks (MV-370)

        /// <summary>A Water Balloon track's current level (MV-370/MV-422). <c>s_spl</c>/<c>s_lob</c>
        /// are reached once <c>s_bal</c> (the Balloon itself) is owned; <c>s_rte</c> additionally needs
        /// <c>s_aut</c> (Auto-Fire) owned — the throw's own tracks are no longer free-standing "owned
        /// from run start" tracks the way they were pre-MV-422.</summary>
        public static int WaterBalloonTrackLevel(WaterBalloonTrackKind kind) => RigState.Level(MapId(kind));

        /// <summary>Spend a part to raise a Water Balloon track by one level (MV-370). Fails if its RIG
        /// node isn't reached yet or is already at its cap.</summary>
        public static bool LevelUpWaterBalloonTrack(WaterBalloonTrackKind kind)
        {
            if (!RigState.RaiseLevel(MapId(kind))) return false;
            Changed?.Invoke();
            return true;
        }

        /// <summary>The Water Balloon's own Repeat Fire track's cooldown-cut-per-level fraction, read
        /// through <see cref="DevTuning"/> so the panel can dial it live (MV-370).</summary>
        private static float WaterBalloonRepeatFirePerLevel => DevTuning.Or(
            DevTuning.WaterBalloonRepeatFirePerLevel, AbilityTuning.DefaultWaterBalloonRepeatFirePerLevel);

        /// <summary>Water Balloon's throw cooldown after its own Repeat Fire track (MV-370) — the
        /// on-screen control's cooldown sweep reads this, same role <see cref="EffectiveCooldownSeconds"/>
        /// plays for the AbilityKind-gated controls Water Balloon left behind.</summary>
        public static float WaterBalloonEffectiveCooldownSeconds() => AbilityTuning.WaterBalloonCooldownSeconds(
            WaterBalloonTrackLevel(WaterBalloonTrackKind.RepeatFire),
            WeaponCatalog.WaterBalloonBaseCooldownSeconds(),
            WaterBalloonRepeatFirePerLevel);

        /// <summary>MV-1289: grants whichever SECONDARY is actually EQUIPPED (<see cref="SecondaryKind"/>)
        /// its own starter grant — the world's own secondary-unlock events (the Rack Module pickup, the
        /// 2nd Assembly Cradle) used to hard-code the Shoulder Rack's <c>s_rkt</c>/Orbitals' four ids
        /// directly, which was only ever correct while the world's native secondary was always the one
        /// equipped. A chosen loadout can now diverge from the world's native row, so the grant must
        /// follow the equipped kind instead. <see cref="SecondaryKind.WaterBalloon"/>'s own root
        /// (<c>s_bal</c>) is included for completeness, though no shipped secondary-unlock event can
        /// grant it today (it's already owned from run start).</summary>
        public static void AcquireEquippedSecondaryDefaults()
        {
            switch (s_secondaryKind)
            {
                case SecondaryKind.WaterBalloon:
                    AcquireById("s_bal");
                    break;
                case SecondaryKind.ShoulderRack:
                    AcquireById("s_rkt");
                    break;
                case SecondaryKind.Orbitals:
                    AcquireById("s_orb");
                    AcquireById("s_rad");
                    AcquireById("s_odm");
                    AcquireById("s_spd");
                    break;
            }
        }

        // ---------------------------------------------------------------- Weapon Core morph (MV-689)

        /// <summary>MV-1023: the one source of truth for which primary/secondary/board a world plays
        /// with — World 1 the RCDA/Water Balloon on board 0, World 2 the LPPE/Shoulder Rack on board 1,
        /// World 3+ UNDERTOW/Shoulder Rack on board 2, exactly the mapping <see cref="ApplyWeaponCoreMorph"/>
        /// applied inline before this ticket. <see cref="ApplyWeaponCoreMorph"/> now calls this instead
        /// of setting the three fields itself; so does <see cref="Reset"/> (world 0) and RESUME
        /// (<see cref="MaxWorlds.UI.HomeScreen.ApplyResumeState"/>), which needs this run BEFORE
        /// <see cref="MaxWorlds.Save.SaveSystem.RestoreCheckpoint"/> so <see cref="RigState.RestoreSnapshot"/>'s
        /// own <see cref="RigBoard.Exists"/> check lands on the checkpoint's own world's board, not
        /// whichever board a stale process static left active. Fires <see cref="Changed"/> once.</summary>
        public static void ApplyWorldLoadout(int worldIndex)
        {
            WorldDefinition world = WorldCatalog.Get(worldIndex);
            ApplyLoadout(worldIndex, ResolvedPrimary(worldIndex, world), ResolvedSecondary(worldIndex, world));
        }

        /// <summary>MV-1289: <paramref name="worldIndex"/>'s own native PRIMARY, unless the active save
        /// slot (<see cref="SaveSystem.ActiveSlot"/>) has chosen a different one for exactly this world
        /// (<see cref="SaveSlotData.ChosenPrimaryForWorldIndex"/>) — every caller of
        /// <see cref="ApplyWorldLoadout"/>/<see cref="ApplyWeaponCoreMorph"/> resolves through here so a
        /// chosen loadout applies everywhere the native pair used to (world start/join, the Weapon Core
        /// morph, resume, dev world jumps), with no per-callsite plumbing. No active slot (a capture/
        /// press-kit/perf-capture run, or a bare EditMode fixture) always reads the native pair.</summary>
        private static WeaponCatalog.PrimaryKind ResolvedPrimary(int worldIndex, WorldDefinition world)
        {
            if (SaveSystem.ActiveSlot < 0) return world.PrimaryWeapon;
            SaveSlotData data = SaveSystem.Load(SaveSystem.ActiveSlot);
            return data.ChosenPrimaryForWorldIndex == worldIndex ? data.ChosenPrimaryForWorld : world.PrimaryWeapon;
        }

        /// <summary>MV-1289: the SECONDARY twin of <see cref="ResolvedPrimary"/>.</summary>
        private static SecondaryKind ResolvedSecondary(int worldIndex, WorldDefinition world)
        {
            if (SaveSystem.ActiveSlot < 0) return world.SecondaryWeapon;
            SaveSlotData data = SaveSystem.Load(SaveSystem.ActiveSlot);
            return data.ChosenSecondaryForWorldIndex == worldIndex ? data.ChosenSecondaryForWorld : world.SecondaryWeapon;
        }

        /// <summary>MV-1287: the general form <see cref="ApplyWorldLoadout"/> now calls with the
        /// world's own native pair — a PRIMARY/SECONDARY carries its own upgrade nodes into any world
        /// via <see cref="RigBoard.UseLoadout"/> rather than always reading whichever weapon that world
        /// happens to be wired to. <paramref name="worldIndex"/> still decides ENERGY/MOVE/SUPPORT and
        /// <see cref="RigBoard.ActiveWorldIndex"/>; it no longer decides which PRIMARY/SECONDARY ids are
        /// on the board.</summary>
        public static void ApplyLoadout(int worldIndex, WeaponCatalog.PrimaryKind primary, SecondaryKind secondary)
        {
            RigBoard.UseLoadout(worldIndex, primary, secondary);
            s_activePrimary = primary;
            s_secondaryKind = secondary;
            Changed?.Invoke();
        }

        /// <summary>The Weapon Core morph: PRIMARY swaps to the LPPE (<c>p_dmg</c> re-granted at level
        /// 1, no RCDA levels carried — this is a new gadget) and SECONDARY swaps to the Shoulder Rack,
        /// fully reset and LOCKED (MV-727: reverses MV-694's "immediately cell-buyable" shape — SECONDARY
        /// now stays closed until the player finds and collects World 2's Rack Module pickup, which
        /// unlocks it and grants <c>s_rkt</c> outright; see <see cref="MaxWorlds.Pickups.PickupDirector"/>),
        /// while ENERGY/MOVE carry across untouched and SUPPORT is LOCKED again (MV-1095, Lee,
        /// 2026-10-06: every new world re-earns the sentinel family through its own unlock cadence —
        /// its prior levels are remembered, not carried, so <see cref="RigState.UnlockCategory"/> can
        /// restore them for free once re-earned; SLOTS alone is never restored). Switches
        /// <see cref="RigBoard"/>'s active board to <paramref name="worldIndex"/>'s first
        /// (<see cref="RigBoardLibrary.ForWorld"/>) — PRIMARY's ids are redefined by every world's own
        /// file, so that category is rebuilt from scratch rather than merged; ENERGY/MOVE keep the same
        /// ids on every board, so their levels/unlocks are preserved by carrying them across the switch
        /// explicitly. SECONDARY sits in between: World 2 redefines it from World 1's Water Balloon
        /// tree to the Shoulder Rack (rebuilt from scratch, same as PRIMARY), but World 3's board keeps
        /// World 2's Shoulder Rack ids unchanged, so MV-1017 carries SECONDARY's levels/unlock across
        /// the World 2 -&gt; World 3 morph the same way ENERGY/MOVE already do — see the
        /// <see cref="WorldDefinition.CarrySecondaryAcrossMorph"/> branch below (MV-1142: reads the
        /// target world's own row rather than comparing <paramref name="worldIndex"/> directly). Call
        /// directly to apply the morph immediately (fixtures, a pre-existing save's silent catch-up);
        /// THE RIG's own open ceremony goes through <see cref="OpenWeaponCoreMorphIfPending"/> instead.</summary>
        public static void ApplyWeaponCoreMorph(int worldIndex)
        {
            WorldDefinition world = WorldCatalog.Get(worldIndex);

            var preservedLevels = new Dictionary<string, int>();
            foreach (KeyValuePair<string, int> kv in RigState.SnapshotLevels())
            {
                string category = RigBoard.Category(kv.Key);
                if (category == "ENERGY" || category == "MOVE")
                    preservedLevels[kv.Key] = kv.Value;
                else if (category == "SUPPORT")
                    // MV-1095 (Lee, 2026-10-06): SUPPORT is LOCKED again on every new-world arrival,
                    // not carried across like ENERGY/MOVE — remembered instead (every node except
                    // SLOTS) so RigState.UnlockCategory can restore it for free once the player
                    // re-earns the family through this world's own unlock cadence.
                    RigState.RememberSupportLevelIfOwned(kv.Key, kv.Value);
                // MV-1328 (Lee, 2026-10-31): SECONDARY's own pre-morph level is deliberately never
                // carried any more, even when world.CarrySecondaryAcrossMorph keeps the CATEGORY
                // unlocked — a weapon maxed in an earlier world must not arrive pre-upgraded wherever
                // it's taken. See the SECONDARY floor seed below (after the board switch), which is
                // the replacement for what this branch used to do.
            }

            var preservedCategories = new List<string>();
            foreach (string category in RigState.SnapshotUnlockedCategories())
                if (category == "ENERGY" || category == "MOVE")
                    preservedCategories.Add(category);
                else if (world.CarrySecondaryAcrossMorph && category == "SECONDARY")
                    preservedCategories.Add(category);
            // MV-1095: SUPPORT deliberately omitted here too — RestoreSnapshot below replaces the
            // whole tree wholesale, so leaving it out of both lists is what actually locks it.

            // MV-1023: one source of truth for the board switch + ActivePrimary/SecondaryKind — see
            // ApplyWorldLoadout's own doc for why RESUME needs this same mapping available standalone.
            ApplyWorldLoadout(worldIndex);

            // MV-1287: seeding follows the PRIMARY's OWN kit, not the world row it happens to be granted
            // in — a composed loadout (RigBoard.UseLoadout) pulls PRIMARY's ids from that weapon's home
            // board regardless of which world equips it, so the seed must key off the primary kind
            // itself rather than a per-world flag that would silently miss a non-native pairing.
            // MV-1289: and the primary actually being granted is the slot's CHOSEN one when it has set
            // one for this world, not always this row's native PrimaryWeapon — ApplyWorldLoadout below
            // resolves the same way, so this must agree with whatever board it just composed.
            WeaponCatalog.PrimaryKind primary = ResolvedPrimary(worldIndex, world);

            preservedLevels["p_dmg"] = 1;
            // MV-1128/MV-1142: SPLIT (p_spr on UNDERTOW's own board) is owned at level 1 (one beam) from
            // the moment UNDERTOW is granted too -- the same "owned from run start" shape p_dmg already
            // needs this same explicit seed for (RestoreSnapshot below never defaults a missing id to
            // its own RigBoard.StartLevel -- see RigState.RestoreSnapshot's own doc). A no-op whenever
            // the granted primary isn't UNDERTOW: RestoreSnapshot drops any id the target board doesn't
            // define, and no other primary's board carries p_spr at all.
            if (primary == WeaponCatalog.PrimaryKind.Undertow) preservedLevels["p_spr"] = 1;
            // MV-1195: RICOCHET's own RICOCHETS/RATE tracks are owned from a non-zero level the instant
            // it's granted (rig_board.city.json: p_ric startLevel 2, p_rof startLevel 1) -- the
            // same "RestoreSnapshot never defaults a missing id to its own RigBoard.StartLevel" gap
            // p_dmg/p_spr already need an explicit seed for above. Read off the board's own authored
            // startLevel rather than a literal, so a retune of that file never drifts out of step with
            // this. A no-op whenever the granted primary isn't RICOCHET: RestoreSnapshot drops any id
            // the target board doesn't define, and no other primary's board carries p_ric at all.
            if (primary == WeaponCatalog.PrimaryKind.Ricochet)
            {
                preservedLevels["p_ric"] = RigBoard.StartLevel("p_ric");
                preservedLevels["p_rof"] = RigBoard.StartLevel("p_rof");
            }
            preservedCategories.Add("PRIMARY");
            // MV-727: SECONDARY is deliberately NOT added here for the World 1 -> World 2 morph — it
            // stays locked until the World 2 Rack Module pickup unlocks it (PickupDirector.Collect), not
            // the instant the morph lands. MV-694 used to add it here so s_rkt was immediately
            // cell-buyable; this ticket reverses that. MV-1017: the World 2 -> World 3 morph is
            // different — SECONDARY's own category stays unlocked (captured above), carrying forward
            // that the player already found the weapon in an earlier world; MV-1328 below is what now
            // decides its LEVEL, not the capture above.

            // MV-1328: whenever SECONDARY stays unlocked across this morph (world.CarrySecondaryAcrossMorph,
            // captured into preservedCategories above), every SECONDARY node on the newly-composed board
            // (RigBoard already switched by ApplyWorldLoadout above, so this reads whichever secondary is
            // actually equipped — the world's native one, or a LOADOUT choice, MV-1289) resets to its own
            // board startLevel, same floor PRIMARY gets above — a weapon maxed in an earlier world must
            // not arrive pre-upgraded. One exception: the category's own root node (no parent) — the one
            // that gates whether the weapon can fire at all — is raised to 1 when its authored startLevel
            // is 0 (e.g. the Shoulder Rack's s_rkt), so the chosen secondary still works at its lowest
            // level rather than arriving unlocked yet silent.
            if (preservedCategories.Contains("SECONDARY"))
            {
                foreach (string id in RigBoard.AllIds)
                {
                    if (RigBoard.Category(id) != "SECONDARY") continue;
                    int startLevel = RigBoard.StartLevel(id);
                    if (startLevel <= 0 && string.IsNullOrEmpty(RigBoard.Parent(id))) startLevel = 1;
                    if (startLevel > 0) preservedLevels[id] = startLevel;
                }
            }

            RigState.RestoreSnapshot(preservedLevels, preservedCategories);
            if (world.SecondaryMysteryLockedOnMorph) RigState.ActivateSecondaryMystery();

            RebuildAcquiredFromRigState();   // fires Changed
        }

        /// <summary>MV-1584: how many ability families a player arrives in <paramref name="worldIndex"/> with LOCKED -
        /// the same set <see cref="ApplyWeaponCoreMorph"/> leaves locked (everything but PRIMARY, ENERGY/MOVE, and
        /// SECONDARY when that world carries it). Derived from the world row, never from live <see cref="RigState"/>,
        /// so a map built BEFORE a RESUME restores its checkpoint (or on top of a previous run's stale unlocks) still
        /// plans the right number of Device machines.</summary>
        public static int FamiliesLockedAtWorldStart(int worldIndex)
        {
            WorldDefinition world = WorldCatalog.Get(worldIndex);
            int locked = 0;
            foreach (string category in RigBoard.UnlockOrderCategoryIds)
            {
                if (category == "PRIMARY" || category == "ENERGY" || category == "MOVE") continue;
                if (category == "SECONDARY" && world.CarrySecondaryAcrossMorph) continue;
                locked++;
            }
            return locked;
        }

        /// <summary>THE RIG's "next open plays the morph" ceremony trigger (MV-689) — applies a banked
        /// Weapon Core (<see cref="PendingMorphingModule.SetWeaponCore"/>) the moment THE RIG opens.
        /// Idempotent: a no-op, returning false, if nothing is pending. MV-1074: also a no-op, leaving
        /// the Core banked, while <paramref name="worldIndex"/> is not strictly past
        /// <see cref="RigBoard.ActiveWorldIndex"/> — the Core is the NEXT world's weapon, never the one
        /// that dropped it, and <paramref name="worldIndex"/> (a profile's current <c>WorldIndex</c>,
        /// via <see cref="MaxWorlds.UI.WeaponsScreen.Open"/>'s own caller) still reads the finale world
        /// itself until the run actually seals and the next world's own <see cref="MaxWorlds.Arena.BackyardPath.Awake"/>
        /// calls back in with the advanced index — at which point <c>RigBoard.ActiveWorldIndex</c> is
        /// still the OLD world's board, so the comparison flips true and the morph finally applies.</summary>
        public static bool OpenWeaponCoreMorphIfPending(int worldIndex)
        {
            if (!PendingMorphingModule.WeaponCorePending) return false;
            if (worldIndex <= RigBoard.ActiveWorldIndex) return false;
            PendingMorphingModule.TakeWeaponCore();
            ApplyWeaponCoreMorph(worldIndex);
            return true;
        }

        // ---------------------------------------------------------------- Shoulder Rack tracks (MV-694)

        /// <summary>A Shoulder Rack track's current level — same "root cap plus child tracks" shape
        /// <see cref="WaterBalloonTrackLevel"/> uses for <c>s_bal</c>: <c>s_sal</c>/<c>s_rld</c> are both
        /// direct children of <c>s_rkt</c> (rig_board.json's own comment on <c>s_rkt</c> explains why a
        /// single-child chain isn't safe here — the tree-offset layout algorithm can silently collide
        /// two different branches onto the same rendered position). <c>s_rkt</c> is also the CODE-level
        /// "is the rack usable at all" gate (<see cref="ShoulderRack.Tick"/>), independent of the RIG
        /// tree's own reached-ness rules.</summary>
        public static int ShoulderRackTrackLevel(ShoulderRackTrackKind kind) => RigState.Level(MapId(kind));

        /// <summary>MV-768: a LPPE-only track's current level (RATE/ARC, <see cref="LppeTrackKind"/>) —
        /// routed through here exactly like <see cref="TrackLevel"/> reads <c>p_dmg</c>/<c>p_rng</c>, so
        /// <see cref="MaxWorlds.Combat.PulseLaser"/> never reads <see cref="RigState"/> directly.</summary>
        public static int LppeTrackLevel(LppeTrackKind kind) => RigState.Level(MapId(kind));

        /// <summary>MV-1195: a RICOCHET-only track's current level (RICOCHETS/AIMING/RATE,
        /// <see cref="RicochetTrackKind"/>) — same role for <see cref="MaxWorlds.Combat.Ricochet"/> that
        /// <see cref="LppeTrackLevel"/> plays for the LPPE.</summary>
        public static int RicochetTrackLevel(RicochetTrackKind kind) => RigState.Level(MapId(kind));

        /// <summary>MV-1654: an UNDERTOW-only track's current level (CAPACITY, <see cref="UndertowTrackKind"/>).</summary>
        public static int UndertowTrackLevel(UndertowTrackKind kind) => RigState.Level(MapId(kind));

        /// <summary>MV-1210: a LIGHT MISSILE-only track's current level (COUNT/TRACKING/RATE/CAPACITY,
        /// <see cref="LightMissileTrackKind"/>) — same role for <see cref="MaxWorlds.Combat.LightMissile"/>
        /// that <see cref="RicochetTrackLevel"/> plays for RICOCHET.</summary>
        public static int LightMissileTrackLevel(LightMissileTrackKind kind) => RigState.Level(MapId(kind));

        /// <summary>MV-1236: an ORBITALS-only track's current level (ORBS/REACH/POWER/SPIN,
        /// <see cref="OrbitalsTrackKind"/>) — same role for <see cref="Orbitals"/> that
        /// <see cref="LightMissileTrackLevel"/> plays for <see cref="MaxWorlds.Combat.LightMissile"/>.</summary>
        public static int OrbitalsTrackLevel(OrbitalsTrackKind kind) => RigState.Level(MapId(kind));

        /// <summary>Spend a part to raise a Shoulder Rack track by one level. Fails if its RIG node
        /// isn't reached yet or is already at its cap.</summary>
        public static bool LevelUpShoulderRackTrack(ShoulderRackTrackKind kind)
        {
            if (!RigState.RaiseLevel(MapId(kind))) return false;
            Changed?.Invoke();
            return true;
        }

        /// <summary>Rebuilds <see cref="Acquired"/> from <see cref="RigState"/>'s CURRENT ownership
        /// (MV-524 part 3) — a mid-run resume restores <c>RigState</c> directly
        /// (<c>SaveSystem.RestoreCheckpoint</c>), which never touches <see cref="s_acquisitionOrder"/>;
        /// without this, every owned ability would read as unacquired on the Weapons screen despite
        /// working correctly in combat (<see cref="AbilityLevel"/>/<see cref="IsAcquired"/> already read
        /// <c>RigState</c> directly). Order falls back to <see cref="WeaponCatalog"/>'s own catalog
        /// order — a checkpoint doesn't capture the original acquisition order — but slots are stable
        /// from here on, exactly as after any fresh grant. Fires <see cref="Changed"/>.</summary>
        public static void RebuildAcquiredFromRigState()
        {
            s_acquisitionOrder.Clear();
            foreach (AbilityKind kind in WeaponCatalog.AllAbilityKinds)
            {
                string id = MapId(kind);
                if (id != null && RigState.IsOwned(id)) s_acquisitionOrder.Add(kind);
            }
            Changed?.Invoke();
        }

        /// <summary>Back to a fresh run's baseline: THE RIG's own start levels (today, every node 0
        /// except <c>p_dmg</c> at 1), no abilities owned, acquisition order cleared. Fires
        /// <see cref="Changed"/> so the live systems (the blaster's track reads, the weapons screen)
        /// re-fit.</summary>
        public static void Reset()
        {
            // MV-689/MV-1023: undo any lingering Weapon Core morph board switch and go back to World
            // 1's own RCDA/Water Balloon baseline via the same single mapping RESUME/the morph use.
            // ApplyWorldLoadout already fires Changed once; Reset must not fire it a second time
            // (WeaponSystemStateTests.ChangedFiresOnAcquireLevelUpAndReset counts exactly one per call).
            ApplyWorldLoadout(0);
            RigState.Reset();
            s_acquisitionOrder.Clear();
        }
    }
}
