using System;

namespace MaxWorlds.Save
{
    /// <summary>
    /// One profile's payload (YT-218). A slot is a PLAYER: what persists is the player's identity
    /// and their best result, so two brothers sharing a device each keep their own progress. Since
    /// MV-524 a slot can ALSO carry one paused run — an area-entry checkpoint (below), not a world
    /// snapshot: no robot/pickup/gate state survives, only what THE RIG/wallet/death-count looked
    /// like on entering the checkpointed area. PLAY always starts fresh and clears any checkpoint;
    /// RESUME restores it. <c>[Serializable]</c> and fields-only so <c>JsonUtility</c> can round-trip
    /// it with no custom converter.
    /// </summary>
    [Serializable]
    public sealed class SaveSlotData
    {
        /// <summary>The schema this slot's data was last migrated to (MV-1144) — 0 for every save
        /// written before this field existed, since <c>JsonUtility</c> leaves a missing int field at
        /// its default. <see cref="SaveSystem.Load"/> runs it forward through <see cref="SaveMigrations"/>
        /// on every load that needs it; <see cref="SaveSystem.Save"/> stamps it to the current version
        /// on every write, never backward.</summary>
        public int SaveVersion;

        /// <summary>False for an untouched slot — the Home screen shows "Empty" and offers New Game.</summary>
        public bool HasData;

        /// <summary>The profile's own name, shown on its slot card. Defaults to a per-slot label
        /// until a rename UI exists.</summary>
        public string DisplayName = string.Empty;

        /// <summary>Fewest deaths taken across any run this profile has ever finished (Victory) —
        /// the score hooks arrive with YT-209. Replaces the old peak-Domination-%, which stopped
        /// discriminating once a death no longer ends the run (MV-427: every player eventually
        /// reaches 100%). -1 means this profile has never finished a run yet.</summary>
        public int BestDeathsToVictory = -1;

        /// <summary>Which world (<see cref="MaxWorlds.Arena.WorldLibrary.Keys"/>) this profile plays
        /// next, 0-based (MV-687). Advances to one past whichever world was actually PLAYED on every
        /// Victory (MV-921), clamped to the last world — replaying an earlier world than
        /// <see cref="FurthestWorldIndex"/> and winning moves this to the world right after the one
        /// just played, not past the profile's own furthest reach.</summary>
        public int WorldIndex;

        /// <summary>The highest <see cref="WorldIndex"/> this profile has ever reached, 0-based
        /// (MV-921) — separate from <see cref="WorldIndex"/> itself, which names which world plays NEXT
        /// and can legitimately move backward relative to this when an earlier world is replayed (e.g.
        /// a dev-tool jump, or a future world-select). Never reduced. Defaults to 0 for a pre-existing
        /// save with no explicit value yet; <c>SaveSystem.RecordResult</c> self-heals it from
        /// <see cref="WorldIndex"/> on its first call for such a save.</summary>
        public int FurthestWorldIndex;

        /// <summary>True once this profile has reached the real end of the game -- the Mothership's own
        /// Observation Deck end shot (MV-1245) -- as opposed to merely finishing a world's ordinary
        /// Victory. A profile-level flag (same tier as <see cref="FurthestWorldIndex"/>, never cleared by
        /// a fresh run) rather than a checkpoint field: the ending clears its own checkpoint on completion
        /// (<see cref="SaveSystem.MarkEndingSeen"/>), so there is never a run left to resume into once
        /// this is true -- the Home screen simply offers no RESUME button for the slot, which is the
        /// whole of "a resume after the ending returns to the home screen" (the ticket's own words).</summary>
        public bool EndingSeen;

        /// <summary>True once a Weapon Core has been collected but THE RIG hasn't been opened yet to
        /// play the morph (MV-689) — the persisted twin of <see cref="MaxWorlds.Weapons.PendingMorphingModule.WeaponCorePending"/>,
        /// which lives only in memory and would otherwise lose the banked core across an app restart.</summary>
        public bool WeaponCorePending;

        /// <summary>True once a Rack Module has been collected but THE RIG hasn't been opened yet to
        /// unlock SECONDARY and grant <c>s_rkt</c> (MV-1090) — the persisted twin of
        /// <see cref="MaxWorlds.Weapons.PendingMorphingModule.RackModulePending"/>, same reasoning as
        /// <see cref="WeaponCorePending"/>.</summary>
        public bool RackModulePending;

        /// <summary>True once World 5's 2nd Assembly Cradle has been destroyed but THE RIG hasn't been
        /// opened yet to unlock SECONDARY and grant Orbitals (MV-1248) — the persisted twin of
        /// <see cref="MaxWorlds.Weapons.PendingMorphingModule.SecondaryFamilyPending"/>, same reasoning
        /// as <see cref="RackModulePending"/>.</summary>
        public bool SecondaryFamilyPending;

        /// <summary>True once World 5's 4th Assembly Cradle has been destroyed but THE RIG hasn't been
        /// opened yet to unlock SUPPORT and grant <c>u_sen</c> (MV-1248) — the persisted twin of
        /// <see cref="MaxWorlds.Weapons.PendingMorphingModule.SentinelFamilyPending"/>, same reasoning as
        /// <see cref="RackModulePending"/>.</summary>
        public bool SentinelFamilyPending;

        /// <summary>SUPPORT family node ids remembered from the last time it was LOCKED on a new-world
        /// arrival (MV-1095), parallel to <see cref="SupportRememberedLevels"/> — the persisted twin of
        /// <see cref="MaxWorlds.Weapons.RigState.SnapshotRememberedSupportLevels"/>; <c>JsonUtility</c>
        /// can't serialize a <c>Dictionary</c>, hence the parallel-array split, same idiom as
        /// <see cref="CheckpointRigNodeIds"/>.</summary>
        public string[] SupportRememberedIds = Array.Empty<string>();

        /// <summary>SUPPORT family node levels remembered from the last lock, parallel to
        /// <see cref="SupportRememberedIds"/>.</summary>
        public int[] SupportRememberedLevels = Array.Empty<int>();

        /// <summary>The world index this slot has chosen a non-native PRIMARY for (MV-1289) — -1 (the
        /// default) means unset, in which case that world plays its own native
        /// <see cref="MaxWorlds.Arena.WorldDefinition.PrimaryWeapon"/> exactly as before this ticket. Only
        /// one world's choice is ever remembered at a time (today's loadout scope is "this world", not a
        /// per-world table) — picking a different world's loadout overwrites this.</summary>
        public int ChosenPrimaryForWorldIndex = -1;

        /// <summary>The PRIMARY chosen for <see cref="ChosenPrimaryForWorldIndex"/>, read only while that
        /// field equals the world actually being equipped.</summary>
        public MaxWorlds.Weapons.WeaponCatalog.PrimaryKind ChosenPrimaryForWorld;

        /// <summary>The world index this slot has chosen a non-native SECONDARY for (MV-1289) — same
        /// "-1 unset, falls back to the world's own native row" contract as
        /// <see cref="ChosenPrimaryForWorldIndex"/>.</summary>
        public int ChosenSecondaryForWorldIndex = -1;

        /// <summary>The SECONDARY chosen for <see cref="ChosenSecondaryForWorldIndex"/>, read only while
        /// that field equals the world actually being equipped.</summary>
        public MaxWorlds.Weapons.SecondaryKind ChosenSecondaryForWorld;

        /// <summary>MV-1581: held (unused) boosters in <c>BoosterKind</c> order. Slot-level like
        /// <see cref="FurthestWorldIndex"/>: NOT a checkpoint field, so no checkpoint reset or Victory wipes it. Empty = none.</summary>
        public int[] HeldBoosters = Array.Empty<int>();

        // --- Mid-run checkpoint (MV-557 schema; captured/restored for real as of MV-524 parts 2/3) ---
        // Written by SaveSystem.CaptureActiveCheckpoint (AreaAccumulationDirector.EnterArea and
        // WorldRunner's pause/focus handlers) and read by SaveSystem.RestoreCheckpoint (HomeScreen's
        // RESUME). A save predating this schema has none of these fields in its JSON; JsonUtility
        // leaves them at these defaults, and HasRunInProgress = false is what "no run in progress"
        // reads as.

        /// <summary>True once a mid-run checkpoint has been captured for this slot — distinguishes
        /// "no run in progress" from a checkpoint sitting at literal default values (area 0, no cells).</summary>
        public bool HasRunInProgress;

        /// <summary>The area index (<c>AreaAccumulationDirector.CurrentArea</c>) the run was checkpointed
        /// in — a resume restarts the player at this area's entry, not mid-area.</summary>
        public int CheckpointAreaIndex;

        /// <summary>MV-1096: the id of the gate Max last entered through when this checkpoint was
        /// captured — fixes both the area AND the level/visit, which <see cref="CheckpointAreaIndex"/>
        /// alone cannot for a two-level area (World 2's a10/a11/a12, each visited through two different
        /// gates, floor then deck). Null/empty for a save captured before this field existed — a resume
        /// then falls back to <see cref="CheckpointAreaIndex"/> alone, exactly as it always has.</summary>
        public string CheckpointGateId;

        /// <summary>The 0-based world (<c>AreaAccumulationDirector.ActiveWorldIndex</c>) the checkpoint
        /// above was captured IN (MV-985) — -1 means unknown, either a save from before this field
        /// existed or a slot with no checkpoint. Without this, a RESUME after <c>RunFlow.QuitToMenu</c>
        /// (which always rebuilds World 1 behind the Home screen — see <c>BackyardPath.ActiveWorldIndex</c>)
        /// replayed a World 2 checkpoint's area index against World 1's own areas. Resume's target world
        /// is this field when it is set, falling back to <see cref="WorldIndex"/> only for a pre-existing
        /// save that never recorded it (<c>SaveSystem.ResolveResumePlan</c>).</summary>
        public int CheckpointWorldIndex = -1;

        /// <summary>The world (<see cref="MaxWorlds.Weapons.RigBoard.ActiveWorldIndex"/>) THE RIG's own
        /// board was reading from at the moment this checkpoint was captured (MV-1080) — can differ from
        /// <see cref="CheckpointWorldIndex"/> (the world actually PLAYED) during a finale's CLEAN-UP
        /// window: <c>WorldFinaleGate.BeginCleanup</c> morphs the board onto the NEXT world's the instant
        /// the Weapon Core is collected, well before the played world itself advances past its own final
        /// area. -1 means unknown — either a save from before this field existed, or no checkpoint — and
        /// reads as <see cref="CheckpointWorldIndex"/> (<c>HomeScreen.ApplyResumeState</c>'s own
        /// fallback), same as a pre-MV-985 save falls back to <see cref="WorldIndex"/>.</summary>
        public int CheckpointRigBoardWorldIndex = -1;

        /// <summary>THE RIG's node ids at the checkpoint, parallel to <see cref="CheckpointRigNodeLevels"/>
        /// — <c>JsonUtility</c> can't serialize a <c>Dictionary</c>, hence the parallel-array split of
        /// <see cref="MaxWorlds.Weapons.RigState.SnapshotLevels"/>.</summary>
        public string[] CheckpointRigNodeIds = Array.Empty<string>();

        /// <summary>THE RIG's node levels at the checkpoint, parallel to <see cref="CheckpointRigNodeIds"/>.</summary>
        public int[] CheckpointRigNodeLevels = Array.Empty<int>();

        /// <summary>Categories unlocked at the checkpoint (<c>RigState.SnapshotUnlockedCategories</c>).</summary>
        public string[] CheckpointUnlockedCategories = Array.Empty<string>();

        /// <summary><c>PickupWallet.PowerCells</c> at the checkpoint.</summary>
        public int CheckpointPowerCells;

        /// <summary><c>PickupWallet.PowerCellsSecondary</c> at the checkpoint (MV-672).</summary>
        public int CheckpointPowerCellsSecondary;

        /// <summary><c>DeathRunState.DeathsTaken</c> at the checkpoint — deaths persist across a resume
        /// by design (MV-524), so this is restored, not zeroed.</summary>
        public int CheckpointDeathsTaken;

        /// <summary><c>RunProgressState.Elapsed</c> at the checkpoint (MV-841) — restored the same
        /// way <see cref="CheckpointDeathsTaken"/> is, so a resumed run's whole-world clock doesn't
        /// silently reset to zero.</summary>
        public float CheckpointElapsedSeconds;

        /// <summary><c>RunProgressState.Kills</c> at the checkpoint (MV-841), same contract as
        /// <see cref="CheckpointElapsedSeconds"/>.</summary>
        public int CheckpointKills;

        /// <summary>Stable ids (<c>Replicator.Id</c>) of every Replicator destroyed by the time this
        /// checkpoint was captured (MV-776) — restored on RESUME by silently re-destroying whichever of
        /// the freshly-rebuilt level's Replicators carry a matching id, so a resume never resurrects a
        /// factory the player already paid to destroy.</summary>
        public string[] CheckpointDestroyedReplicatorIds = Array.Empty<string>();

        /// <summary>Stable ids (<c>MowerHutch.Id</c>) of every World 1 shed destroyed by the time this
        /// checkpoint was captured (MV-922) — the World 1 equivalent of
        /// <see cref="CheckpointDestroyedReplicatorIds"/>, restored the same way: silently re-destroying
        /// whichever of the freshly-rebuilt level's sheds carry a matching id, so a resume never
        /// resurrects a shed the player already destroyed, and <c>FactoryCensus.Destroyed</c> restores
        /// intact instead of restarting from zero. That gameplay count was never the whole story: until
        /// MV-950, the HUD's FACTORIES/REPLICATORS banner and the Result screen's tally each kept their
        /// own separate counter fed only by the live destruction signal, so both still read 0/N after a
        /// resume even though <c>FactoryCensus</c> itself was correct. MV-950 seeds those two off
        /// <c>FactoryCensus.CheckpointRestored</c> so every counter now agrees.</summary>
        public string[] CheckpointDestroyedShedIds = Array.Empty<string>();

        /// <summary>Stable ids (<c>AssemblyCradle.Id</c>) of every World 5 Assembly Cradle destroyed by
        /// the time this checkpoint was captured (MV-1248) — the Mothership's equivalent of
        /// <see cref="CheckpointDestroyedReplicatorIds"/>/<see cref="CheckpointDestroyedShedIds"/>,
        /// restored the same way: silently re-destroying whichever of the freshly-rebuilt level's
        /// cradles carry a matching id, so a resume never resurrects a cradle the player already
        /// destroyed, pays nothing again, and <c>FactoryCensus.CradlesDestroyed</c> restores intact
        /// instead of restarting from zero.</summary>
        public string[] CheckpointDestroyedCradleIds = Array.Empty<string>();

        /// <summary>Stable ids (<c>Pylon.Id</c>) of every City substation pylon destroyed by the time
        /// this checkpoint was captured (MV-1294) — the pylon equivalent of
        /// <see cref="CheckpointDestroyedReplicatorIds"/>/<see cref="CheckpointDestroyedCradleIds"/>,
        /// restored the same way: silently re-destroying whichever of the freshly-rebuilt level's pylons
        /// carry a matching id, so a resume never resurrects a pylon the player already destroyed (and
        /// never re-feeds a relay or boss whose shield the player already dropped).</summary>
        public string[] CheckpointDestroyedPylonIds = Array.Empty<string>();

        /// <summary>Stable ids (<c>Canister.Id</c>) of every explosive canister destroyed by the time
        /// this checkpoint was captured (MV-1296) — the canister equivalent of
        /// <see cref="CheckpointDestroyedReplicatorIds"/>/<see cref="CheckpointDestroyedPylonIds"/>,
        /// restored the same way: silently re-destroying whichever of the freshly-rebuilt level's
        /// canisters carry a matching id, so a resume never resurrects a canister the player already
        /// blew (and never re-chains an explosion that already happened).</summary>
        public string[] CheckpointDestroyedCanisterIds = Array.Empty<string>();

        /// <summary>Stable ids (<c>DestructibleCover.Id</c>) of every destructible cover piece broken by
        /// the time this checkpoint was captured (MV-1298) — the cover equivalent of
        /// <see cref="CheckpointDestroyedPylonIds"/>/<see cref="CheckpointDestroyedCanisterIds"/>,
        /// restored the same way: silently re-breaking whichever of the freshly-rebuilt level's
        /// destructible cover pieces carry a matching id, so a resume never resurrects cover the player
        /// already broke.</summary>
        public string[] CheckpointDestroyedCoverIds = Array.Empty<string>();

        /// <summary>Stable ids (<c>ChallengePad.Id</c>) of every challenge pad WON by the time this
        /// checkpoint was captured (MV-1318) — restored the same way as <see cref="CheckpointDestroyedCanisterIds"/>:
        /// silently re-applying WON onto whichever of the freshly-rebuilt level's pads carry a matching
        /// id, so a resume never lets Max re-attempt a pad he already cleared (one attempt per pad).</summary>
        public string[] CheckpointWonChallengeIds = Array.Empty<string>();

        /// <summary>Same as <see cref="CheckpointWonChallengeIds"/>, for every challenge pad FAILED by
        /// the time this checkpoint was captured — restored the same way, so a resume never lets Max
        /// re-attempt a pad he already failed either.</summary>
        public string[] CheckpointFailedChallengeIds = Array.Empty<string>();

        /// <summary>Stable ids (<c>RepairBay.Id</c>) of every repair bay USED by the time this checkpoint
        /// was captured (MV-1319) — restored the same way as <see cref="CheckpointDestroyedCanisterIds"/>:
        /// silently re-applying USED onto whichever of the freshly-rebuilt level's bays carry a matching
        /// id, so a resume never lets Max re-use a bay he already used (one use per bay).</summary>
        public string[] CheckpointUsedRepairBayIds = Array.Empty<string>();

        /// <summary>MV-1507: repair bays recharge, so a checkpoint stores each non-ready bay's id and its
        /// remaining recharge seconds (parallel arrays). An old save carrying only
        /// <see cref="CheckpointUsedRepairBayIds"/> loads those bays as Recharging from 0.</summary>
        public string[] CheckpointRepairBayIds = Array.Empty<string>();
        public float[] CheckpointRepairBayRemaining = Array.Empty<float>();

        /// <summary>Stable ids (<c>DestructibleCover.Id</c>) of every secret cache FOUND (its Supercell
        /// collected) by the time this checkpoint was captured (MV-1320) — restored by
        /// <c>SecretCensus.ApplyCheckpointFoundIds</c> BEFORE <see cref="CheckpointDestroyedCoverIds"/> is
        /// re-applied, so a secret broken but never collected correctly re-places its cache on RESUME,
        /// while one already found correctly places nothing.</summary>
        public string[] CheckpointFoundSecretIds = Array.Empty<string>();

        /// <summary>Map ids of every Rocket Crate collected by the time this checkpoint was captured
        /// (MV-1448) - a resume never places one of them again (one collect per crate per run).</summary>
        public string[] CheckpointCollectedRocketCrateIds = Array.Empty<string>();

        /// <summary>Shed ids (MV-1532) whose tethered ability Device was collected by the time this checkpoint was
        /// captured - a resume never re-places a collected one (no double grant).</summary>
        public string[] CheckpointCollectedShedDeviceIds = Array.Empty<string>();

        /// <summary>Stable ids (<c>Vault.Id</c>) of every vault already OPEN by the time this checkpoint
        /// was captured (MV-1321) — restored the same way as <see cref="CheckpointUsedRepairBayIds"/>:
        /// silently re-applying OPEN onto whichever of the freshly-rebuilt level's vaults carry a
        /// matching id, so a resume never places a second cache (one open per vault).</summary>
        public string[] CheckpointOpenedVaultIds = Array.Empty<string>();

        /// <summary>Stable ids (<c>PartsCache.Id</c>) of every Parts Cache already OPENED when this checkpoint was captured
        /// (MV-1478) - restored as inert shells that never pay again - and of every one UNSEALED but not yet opened
        /// (a cache never re-seals, even though a resume rebuilds the area's robots).</summary>
        public string[] CheckpointOpenedPartsCacheIds = Array.Empty<string>();
        public string[] CheckpointUnsealedPartsCacheIds = Array.Empty<string>();

        /// <summary>The vault id of a collected-but-unused VaultKey by the time this checkpoint was
        /// captured (MV-1321), or empty if none is held — the persisted twin of
        /// <see cref="MaxWorlds.Factories.VaultKeyState.HeldVaultId"/>, same reasoning as
        /// <see cref="WeaponCorePending"/>: a cold-boot RESUME between collecting a key and reaching its
        /// vault must not silently lose it.</summary>
        public string CheckpointHeldVaultKeyId = "";

        /// <summary>Area indices whose boss(es) were ALL defeated by the time this checkpoint was
        /// captured (MV-995) — restored on RESUME by silently removing whichever of the freshly-rebuilt
        /// level's bosses stand in one of these areas, so a resume never resurrects a boss the player
        /// already beat (<c>BossCensus.ApplyCheckpointDefeatedAreas</c>). Empty for a save predating this
        /// field, or one with no defeated boss yet — a RESUME then behaves exactly as before this ticket.</summary>
        public int[] CheckpointDefeatedBossAreas = Array.Empty<int>();

        /// <summary>True once this checkpoint's own world finale had already moved past its weapon
        /// moment — the Core collected and, if there is a next world, its morph already applied — into
        /// clean-up or later, at the moment this checkpoint was captured (MV-1129). The persisted twin of
        /// <see cref="MaxWorlds.VFX.WorldFinaleGate.WeaponMomentResolved"/>, which lives only in the live
        /// gate instance a cold-boot RESUME rebuilds fresh with no memory of it. False for a save
        /// predating this field, or one whose finale never reached this point — a RESUME behaves exactly
        /// as before this ticket (the Weapon Core, if its own area is recorded defeated, simply never
        /// reappears).</summary>
        public bool CheckpointFinaleWeaponGranted;

        /// <summary>True once this checkpoint's own world finale's exit was already open at the moment
        /// this checkpoint was captured (MV-1129) — the persisted twin of
        /// <see cref="MaxWorlds.VFX.WorldFinaleGate.IsOpen"/>.</summary>
        public bool CheckpointFinaleExitOpen;

        /// <summary><c>AbilityCreditBank.Banked</c> at the checkpoint (MV-951) — restored the same way
        /// <see cref="CheckpointDeathsTaken"/> is, so a cold-boot RESUME doesn't lose a banked-but-unspent
        /// ability credit to <c>HomeScreen.OnResume</c>'s own transient-state wipe.</summary>
        public int CheckpointAbilityCredits;

        /// <summary><c>UpgradeState</c>'s installed set at the checkpoint (MV-951), by
        /// <c>PartKind</c> name — same string-array idiom as <see cref="CheckpointDestroyedReplicatorIds"/>
        /// since <c>JsonUtility</c> can't serialize a <c>HashSet</c>.</summary>
        public string[] CheckpointInstalledParts = Array.Empty<string>();

        /// <summary><c>DifficultyDirector.Elapsed</c> at the checkpoint (MV-951) — the Invasion Level's
        /// real-time clock. <c>MapRuntime.Build</c> always resets it to zero on every cold-boot scene
        /// build, before a RESUME even knows there's a checkpoint to land in, so a resumed run must
        /// restore it explicitly rather than left at zero.</summary>
        public float CheckpointEscalationElapsed;

        /// <summary><c>DifficultyDirector</c>'s accumulated shed skip-ahead at the checkpoint (MV-951) —
        /// paired with <see cref="CheckpointEscalationElapsed"/> so the Invasion Level resumes at exactly
        /// the value it was captured at, not just the real-time portion of it.</summary>
        public float CheckpointEscalationShedSkipSeconds;

        /// <summary><c>DifficultyDirector.ShedsDestroyed</c> at the checkpoint (MV-951).</summary>
        public int CheckpointEscalationShedsDestroyed;
    }
}
