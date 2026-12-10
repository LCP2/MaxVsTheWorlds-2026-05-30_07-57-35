using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;
using MaxWorlds.Rendering;
using MaxWorlds.Save;
using MaxWorlds.Weapons;

namespace MaxWorlds.Arena
{
    /// <summary>A cover prop as it ended up in the world: the authored data, and the primitive that
    /// carries its collider. The art pass (YT-75) needs both — the data to know what the piece is
    /// meant to be, the object to hide once a real model stands in its place.</summary>
    public readonly struct CoverPiece
    {
        public readonly ArenaCover Cover;
        public readonly GameObject Body;

        public CoverPiece(ArenaCover cover, GameObject body)
        {
            Cover = cover; Body = body;
        }
    }

    /// <summary>
    /// Loads the map and builds it (YT-89). This used to BE the level — a hand-written sequence of
    /// Box() calls, with its dimensions serialized into <c>Backyard_Slice.unity</c>, which is what
    /// made a layout change slow: the scene's copy of the numbers overrode the code's, the actors
    /// standing in the level were placed separately by hand, and an editor scaffold had to exist for
    /// the sole purpose of shoving the two back into agreement (Stage68).
    ///
    /// Now it is a host, not a level. The level is a JSON map under <c>Resources/Maps/</c>; this
    /// component names one, validates it, and hands it to <see cref="MapRuntime"/>. Reshaping the
    /// arena means editing a text file (or dragging a room in the map editor) — no scene edit, no
    /// recompile, no scaffold.
    ///
    /// It keeps its name and its place in the scene because the dressing, backdrop, minimap and map
    /// panel all find the level through it; <see cref="Layout"/> is now a view derived from the map
    /// (<see cref="MapLayoutBridge"/>) rather than a field a human typed.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BackyardPath : MonoBehaviour
    {
        [Tooltip("Dev override only (MV-687): which world to build, a JSON file under Resources/Worlds/ " +
                 "(MV-270). Left empty, the world resolves from the active save's WorldIndex instead — " +
                 "a value baked into the scene would silently shadow that the way BlasterTuning's old " +
                 "serialized fields once did.")]
        [SerializeField] private string worldKey = string.Empty;

        private static readonly List<CoverPiece> NoCover = new List<CoverPiece>(0);
        private static readonly Dictionary<string, GameObject> NoActors = new Dictionary<string, GameObject>(0);

        private MapData _map;
        private WorldConfig _cfg;
        private MapBuild _build;
        private BackyardPathLayout _layout = BackyardPathLayout.Default;
        private AreaAccumulationDirector _areaDirector;
        private WorldRunner _worldRunner;

        /// <summary>The map this level was built from. Null if it failed to load.</summary>
        public MapData Map => _map;

        /// <summary>The world config this level was built from (MV-855) — the same instance
        /// <see cref="WorldRunner"/> parses its gate conditions off of, exposed so a caller (the map
        /// screen, resolving which Replicators still gate a locked door) can read gate conditions without
        /// reloading or re-deriving them. Null if the map failed to load.</summary>
        public WorldConfig Cfg => _cfg;

        /// <summary>Drives the gated arena's ambient population (v0.5 recut spec §2, MV-242). Null if
        /// the map failed to load — there is no run to populate.</summary>
        public AreaAccumulationDirector AreaDirector => _areaDirector;

        /// <summary>The map, described in the rooms-and-gate terms the minimap and the dressing pass
        /// read. Derived from <see cref="Map"/> — not a source of truth.</summary>
        public BackyardPathLayout Layout => _layout;

        public float ShedZ => MapLayoutBridge.ShedZ(_map);
        public float ShedSpawnRadius => MapValidation.SpawnRadius;

        /// <summary>The cover that actually got built — empty if the map failed to load or validate.
        /// The dressing layer reads this rather than the authored set, so it can never plant a tree
        /// where no cover was placed.</summary>
        public IReadOnlyList<CoverPiece> CoverPieces => _build?.Cover ?? (IReadOnlyList<CoverPiece>)NoCover;

        /// <summary>Every built actor's GameObject, by its authored entity id (MV-830) — the same
        /// lookup <see cref="MapRuntime"/> keeps for itself, exposed so a caller (the map screen,
        /// resolving a Replicator's live/destroyed state) can find the live instance behind a
        /// <see cref="MapEntity"/> without threading the whole <see cref="MapBuild"/> through. Empty,
        /// never null, if the map failed to load.</summary>
        public IReadOnlyDictionary<string, GameObject> Actors => _build?.Actors ?? (IReadOnlyDictionary<string, GameObject>)NoActors;

        /// <summary>MV-997: this world's own finale exit gate (real map geometry, built closed) — read
        /// by <see cref="MaxWorlds.VFX.WorldFinaleGate"/>, which forces it open on this world's own final
        /// boss death instead of cutting a fresh gap at runtime. Null for the last world (no
        /// <see cref="WorldTransitions"/> row) or if the map failed to load.</summary>
        public AreaGate ExitGate => _build?.ExitGate;

        /// <summary>The world index this instance's <see cref="Awake"/> actually resolved (MV-766)
        /// — read by the world probe instead of calling <see cref="ActiveWorldIndex"/> a second
        /// time, so the probe reports what THIS run resolved rather than re-deriving it from
        /// whatever the active save currently says (which can have moved on by the time the probe
        /// is read).</summary>
        public int ResolvedWorldIndex { get; private set; }

        private void Awake()
        {
            int worldIndex = ActiveWorldIndex();
            ResolvedWorldIndex = worldIndex;
            ApplyPendingMorphAtRunStart(worldIndex);
            // MV-1448: a world is starting - set the rack's capacity and level the rocket count into this
            // world's band (a checkpoint resume keeps its own count, only capped).
            WorldCatalog.ApplyWorldStartLevelling(worldIndex, raiseToFloor: !SaveSystem.PendingResume.HasValue);
            string key = string.IsNullOrWhiteSpace(worldKey) ? WorldLibrary.KeyForIndex(worldIndex) : worldKey;

            WorldConfig cfg = WorldLibrary.Load(key);
            if (cfg == null) return;   // WorldLibrary has already said why
            _cfg = cfg;

            if (!WorldMapLoader.TryLoad(cfg, out _map, out string reason))
            {
                Debug.LogError($"[BackyardPath] world '{key}' is not playable: {reason}");
                _map = null;
                _cfg = null;
                return;
            }

            // MV-997: stamp the world's own finale exit doorway onto the map BEFORE MapRuntime.Build
            // ever runs MapGeometry.Walls -- this is what makes the exit door real map geometry from
            // boot, not a runtime CutWallGap. A no-op for the last world (WorldTransitions.For is null).
            WorldTransitions.ApplyExitDoorway(_map, cfg, worldIndex);

            _layout = MapLayoutBridge.ToLayout(_map);
            PrepareDeviceBudget(worldIndex);   // MV-1584
            _build = MapRuntime.Build(_map, transform);
            MapRuntime.WorldStartLockedFamilies = -1;
            MapRuntime.WorldStartBoosterThinning = null;

            // After the geometry exists, not before (MV-690): this is what actually sweeps the floor/
            // walls/props MapRuntime just built into this world's own biome — WorldMaterials.Install()'s
            // own AfterSceneLoad self-install runs later still, sees a WorldMaterials already here and
            // stands down, so this call is what decides the palette a run renders with, not that one.
            ApplyWorldMaterials(worldIndex, transform, _build.Cover);

            // ConfigureWorld MUST run before Configure (MV-311): Configure() fills area 1 synchronously,
            // so if the world config lands after that fill, area 1 permanently misses the budget-solver
            // path and is stuck on the legacy AreaPopulation fallback for the rest of the run.
            _areaDirector = new GameObject("Area Accumulation").AddComponent<AreaAccumulationDirector>();
            _areaDirector.transform.SetParent(transform, false);
            _areaDirector.ConfigureWorld(cfg, worldIndex);
            // MV-1566: per-world camera distance (Worlds 2-5 sit 7% further out).
            var camRig = FindFirstObjectByType<MaxWorlds.CameraRig.FixedAngleCameraRig>();
            if (camRig != null) camRig.SetWorld(worldIndex);
            _areaDirector.Configure(_map, _build.Cover);

            // MV-1249: the Mothership's own live per-deck lighting switch, as Max physically crosses
            // into an area of another deck (0.6s blend) — see MothershipDeckLighting's own doc. Only
            // wired for World 5; every other world keeps its single catalog Look applied once above.
            if (WorldCatalog.Get(worldIndex).Id == WorldIds.Mothership)
            {
                var deckLighting = new GameObject("Mothership Deck Lighting").AddComponent<MothershipDeckLighting>();
                deckLighting.transform.SetParent(transform, false);
                deckLighting.Configure(_areaDirector);
            }

            // MV-579 (DECISION, Lee 26 Aug 2026 playtest): sentinels now persist across an area
            // crossing by default — a wedged, unrecallable sentinel used to also vanish and refund on
            // crossing (MV-362/MV-396), which was tolerable when it merely cost a redeploy; once it
            // could permanently block Max's only exit (the bug this ticket fixes), losing it on every
            // crossing stopped being a fair trade. This USED to be gated behind the f_skr (SKIRMISH)
            // fusion's IsForged("f_skr") check (MV-426: "Sentinels survive an area change" was its
            // whole perk) — removed here because it is now the default for every player, not a fusion
            // reward. f_skr keeps its OTHER effect (Teleport snaps to a live sentinel, see
            // PlayerAbilities.TryBlink) untouched; MV-582 is the linked follow-up proposing a
            // replacement for the half this deletes. Do not re-add a teardown here to give it
            // something to do again.

            _worldRunner = new GameObject("World Runner").AddComponent<WorldRunner>();
            _worldRunner.transform.SetParent(transform, false);
            _worldRunner.Configure(cfg, _map, _build, _areaDirector);

            WireAreaGatesToPopulation();

            // MV-1454: the finale directors must exist for THIS world however it was entered.
            MaxWorlds.Bosses.BossVictoryPayoff.EnsureInstalledFor(cfg);
            MaxWorlds.VFX.WorldFinaleGate.EnsureInstalled();
        }

        /// <summary>MV-1584: tells the map build how many ability families are locked at the START of
        /// <paramref name="worldIndex"/> (World 1 authors its own Device areas and ignores it).</summary>
        public static void PrepareDeviceBudget(int worldIndex)
        {
            MapRuntime.WorldStartLockedFamilies = WeaponSystemState.FamiliesLockedAtWorldStart(worldIndex);
            MapRuntime.WorldStartBoosterThinning = WorldCatalog.Get(worldIndex).BoosterThinning;   // MV-1585
        }

        /// <summary>Which world the active save is up to (MV-687) — 0 with no active profile (tests,
        /// captures, a scene with no Home screen involved), matching the pre-MV-687 always-World-1
        /// behaviour. MV-985: honours <see cref="SaveSystem.PendingResume"/> first, ahead of the save's
        /// own <see cref="SaveSlotData.WorldIndex"/> — set by <c>HomeScreen.OnResume</c> just before it
        /// reloads the scene for a checkpoint in a DIFFERENT world than the one already built, so this
        /// Awake resolves the checkpoint's world, not <see cref="SaveSlotData.WorldIndex"/> (which names
        /// the world that plays NEXT, not the one a RESUME is landing back in). Public and static so an
        /// EditMode test can drive it directly with nothing but <see cref="SaveSystem.PendingResume"/>
        /// set.</summary>
        public static int ActiveWorldIndex()
        {
            if (SaveSystem.PendingResume.HasValue) return SaveSystem.PendingResume.Value.WorldIndex;

            // MV-1376: ?world=N on a WebGL page URL boots straight into World N (capture harness).
            int urlWorld = MaxWorlds.Dev.DevModeController.UrlWorldOverride();
            if (urlWorld >= 0) return urlWorld;

            int slot = SaveSystem.ActiveSlot;
            return slot >= 0 ? SaveSystem.Load(slot).WorldIndex : 0;
        }

        /// <summary>MV-753: RUN START's own trigger for a still-pending Weapon Core morph, called
        /// first thing in <see cref="Awake"/> — before this, the morph only ever ran lazily on THE
        /// RIG's first open (<c>WeaponsScreen.Open</c> -&gt; <see cref="WeaponSystemState.OpenWeaponCoreMorphIfPending"/>),
        /// which left <see cref="RigBoard.ActiveWorldIndex"/> on the OLD world for however long the
        /// player fought before first opening WEAPONS.
        /// <see cref="MaxWorlds.Pickups.PickupDirector.OnFactoryDestroyed"/> gates World 2's
        /// one-per-run Rack Module drop on that index already reading 1, so every Replicator destroyed
        /// in that window dropped no Rack Module (Lee: "something happened ... but I had no ability to
        /// pick up"). Calling this here closes the window entirely. Public and static, taking the
        /// already-resolved world index rather than reading the save itself, so an EditMode test can
        /// drive the exact run-start step with no scene/map involved.
        /// <see cref="WeaponSystemState.OpenWeaponCoreMorphIfPending"/> is already idempotent (a no-op
        /// once nothing is banked), so THE RIG's own open ceremony keeps calling it too — a fallback for
        /// anything that never runs a <see cref="BackyardPath"/> at all (the dev capture harness).
        ///
        /// MV-1179: when nothing was pending (the City's own bossless finale grants no Core), this
        /// also re-anchors <see cref="RigBoard.ActiveWorldIndex"/> straight to <paramref name="worldIndex"/>
        /// for a same-board/same-primary advance (the City -&gt; Reef step) — see the method body for
        /// why that's safe.</summary>
        public static void ApplyPendingMorphAtRunStart(int worldIndex)
        {
            if (WeaponSystemState.OpenWeaponCoreMorphIfPending(worldIndex)) return;

            // MV-1179: the City (World 3) grants no Weapon Core of its own -- its finale is bossless,
            // so nothing ever banks a pending morph for the walk into the Reef, and RigBoard.ActiveWorldIndex
            // (only ever advanced by RigBoard.UseWorld, which the morph above is the only other caller
            // of) stays pinned on the City forever. That stale index is what AbilityTuning.ShoulderRackBaseDamageForWorld
            // and the checkpoint both read, so Reef rockets kept hitting at the City/World 2 rate (Lee's
            // bug report). Re-anchor directly, but ONLY when the two rows share the same board and
            // primary (RigBoardResourcePath/PrimaryWeapon) -- i.e. a real morph would have been a
            // no-op anyway -- never when they differ, which would silently skip a morph some OTHER path
            // is supposed to grant instead.
            if (RigBoard.ActiveWorldIndex >= worldIndex) return;

            WorldDefinition current = WorldCatalog.Get(RigBoard.ActiveWorldIndex);
            WorldDefinition target = WorldCatalog.Get(worldIndex);
            if (current.RigBoardResourcePath != target.RigBoardResourcePath) return;
            if (current.PrimaryWeapon != target.PrimaryWeapon) return;

            WeaponSystemState.ApplyWorldLoadout(worldIndex);
        }

        /// <summary>Dresses the arena in the loaded world's own biome (MV-690) — World 1's lawn-green or
        /// World 2's wet concrete, read off <see cref="WorldCatalog"/>'s own row (MV-1141) rather than
        /// comparing <paramref name="worldIndex"/> in place. <see cref="WorldMaterials"/> self-installs
        /// at <c>AfterSceneLoad</c> with the Backyard default, which runs AFTER this Awake — so this
        /// call, not that one, is what actually decides the palette a World 2 run renders with;
        /// finding-or-creating it here rather than waiting for its own install means the floor/wall/prop
        /// sweep never runs twice with two different palettes.</summary>
        private void ApplyWorldMaterials(int worldIndex, Transform host, IReadOnlyList<CoverPiece> cover)
        {
            WorldDefinition world = WorldCatalog.Get(worldIndex);

            var wm = FindFirstObjectByType<WorldMaterials>();
            if (wm == null) wm = new GameObject("WorldMaterials").AddComponent<WorldMaterials>();
            wm.Apply(world.Palette);

            // MV-1141: BackyardLighting (Rendering) must not work out the active look for itself — it
            // cannot see this (Arena/Gameplay) assembly, so the row's own look is handed across here,
            // the moment the world it belongs to is applied.
            BackyardLighting.ActiveLook = world.Look;

            // MV-1343: same hand-off as ActiveLook above -- BackyardLighting (Rendering) cannot see
            // this catalog, so the row's own HDR choice is handed across the moment its world applies.
            BackyardLighting.ActiveUsesHdr = world.UsesHdr;

            // MV-713: the hydroponic reactor and power hatch are IDamageable, so the shape-classified
            // sweep above explicitly leaves them alone (WorldMaterials.IsWorldSurface) — gameplay owns
            // their tint the same way it owns every other damageable's. Reef/Stormdrain are the two
            // biomes so far that want a cosmetic override of their own, applied here rather than at
            // MapRuntime build time so it can never race the sweep above or run before a hutch/gate's
            // own Awake has set up the renderer it recolours.
            if (world.Kit == WorldKit.Reef)
            {
                ApplyReefKit(host, _map, _cfg, cover);
            }
            // MV-755: World 2 never got a kit (MV-690's documented scope cut) and then lost the
            // garden props it was borrowing (MV-750) — this is what replaces both.
            else if (world.Kit == WorldKit.Stormdrain)
            {
                StormdrainDressing.Dress(host, _map, cover);
                // MV-1112: the ground outside every World 2 wall used to be the camera's own clear
                // colour (Lee: "the area to the left of start should be solid ground") — this fills it.
                World2GroundFill.Build(_map, host);
            }
            // MV-1177: Market Street's own surfaces, walls and props — World 3 never got a kit pass
            // until now (MV-1176's own "Do not": the dressing lands in a later ticket, which this is).
            else if (world.Kit == WorldKit.City)
            {
                CityDressing.Dress(host, _map, _cfg, cover);
                // MV-1201: the City's 58 relays are authored as `replicators` (World 2's own machinery)
                // but must not look like World 2's sewer machine — re-skin every one already built into
                // the scene into a Teleport Relay, same "re-skin after the default build" idiom as the
                // Reef hydroponic-reactor pass above.
                foreach (var replicator in FindObjectsByType<Replicator>(FindObjectsSortMode.None))
                    replicator.ApplyCityRelaySkin();
            }
            // MV-1230: the Mothership's own ship kit (cover-piece dressing). MV-1232: the Hangar Bay's
            // own launch-pad hazard marking, now that real floor geometry exists — see ShipDressing.Dress.
            else if (world.Kit == WorldKit.Ship)
            {
                ShipDressing.Dress(host, _map, _cfg, cover);
            }

            // MV-759: a gated world re-skins its own doors into a round portal/sliding set instead of
            // the plain slab MapRuntime already built — now one switch over the row's own gate skin
            // instead of two separate world checks (one here, one inside ApplyReefKit).
            switch (world.GateSkin)
            {
                case WorldGateSkin.Stormdrain:
                    foreach (var gate in FindObjectsByType<AreaGate>(FindObjectsSortMode.None))
                        gate.ApplyStormdrainGateSkin();
                    break;
                case WorldGateSkin.Reef:
                    foreach (var gate in FindObjectsByType<AreaGate>(FindObjectsSortMode.None))
                        gate.ApplyReefSkin();
                    break;
                case WorldGateSkin.City:
                    foreach (var gate in FindObjectsByType<AreaGate>(FindObjectsSortMode.None))
                        gate.ApplyCitySkin();
                    break;
                case WorldGateSkin.Ship:
                    foreach (var gate in FindObjectsByType<AreaGate>(FindObjectsSortMode.None))
                        gate.ApplyShipGateSkin();
                    break;
            }
        }

        /// <summary>World 3's Reef-only cosmetic pass — re-skins every hydroponic reactor
        /// (<see cref="MowerHutch"/>) already built in the scene (its own power hatch gates are
        /// re-skinned by <see cref="ApplyWorldMaterials"/>'s own <c>GateSkin</c> switch, not here),
        /// re-skins the floor/walls with the ticket's own named materials, lays the circuit
        /// spine along their base and turns every outer-edge wall into observation glass (MV-745/
        /// MV-1054: <see cref="ReefKit.DressHull"/> — the generic per-world sweep above only ever wore
        /// World 3 in a recoloured version of every other biome's ground/wall shader, never the
        /// dedicated Reef materials MV-713 shipped), builds the ocean void beyond the map's own edge
        /// (MV-1054 — replaces the flat void a camera used to see past the map, distinct from the
        /// four small per-window parallax layers <see cref="ReefKit.BuildOceanBackdrop"/> still builds
        /// for <see cref="WorldJoinDressing"/>'s own corridor windows), and dresses every authored
        /// "machinery" cover piece into a coolant turret (MV-744: <see cref="ReefDressing"/> is the
        /// routing this world's own kit was missing — <c>ReefKit.BuildCoolantTurret</c> existed since
        /// MV-713 but nothing ever called it), and auto-places hydroponic beds and hull-top lamps on
        /// the open floor (MV-1055: <see cref="ReefHydroponics.PlaceBeds"/> picks WHERE, clear of
        /// every cover piece, gate mouth, garrison point, factory and Replicator; the lamps are part
        /// of <see cref="ReefKit.DressHull"/> itself, mounted straight off the same wall list the
        /// circuit spine and observation glass already walk). Called once per load, only when the
        /// active world's own <c>Kit</c> is <see cref="WorldKit.Reef"/> — every other world leaves
        /// this untouched.</summary>
        private static void ApplyReefKit(Transform host, MapData map, WorldConfig cfg, IReadOnlyList<CoverPiece> cover)
        {
            foreach (var hutch in FindObjectsByType<MowerHutch>(FindObjectsSortMode.None))
            {
                hutch.ApplyReefSkin();
                // MV-1295: every Reef shed IS one of the ticket's 13 named areas (a1, a4, a7, a9, a11,
                // a14, a16, a18, a20, a23, a25, a27, a29) — no per-area filter needed, this loop already
                // only ever sees hutches the Reef's own build produced.
                hutch.ApplyHatcheryClamBehavior();
            }
            // MV-1141: the gate skin loop moved to ApplyWorldMaterials's own GateSkin switch, which now
            // covers both this world and Stormdrain's from one place.

            ReefKit.DressHull(host);
            ReefKit.BuildOceanVoid(host);
            ReefDressing.DressCover(host, cover);
            ReefHydroponics.PlaceBeds(host, map, cfg, cover);

            // MV-1361: the legacy grates/decals (MV-1256) are gone — coplanar with the deck below, they
            // z-fought it. The deck atlas carries vents, hatches, manholes and drains itself.
            // MV-1350: the riveted-plate deck replaces MV-1339's grating patches (the deck's own vent cells
            // are the slatted read) and the caustics overlay (a static dapple is baked into the deck atlas).
            ReefFloorDetail.PlaceDeck(host, cfg);
            ReefFloorDetail.DressFlood(host);

            // MV-1215, Change items 2/3/6: the glow hatch, window wall and wall-mounted dressing —
            // optional per-area vocabulary no shipped config authors yet. Walls are collected AFTER
            // DressHull (not before): a wall DressHull has already dressed carries KeepsOwnMaterial,
            // which WorldMaterials.IsWorldSurface would wrongly exclude (the same MV-1063 trap
            // ReefKit.FindFloorRenderer's own doc documents) — CollectStructuralWalls finds every wall
            // by its StructuralWall tag directly instead, sidestepping that trap entirely.
            List<StructuralWall> walls = ReefKit.CollectStructuralWalls(host);
            float wallHeight = map != null ? map.wallHeight : MapData.DefaultWallHeight;
            float wallThickness = map != null ? map.wallThickness : MapData.DefaultWallThickness;
            ReefAreaKit.BuildDecor(host, cfg);
            ReefAreaKit.BuildWindows(host, cfg, walls, wallHeight, wallThickness);
            ReefAreaKit.BuildWallDressing(host, cfg, walls, wallHeight, wallThickness);
            // MV-1255: the per-area magenta far-wall strip — needs WorldArea data to know which built
            // wall IS a given room's own north side, same reason the three calls above already live
            // here rather than inside ReefKit.DressHull itself.
            ReefAreaKit.BuildFarWallLight(host, cfg, walls, wallHeight);
            // MV-1349: caged amber work lamps + floor pools on every room-facing wall.
            ReefAreaKit.BuildWallLamps(host, cfg, wallHeight, wallThickness);
            // MV-1351: banded riveted plating, ribs, cable tray + pipes, portholes and wall-base life.
            ReefAreaKit.BuildWallRelook(host, cfg, wallHeight, wallThickness);

            // MV-1258: one hero set piece per room type (Lee's 17 Oct table) — needs every structure-kit/
            // wall/gate pass above to have already run, since a room's landmark either stands in its
            // largest already-dressed hull-fill piece's footprint or wraps an already-built AreaGate.
            ReefSetPieces.Build(host, cfg, cover, walls, wallHeight, wallThickness);

            // MV-1257: marine snow, bubble streams, light flicker/pulse and the steam/spark hazard
            // flavour — runs last, after every drum/manifold/console/lamp/strip it reads back by name
            // has already been built by the calls above.
            ReefAmbientLife.Build(host);
        }

        /// <summary>Gives each area a head start on its ambient population (MV-245): the moment the
        /// gate guarding it breaks, not the moment the player is later found standing inside it — the
        /// gap between those two is exactly the time the player still needs to walk through the
        /// doorway, which is what lets the room be fully populated before they can see it.</summary>
        private void WireAreaGatesToPopulation()
        {
            if (_map.links == null) return;

            foreach (MapLink link in _map.links)
            {
                if (link == null || string.IsNullOrEmpty(link.gate)) continue;

                int nextArea = AreaAccumulationDirector.AreaIndexOf(link.to);
                if (nextArea <= 0) continue;   // e.g. area10 -> compost: the boss arena, not gated by this

                if (!_build.Actors.TryGetValue(link.gate, out GameObject gateGo) || gateGo == null) continue;

                AreaGate gate = gateGo.GetComponent<AreaGate>();
                if (gate == null) continue;   // e.g. boss_gate is the adopted SubZoneGate, not an AreaGate

                // MV-1096: this closure already knows exactly which authored gate just broke — the one
                // piece of identity EnterArea's own areaIndex-only signature can't carry for a two-level
                // area (World 2's a10/a11/a12, visited through two different gates).
                string enteredGateId = link.gate;
                gate.Opened += () => _areaDirector.EnterArea(nextArea, enteredGateId);
            }
        }

        // --- MV-766: runtime probe -------------------------------------------------------------
        //
        // Five candidate causes for World 2 rendering as the Backyard were traced through the
        // source and all five were eliminated — on paper the merged code resolves World 2
        // correctly. This is what makes the running build state what it actually resolved, read
        // from the live objects, so nobody guesses again from a second static reading.

        private static bool s_probeLogged;

        /// <summary>Wired into <see cref="Bootstrap.WorldProbeLineProvider"/> once, from the one
        /// assembly that can see both the Arena types (this world index, the Stormdrain dressing
        /// host) and the Rendering types (the palette, the applied look) without Core reaching into
        /// either.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallWorldProbe() => Bootstrap.WorldProbeLineProvider = BuildWorldProbeLine;

        /// <summary>
        /// <c>W&lt;index&gt; &lt;paletteName&gt; / &lt;lookName&gt; fog&lt;density&gt; dress&lt;n&gt;</c>
        /// — every field read off the live object that actually resolved it, never recomputed from
        /// the world index. Static and self-contained (no instance required) so an EditMode test can
        /// drive it with nothing but <see cref="MaterialLibrary.Palette"/> set.
        /// </summary>
        public static string BuildWorldProbeLine()
        {
            var path = FindFirstObjectByType<BackyardPath>();
            int worldIndex = path != null ? path.ResolvedWorldIndex : -1;

            string paletteName = NameOfPalette(MaterialLibrary.Palette);

            var lighting = FindFirstObjectByType<BackyardLighting>();
            string lookName = lighting != null ? NameOfLook(lighting.Look) : "none";

            float fogDensity = RenderSettings.fogDensity;

            GameObject dressing = GameObject.Find("Stormdrain Dressing");
            int dressingCount = dressing != null ? dressing.transform.childCount : 0;

            string line = $"W{worldIndex} {paletteName} / {lookName} fog{fogDensity:F3} dress{dressingCount}";

            if (!s_probeLogged && lighting != null)
            {
                s_probeLogged = true;
                Debug.Log($"[WorldProbe] {line}");
            }

            return line;
        }

        /// <summary>MV-1141: the probe's name for a palette, read off whichever catalog row claims it
        /// instead of three named-palette comparisons — the same reason the row's own <c>Id</c> exists,
        /// just capitalised to match this probe's pre-MV-1141 wording exactly (<c>MV766WorldProbeTests</c>
        /// asserts the capitalised form and is not one of the tests rule 7 permits editing).</summary>
        private static string NameOfPalette(BiomePalette p)
        {
            for (int i = 0; i < WorldCatalog.Count; i++)
            {
                WorldDefinition row = WorldCatalog.Get(i);
                if (p.Equals(row.Palette)) return CapitalizeFirst(row.Id);
            }
            return "custom";
        }

        private static string CapitalizeFirst(string s) =>
            string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        private static string NameOfLook(BackyardLook l)
        {
            if (l.Equals(BackyardLook.Default)) return "Default";
            if (l.Equals(BackyardLook.Stormdrain)) return "Stormdrain";
            return "custom";
        }
    }
}
