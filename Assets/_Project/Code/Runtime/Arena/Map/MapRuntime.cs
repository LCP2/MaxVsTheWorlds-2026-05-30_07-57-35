using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Bosses;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;
using MaxWorlds.Pickups;
using MaxWorlds.Rendering;
using MaxWorlds.UI;
using MaxWorlds.VFX;

namespace MaxWorlds.Arena
{
    /// <summary>What a map build produced. The dressing pass needs the cover it actually got, not the
    /// cover that was authored — those differ the moment a piece fails validation.</summary>
    public sealed class MapBuild
    {
        public readonly List<CoverPiece> Cover = new List<CoverPiece>(8);
        public readonly Dictionary<string, GameObject> Actors = new Dictionary<string, GameObject>();

        /// <summary>The factories this map built, in the order it authored them.</summary>
        public readonly List<MowerHutch> Factories = new List<MowerHutch>(2);

        /// <summary>The Replicators this map built (MV-706), in the order it authored them.</summary>
        public readonly List<Replicator> Replicators = new List<Replicator>(2);

        /// <summary>The Assembly Cradles this map built (MV-1232), in the order it authored them.</summary>
        public readonly List<AssemblyCradle> Cradles = new List<AssemblyCradle>(2);

        /// <summary>The pylons this map built (MV-1294), in the order it authored them.</summary>
        public readonly List<Pylon> Pylons = new List<Pylon>(4);

        /// <summary>The explosive canisters this map built (MV-1296), in the order it authored them.</summary>
        public readonly List<Canister> Canisters = new List<Canister>(4);

        /// <summary>The airlock panels this map built (MV-1305), in the order it authored them.</summary>
        public readonly List<AirlockPanel> Airlocks = new List<AirlockPanel>(4);

        /// <summary>The challenge pads this map built (MV-1318), in the order it authored them.</summary>
        public readonly List<ChallengePad> Challenges = new List<ChallengePad>(4);

        /// <summary>The repair bays this map built (MV-1319), in the order it authored them.</summary>
        public readonly List<RepairBay> RepairBays = new List<RepairBay>(4);

        /// <summary>The Parts Caches this map built (MV-1478), in the order it authored them.</summary>
        public readonly List<PartsCache> PartsCaches = new List<PartsCache>(4);

        /// <summary>The ZERO POINT plinths this map built (MV-1606): none when e_zp was already owned.</summary>
        public readonly List<ZeroPointPlinth> ZeroPointPlinths = new List<ZeroPointPlinth>(1);

        /// <summary>The vaults this map built (MV-1321), in the order it authored them.</summary>
        public readonly List<Vault> Vaults = new List<Vault>(2);

        /// <summary>The bosses this map built (MV-561), in the order it authored them. Not always a
        /// <see cref="BigBermudaBoss"/> (MV-1127: a "sludgequeen" id dispatches to
        /// <see cref="SludgequeenBoss"/> instead), so this is keyed on the shared <see cref="MonoBehaviour"/>
        /// base — same "key, never a concrete boss type" reasoning <see cref="BossCensus"/> already
        /// uses.</summary>
        public readonly List<MonoBehaviour> Bosses = new List<MonoBehaviour>(2);

        /// <summary>MV-997: this world's own finale exit gate, if <see cref="MapData.exitDoorway"/> was
        /// set before <see cref="MapRuntime.Build"/> ran — closed until <see cref="MaxWorlds.VFX.WorldFinaleGate"/>
        /// opens it on the world's final boss death. Null for a map with no exit doorway (the last
        /// world, or any fixture that never called <see cref="WorldTransitions.ApplyExitDoorway"/>).</summary>
        public AreaGate ExitGate;
    }

    /// <summary>MV-972: a world-placed actor that spawns/respawns after <see cref="MapRuntime.Build"/>
    /// has already returned (a robot, garrisoned or released long after the map — and its
    /// <see cref="MapStaticBatchRoot"/> — exist), and that already owns an intrinsic visibility toggle
    /// of its own (a Lurker's submerge/emerge, an Anglerfish's range fade) which the area gate must
    /// combine with rather than fight by writing straight to <c>Renderer.enabled</c> the way it does for
    /// ordinary static geometry. <see cref="SetZoneGateVisible"/> is called only from
    /// <see cref="MapStaticBatchRoot.ApplyAreaGate"/> — on a zone change and at most 4x/second, never
    /// per frame — so an implementation must be cheap but need not be allocation-free on its own.</summary>
    public interface IZoneGatedActor
    {
        /// <summary>This actor's current world position — read by the gate to decide the MV-972 "never
        /// hidden while within 22 m of Max" chase override, since this actor's own zone tag is its HOME
        /// area (stamped once at spawn), not a live position the gate re-resolves every tick.</summary>
        Vector3 ZoneGatePosition { get; }

        /// <summary>The gate's own verdict — combine with whatever this actor's own intrinsic visibility
        /// state already is (never simply overwrite it).</summary>
        void SetZoneGateVisible(bool visible);
    }

    /// <summary>MV-882 originally combined every GameObject <see cref="MapRuntime.Build"/> hands it via
    /// <c>StaticBatchingUtility.Combine</c>'s (gos, staticBatchRoot) overload. MV-934 replaces that call
    /// (see <see cref="CombineZoneGeometry"/>'s own doc for why: static batching shares one vertex buffer
    /// but still submits one draw call per original renderer, so it never actually reduced World 2's
    /// set-pass count) with a real <c>Mesh.CombineMeshes</c> pass, gated the same (zone, material)
    /// granularity <see cref="ApplyAreaGate"/> already switches on and off. Every combined object is a
    /// NEW GameObject parented under this one, alongside the untouched originals (now disabled, not
    /// destroyed) — <see cref="Statics"/> below still reflects <c>MapRuntime.Build</c>'s own declared
    /// list, not the post-combine hierarchy, since that is what an EditMode test needs to assert "this
    /// kind is/isn't safe to batch" (MV882StaticBatchingTests) independent of what actually got folded
    /// into a combined mesh this run.
    ///
    /// Deferred to <see cref="Start"/> rather than called inline at the end of Build: <c>BackyardPath.
    /// Awake</c> still has to run <c>ApplyWorldMaterials</c> (and, for World 2, <c>StormdrainDressing.
    /// Dress</c>; for World 3, <c>ReefKit.ApplyReefKit</c>) AFTER Build returns, to give this geometry
    /// its real biome material — and Unity's own static-batching caveat is that a material swapped onto
    /// a renderer AFTER it has been combined does not reliably render (the same hazard
    /// <see cref="MaxWorlds.Arena.BackyardDressing"/> avoids by dressing its kit props before calling
    /// <c>StaticBatchingUtility.Combine</c> itself). <see cref="Start"/> is guaranteed by Unity to run
    /// after every object's <c>Awake</c> has already fired this scene — the same guarantee
    /// <see cref="MaxWorlds.VFX.RuntimeSurfaceDirector"/>'s own one-shot sweep relies on — so every
    /// world's biome dressing has already landed by the time this fires. World 1's own dressing
    /// (<see cref="MaxWorlds.Arena.BackyardDressing"/> and its three siblings, MV-932) relies on the same
    /// guarantee one step further out: each self-installs via <c>[RuntimeInitializeOnLoadMethod(
    /// AfterSceneLoad)]</c>, which Unity always fires after every <c>Awake</c> this scene but before any
    /// <c>Start</c> — so it too has already finished building by the time this fires. Public (not internal) so an
    /// EditMode test can read <see cref="Statics"/> straight off the built hierarchy (Rule 2: a
    /// resolved value, not an authored constant) — this project's EditMode test assembly carries no
    /// <c>InternalsVisibleTo</c> back to Gameplay.</summary>
    [MaxWorlds.Core.PerfSection("map/gate")]
    public sealed class MapStaticBatchRoot : MonoBehaviour
    {
        private GameObject[] _statics;
        private MapData _map;
        private Dictionary<Renderer, List<string>> _rendererZones;
        private AreaAccumulationDirector _areaDirector;
        private Transform _target;

        /// <summary>MV-972: the live map's own gate — set in <see cref="Start"/>, cleared in
        /// <see cref="OnDestroy"/>. One map is ever loaded at a time in this game, so a plain static
        /// back-pointer (rather than a scene-wide <c>FindFirstObjectByType</c> call from every robot
        /// spawn/respawn) is enough — the same reasoning <see cref="AreaAccumulationDirector"/>'s own
        /// singleton-ish usage already relies on elsewhere in this codebase.</summary>
        private static MapStaticBatchRoot _active;

        /// <summary>MV-1042: every one of the 11 production readers reaches this through `?.`, whose
        /// own null check is a raw reference check, never Unity's overloaded `==` — so a destroyed
        /// instance (fake-null) used to sail straight through it and into a corpse. Collapsing that
        /// case to a REAL null here, using the overloaded `==` (the same fake-null idiom MV-981
        /// already established at <see cref="ApplyAreaGate"/>), makes every `?.` call site safe
        /// without touching any of them.</summary>
        public static MapStaticBatchRoot Active
        {
            get => _active != null ? _active : null;
            private set => _active = value;
        }

        /// <summary>MV-972: every <see cref="IZoneGatedActor"/> registered with this gate (currently:
        /// every live <c>RobotEnemy</c>, via <c>SetAreaIndex</c>) and the zone id it was last stamped
        /// with — its HOME area, not a live position (see <see cref="IZoneGatedActor"/>'s own doc for
        /// why). Never pruned: these actors are pooled, not destroyed, for the lifetime of a loaded map.</summary>
        private readonly Dictionary<IZoneGatedActor, string> _gatedActors = new Dictionary<IZoneGatedActor, string>(64);

        /// <summary>MV-972: reused across every <see cref="ApplyAreaGate"/> call (the throttled
        /// <see cref="TickDynamicGate"/> tick included) instead of a fresh <c>HashSet</c>/<c>List</c>
        /// each time — the ticket's own "no allocation per evaluation" rule for the throttled 4x/second
        /// path.</summary>
        private readonly HashSet<string> _activeScratch = new HashSet<string>();
        private readonly List<MapZone> _activeZonesScratch = new List<MapZone>(8);

        /// <summary>MV-972: how far (XZ, metres) Max may stand from a linked neighbour's own shared
        /// gate/boundary for that neighbour to draw — see the ticket's own "the phone camera sees ~15 m
        /// from Max" reasoning. Squared once, compared without a square root every evaluation.</summary>
        private const float NeighbourGateRangeMetres = 22f;
        private const float NeighbourGateRangeSq = NeighbourGateRangeMetres * NeighbourGateRangeMetres;

        /// <summary>MV-972: <see cref="TickDynamicGate"/>'s own throttle — "at most 4x/second, never per
        /// frame" per the ticket.</summary>
        private const float DynamicGateIntervalSeconds = 0.25f;
        private float _nextDynamicGateTime;

        /// <summary>MV-925: the zone id <see cref="ApplyAreaGate"/> last gated to — the readout's own
        /// "which zone is the gate actually current on" figure (see <see cref="RecordRendererCensus"/>).</summary>
        private string _currentGateZoneId;

        /// <summary>MV-925: the active set (current zone + linked neighbours + footprint-sharing
        /// overlays) <see cref="ApplyAreaGate"/> last computed — kept so <see cref="Update"/> can ask
        /// "is the zone under Max's own feet actually lit right now" every frame without recomputing it.</summary>
        private HashSet<string> _activeZoneIds;

        /// <summary>MV-890: every tagged renderer that was ALREADY disabled the first time this class
        /// ever looks (snapshotted in <see cref="Start"/>, before the first <see cref="ApplyAreaGate"/>
        /// call) — a cover piece's own box, retired by <c>StormdrainDressing.Dress</c> (and
        /// <c>BackyardDressing</c>/<c>ReefDressing</c>'s own copies of the same "collider stays, art
        /// swaps" contract) via <c>Renderer.enabled = false</c> during the SAME <c>Awake</c>, before this
        /// component's own <c>Start</c> ever runs. Before this fix, <see cref="ApplyAreaGate"/> re-enabled
        /// one of these the moment its zone became current — a dressed box has no art of its own left, so
        /// turning it back on is exactly the reported "pipes encased in grey blocks" regression: the
        /// full-size collider box drawing again, swallowing the (still-enabled, never-gated) dressing prop
        /// sitting inside its footprint. A renderer in this set is never touched by the gate again, for
        /// the same reason <see cref="ApplyAreaGate"/>'s own doc already gives for an UNTAGGED renderer:
        /// once something else has taken over deciding whether it draws, the gate must leave it alone.</summary>
        private HashSet<Renderer> _dressedHidden;

        /// <summary>MV-1038 item 3: each live pickup's own last-registered zone id, tracked separately
        /// from <see cref="_rendererZones"/> (which is keyed by renderer, not by pickup) so <see
        /// cref="ReregisterPickupIfZoneChanged"/> can answer "has this pickup actually crossed a zone
        /// boundary" with one dictionary lookup and a string compare — no <c>GetComponentsInChildren</c>
        /// walk, no allocation — on every frame a live Magneto pull calls it, the overwhelming majority
        /// of which stay inside the one zone the pull started in.</summary>
        private readonly Dictionary<Pickup, string> _pickupZone = new Dictionary<Pickup, string>();

        /// <summary>MV-932: World 1's dressing (<see cref="MaxWorlds.Arena.BackyardDressing"/>,
        /// <see cref="MaxWorlds.Arena.BackyardBackdrop"/>, <see cref="MaxWorlds.Arena.BackyardHomeShed"/>,
        /// <see cref="MaxWorlds.Arena.BackyardEntryDoor"/>) builds on its own scene-root GameObject, not
        /// as a sibling of this map's own root the way World 2/3's dressing does — so
        /// <see cref="RecordRendererCensus"/> cannot find it just by walking <c>areaRoot</c>'s own
        /// children. Populated once, in <see cref="TagBackyardDressing"/>.</summary>
        private readonly List<Transform> _externalDressingRoots = new List<Transform>(4);

        /// <summary>MV-937 diagnostic: how many times <see cref="ApplyAreaGate"/> has actually run for
        /// this instance — read by a test (or a future debug readout) to prove the self-heal in
        /// <see cref="Update"/> is not re-applying the gate needlessly while Max merely stands or walks
        /// inside a zone that is already active. Never consulted for a gameplay decision.</summary>
        public int ApplyAreaGateCallCount { get; private set; }

        /// <summary>MV-978 diagnostic: how many times <see cref="RecordRendererCensus"/> has actually run
        /// — read by a test to prove a zone change no longer triggers the ~30k-renderer
        /// <c>GetComponentsInChildren</c> walk that used to re-run on every <see cref="ApplyAreaGate"/>
        /// call (see that method's own doc). Never consulted for a gameplay decision.</summary>
        public int RendererCensusRunCount { get; private set; }

        /// <summary>MV-1039 diagnostic: "is this zone one of the ones the render gate currently has
        /// active" — the same <see cref="_activeZoneIds"/> check <see cref="RegisterGatedActor"/> already
        /// makes inline, exposed so a fall's own recorded context can name whether the zone Max fell out
        /// of was actually lit at the time.</summary>
        public bool IsZoneActive(string zoneId) =>
            !string.IsNullOrEmpty(zoneId) && _activeZoneIds != null && _activeZoneIds.Contains(zoneId);

        /// <summary>Every GameObject <c>MapRuntime.Build</c> classified as never moving (MV-882's own
        /// list; MV-934's <see cref="CombineZoneGeometry"/> is what actually folds these into combined
        /// meshes now, but this stays the declared classification an EditMode test asserts against).</summary>

        public IReadOnlyList<GameObject> Statics => _statics;

        public void Configure(GameObject[] statics, MapData map, Dictionary<Renderer, List<string>> rendererZones)
        {
            _statics = statics;
            _map = map;
            _rendererZones = rendererZones;
        }

        /// <summary>MV-972: registers (or re-registers) <paramref name="actor"/> with this gate under its
        /// own HOME zone id — called by <c>RobotEnemy.SetAreaIndex</c> every time a robot is placed or
        /// reused from its pool, since a pooled robot must be re-tagged for its new life exactly the way
        /// <c>AreaIndex</c> itself already is. A null/empty <paramref name="zoneId"/> (the pooled-reset
        /// moment between lives, <c>AreaIndex = 0</c>) is a deliberate no-op — the robot is inactive at
        /// that instant anyway (see <c>RobotEnemy.Apply</c>), and the next real placement re-registers
        /// it. Applies the current gate's own verdict immediately, so a robot spawned into an already-
        /// dark zone starts hidden rather than flashing visible for one frame until the next tick.</summary>
        public void RegisterGatedActor(IZoneGatedActor actor, string zoneId)
        {
            if (actor == null || string.IsNullOrEmpty(zoneId)) return;
            _gatedActors[actor] = zoneId;

            bool visible = _activeZoneIds != null && _activeZoneIds.Contains(zoneId);
            if (!visible && _target != null)
            {
                Vector3 ap = actor.ZoneGatePosition;
                float dx = ap.x - _target.position.x;
                float dz = ap.z - _target.position.z;
                visible = dx * dx + dz * dz <= NeighbourGateRangeSq;
            }
            actor.SetZoneGateVisible(visible);
        }

        /// <summary>MV-981: drops <paramref name="actor"/> out of <see cref="_gatedActors"/> — call this
        /// from any <see cref="IZoneGatedActor"/> implementer's own <c>OnDestroy</c> that can actually be
        /// destroyed (a <c>CorrosionPuddle</c> on expiry; a robot/Replicator on scene teardown). Without
        /// this, a destroyed actor's dictionary entry outlives it, and the next <see cref="ApplyAreaGate"/>
        /// reads <c>actor.ZoneGatePosition</c> off a Unity object that no longer exists — a
        /// <c>MissingReferenceException</c> that used to abort the whole gate pass (MV-981's own root
        /// cause). Safe to call on an actor never registered, or after <see cref="Active"/> has already
        /// gone null (scene teardown order is not guaranteed).</summary>
        public void UnregisterGatedActor(IZoneGatedActor actor)
        {
            if (actor == null) return;
            _gatedActors.Remove(actor);
        }

        /// <summary>MV-972: tags every renderer under <paramref name="worldPos"/>'s own resolved zone —
        /// for anything spawned well after <see cref="MapRuntime.Build"/> returns that never moves once
        /// placed (a pickup dropped by a dying robot or a destroyed shed), so it doesn't need
        /// <see cref="IZoneGatedActor"/>'s live chase override, just a one-time zone tag exactly like a
        /// map-authored piece gets at build time. Applies the current gate's own verdict to these
        /// renderers immediately, for the same "don't flash visible for a frame" reason
        /// <see cref="RegisterGatedActor"/> does.
        ///
        /// MV-988: a renderer that is ALREADY disabled at the moment it is handed in here — a pickup's
        /// greybox <c>Visual</c>, hidden by <c>PickupArtDirector.HideGreybox</c> in the same call chain
        /// that drops it via <c>Pickup.Place</c>, just before <c>PickupDirector.SpawnDrop</c> calls this
        /// method — is folded into <see cref="_dressedHidden"/> exactly like <see cref="Start"/>'s own
        /// snapshot does for map-authored dressing, instead of being stamped <c>visible</c> here and then
        /// re-enabled by every later <see cref="ApplyAreaGate"/> zone change. Without this, the greybox
        /// box redraws alongside the designed art the moment its zone next gates on.</summary>
        public void RegisterAtPosition(Renderer[] renderers, Vector3 worldPos)
        {
            if (_map == null || _rendererZones == null || renderers == null) return;
            MapZone zone = _map.ZoneAt(worldPos.x, worldPos.y, worldPos.z) ?? MapRuntime.NearestFloorZone(_map, worldPos.x, worldPos.z);
            if (zone == null) return;

            bool visible = _activeZoneIds != null && _activeZoneIds.Contains(zone.id);
            foreach (Renderer r in renderers)
            {
                if (r == null) continue;
                if (!_rendererZones.TryGetValue(r, out List<string> zones))
                    _rendererZones[r] = zones = new List<string>(1);
                if (!zones.Contains(zone.id)) zones.Add(zone.id);

                if (!r.enabled)
                {
                    _dressedHidden ??= new HashSet<Renderer>();
                    _dressedHidden.Add(r);
                    continue;
                }
                r.enabled = visible;
            }
        }

        /// <summary>MV-1038: strips every one of <paramref name="renderers"/> out of this gate's own
        /// bookkeeping — from <see cref="_rendererZones"/> AND <see cref="_dressedHidden"/>. Call this
        /// from any path that returns a POOLED pickup to its pool (<c>PickupDirector.Collect</c>,
        /// <c>RetireCell</c>), before the pool hands it back out to a fresh <see cref="RegisterPickup"/>
        /// call at some other position. Without this, a renderer this gate disabled for the pickup's OLD
        /// zone — or one <see cref="RegisterAtPosition"/> used to fold into <see cref="_dressedHidden"/>
        /// simply because it happened to read disabled at that exact moment — kept that stale state
        /// forever once the pickup was re-placed somewhere else: the pooled-pickup regression this
        /// ticket fixes. A no-op for a renderer this gate never tagged.</summary>
        public void Unregister(Renderer[] renderers)
        {
            if (renderers == null) return;
            foreach (Renderer r in renderers)
            {
                if (r == null) continue;
                _rendererZones?.Remove(r);
                _dressedHidden?.Remove(r);
            }
        }

        /// <summary>Pickup.BuildVisual/BuildWeaponCoreVisual's own name for the greybox stand-in
        /// primitive — mirrors <c>PickupArtDirector.HideGreybox</c>'s own <c>pickup.Find("Visual")</c>.</summary>
        private const string PickupGreyboxName = "Visual";

        /// <summary>PickupArtDirector's own <c>ArtPrefix</c> — the designed-art child it builds (once)
        /// and renames to <c>"PartArt:" + key</c>. Its PRESENCE (not any renderer's current enabled
        /// state — see <see cref="ApplyPickupZoneTag"/>'s own doc for why that signal is unsafe) is what
        /// tells <see cref="ApplyPickupZoneTag"/> this pickup's greybox is HideGreybox's to own, not the
        /// gate's.</summary>
        private const string PickupDesignedArtPrefix = "PartArt:";

        /// <summary>MV-1038: registers a pickup's renderers by what they ARE — a walk-over collectible
        /// that gets POOLED and re-placed, not static geometry dropped once and forgotten the way <see
        /// cref="RegisterAtPosition"/> assumes (that method still exists, unchanged, for its other,
        /// genuinely-static callers). Tags each renderer to <paramref name="worldPos"/>'s own resolved
        /// zone ONLY — replacing whatever zone a previous life left behind, never appending, unlike
        /// <see cref="RegisterAtPosition"/>'s own "appends and never removes" behaviour — and sets it to
        /// the gate's current verdict for that zone. See <see cref="ApplyPickupZoneTag"/> for the one
        /// carve-out (the art-hidden greybox). Called by <c>PickupDirector.SpawnDrop</c> for every drop,
        /// fresh or pooled — the pool doesn't know the difference and doesn't need to.</summary>
        public void RegisterPickup(Pickup p, Vector3 worldPos)
        {
            if (_map == null || _rendererZones == null || p == null) return;
            MapZone zone = _map.ZoneAt(worldPos.x, worldPos.y, worldPos.z) ?? MapRuntime.NearestFloorZone(_map, worldPos.x, worldPos.z);
            if (zone == null) return;

            _pickupZone[p] = zone.id;
            ApplyPickupZoneTag(p, zone);
        }

        /// <summary>MV-1038 item 3: re-registers <paramref name="p"/> only if <paramref name="worldPos"/>
        /// resolves to a different zone than its last registration — the Magneto pull in
        /// <c>PickupDirector.Update</c> steps a live pickup toward Max frame by frame rather than placing
        /// it once via <c>Pickup.Place</c>, so nothing else re-tags it as it moves. Cheap on the
        /// overwhelmingly common case (a pull that never leaves the zone it started in): one <see
        /// cref="MapData.ZoneAt(float,float,float)"/> resolve plus a dictionary lookup and string
        /// compare against <see cref="_pickupZone"/>, no <c>GetComponentsInChildren</c> walk and no
        /// allocation unless the zone actually changed.</summary>
        public void ReregisterPickupIfZoneChanged(Pickup p, Vector3 worldPos)
        {
            if (_map == null || _rendererZones == null || p == null) return;
            MapZone zone = _map.ZoneAt(worldPos.x, worldPos.y, worldPos.z) ?? MapRuntime.NearestFloorZone(_map, worldPos.x, worldPos.z);
            if (zone == null) return;
            if (_pickupZone.TryGetValue(p, out string current) && current == zone.id) return;

            _pickupZone[p] = zone.id;
            ApplyPickupZoneTag(p, zone);
        }

        /// <summary>The shared per-renderer tagging pass <see cref="RegisterPickup"/> and <see
        /// cref="ReregisterPickupIfZoneChanged"/> both apply once they've resolved the zone to tag to.
        ///
        /// Never files a pickup renderer into <see cref="_dressedHidden"/>, and never re-touches the ONE
        /// legitimate permanently-hidden pickup renderer: the greybox <see cref="PickupGreyboxName"/>
        /// stand-in, whose visibility <c>PickupArtDirector.HideGreybox</c> owns once designed art exists.
        /// That carve-out is keyed on a STRUCTURAL fact — a <see cref="PickupDesignedArtPrefix"/> child
        /// actually exists — rather than "this renderer currently reads disabled and was never tracked
        /// before", which <see cref="Unregister"/> makes an unsafe signal: a pool-returned pickup's
        /// renderers are ALWAYS untracked (that's what Unregister just did to them), so a stale-disabled
        /// ART renderer — the exact bug this ticket fixes — would misread as "the greybox" and stay
        /// hidden forever under the old signal. A kind with no designed art (a failed <c>WeaponPartArt.Build</c>,
        /// or a <see cref="PickupKind.WeaponCore"/>, whose own <c>Visual</c> IS its only art, not a
        /// stand-in — <c>OnPickupRegistered</c> never builds it a <see cref="PickupDesignedArtPrefix"/>
        /// child at all) is untouched by the carve-out: its <c>Visual</c> gates like any other renderer.</summary>
        private void ApplyPickupZoneTag(Pickup p, MapZone zone)
        {
            bool visible = _activeZoneIds != null && _activeZoneIds.Contains(zone.id);
            bool hasDesignedArt = HasDesignedArtChild(p.transform);

            foreach (Renderer r in p.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                if (hasDesignedArt && r.gameObject.name == PickupGreyboxName) continue;

                _rendererZones[r] = new List<string>(1) { zone.id };
                r.enabled = visible;
            }
        }

        private static bool HasDesignedArtChild(Transform pickup)
        {
            for (int i = 0; i < pickup.childCount; i++)
                if (pickup.GetChild(i).name.StartsWith(PickupDesignedArtPrefix, System.StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>MV-978: <see cref="RegisterGatedActor"/> for an actor that spawns at runtime with no
        /// home zone id of its own to hand in — a <c>CorrosionPuddle</c> dropped wherever a Pipe Turret's
        /// shot lands. Resolves <paramref name="worldPos"/>'s own zone the same one-time way
        /// <see cref="RegisterAtPosition"/> already does for a renderer spawned the same way, then
        /// defers to the ordinary actor registration for the visibility verdict and the 22 m chase
        /// override.</summary>
        public void RegisterGatedActorAtPosition(IZoneGatedActor actor, Vector3 worldPos)
        {
            if (actor == null || _map == null) return;
            MapZone zone = _map.ZoneAt(worldPos.x, worldPos.y, worldPos.z) ?? MapRuntime.NearestFloorZone(_map, worldPos.x, worldPos.z);
            if (zone == null) return;
            RegisterGatedActor(actor, zone.id);
        }

        /// <summary>MV-972: a renderer some OTHER system just permanently hid, independent of
        /// <see cref="Start"/>'s own one-time <see cref="_dressedHidden"/> snapshot — a destroyed shed's
        /// body (<c>MowerHutch.ApplyDestructionEffects</c>), a destroyed fitting (<c>ShedFitting.OnDestroyed</c>),
        /// or a Replicator's primitive-cube-to-generated-mesh swap (<c>Replicator.BuildBody</c>, measured
        /// to run at an UNRELIABLE time relative to that snapshot when the component is added during
        /// <see cref="MapRuntime.Build"/> rather than a live scene boot — an EditMode build left it
        /// enabled at snapshot time, only disabled afterward). Folded into that SAME set either way, so
        /// the gate never re-enables it just because its zone came back into the active set. A
        /// Replicator's actual destruction (<c>Replicator.ApplyDestructionEffects</c>) needs no call
        /// here of its own: it deactivates the whole generated body GameObject rather than toggling a
        /// renderer this gate would ever re-enable.</summary>
        public void MarkPermanentlyHidden(Renderer r)
        {
            if (r == null) return;
            _dressedHidden ??= new HashSet<Renderer>();
            _dressedHidden.Add(r);
        }

        /// <summary>MV-1631 diagnostics: the zone ids <paramref name="r"/> is gated by, and whether the gate treats it as permanently hidden.</summary>
        public string DescribeGate(Renderer r)
        {
            if (r == null) return "null";
            string zones = _rendererZones != null && _rendererZones.TryGetValue(r, out List<string> z) ? string.Join("+", z) : "UNTAGGED";
            bool dressed = _dressedHidden != null && _dressedHidden.Contains(r);
            return "zones=" + zones + (dressed ? " DRESSED-HIDDEN" : "");
        }

        private void Start()
        {
            // MV-887 change 5, widened by MV-904: the dressing kit (StormdrainDressing) is a SIBLING of
            // this map's own root, built later in the same Awake as MapRuntime.Build — by the time
            // Start() fires, Unity guarantees every Awake this frame has already run (the same guarantee
            // this class's own doc comment already leans on for the static-batch combine above), so its
            // whole "Stormdrain Dressing" host already exists and can be folded into the same per-zone
            // index MapRuntime.Build populated. MV-887 originally tagged only the "Sludge" child of that
            // host, so every OTHER thing StormdrainDressing.Dress builds — wall kerbs/pipes/lamps/
            // soffits, the overhead structure, the drain-machinery props that replace cover boxes, panel
            // joints/bays/stains, hazard-bulkhead fittings — stayed untagged and therefore always
            // enabled, everywhere, forever (this ticket's own measured defect: 0 of 16,106 non-sludge
            // dressing renderers tagged on the live build). Tagging the whole subtree by each renderer's
            // own resolved position is exactly the same idiom MapRuntime.TagStatic already uses for
            // ordinary props/cover/sludge/ramps/grates built directly under the map root.
            TagWorldDressing();

            // MV-890: snapshot BEFORE the first ApplyAreaGate call ever runs — see _dressedHidden's own
            // doc for why a renderer already disabled at this exact point must never be touched again.
            _dressedHidden = new HashSet<Renderer>();
            if (_rendererZones != null)
            {
                foreach (Renderer r in _rendererZones.Keys)
                    if (r != null && !r.enabled) _dressedHidden.Add(r);
            }

            // MV-934: replaces MV-882's StaticBatchingUtility.Combine call that used to sit at the top
            // of this method — see CombineZoneGeometry's own doc for why that call never brought the
            // draw-call count down, and must run here (after TagDressingSludge and the _dressedHidden
            // snapshot above) rather than where the old call sat.
            CombineZoneGeometry();

            // MV-969: no generated world geometry has ever set shadowCastingMode — see
            // ApplyLowProfileShadowCasting's own doc. Runs after CombineZoneGeometry so the combined
            // meshes it just produced are swept too, not only whatever stayed individual.
            ApplyLowProfileShadowCasting();

            // MV-972: the live map's own gate, for anything spawning after this point (a robot placed
            // by AreaAccumulationDirector, a pickup dropped mid-run) to register with — see Active's own
            // doc for why a plain static back-pointer is enough here.
            Active = this;

            // The area the gate starts with — Max's own physical area at map-build time, read off
            // AreaAccumulationDirector rather than assumed, so this never has to hard-code "area1"
            // separately from Configure()'s own convention.
            _areaDirector = Object.FindFirstObjectByType<AreaAccumulationDirector>();
            int startArea = _areaDirector != null ? _areaDirector.PhysicalArea : 1;
            ApplyAreaGate($"area{startArea}", ResolveMaxPosition());

            // MV-978: every Replicator this map built already carries its own AreaIndex (stamped by
            // WorldRunner) — register each with the gate here so Update/LateUpdate stop running for one
            // sitting outside the active set, regardless of whether WorldRunner's own stamp happened
            // before or after this Start (Unity gives no ordering guarantee between two different
            // components' Start calls, only "every Awake before any Start" — see this class's own doc).
            if (_map != null)
            {
                Transform replicatorRoot = transform.parent != null ? transform.parent : transform;
                foreach (Replicator replicator in replicatorRoot.GetComponentsInChildren<Replicator>(true))
                    if (replicator.AreaIndex > 0)
                        RegisterGatedActor(replicator, $"area{replicator.AreaIndex}");
            }

            // MV-978: the renderer population census is a Development-build diagnostic readout only
            // (Mv503DiagnosticOverlay's "?" perf block) — walking ~30k renderers via GetComponentsInChildren
            // used to re-run on every ApplyAreaGate call (every zone change, and the throttled 4x/sec
            // dynamic-gate tick), a main-thread spike this ticket measured on every zone change. Recorded
            // once here, at world build; RefreshRendererCensusIfDevelopment (called only from the overlay's
            // own throttled, visibility-gated refresh, never from ApplyAreaGate) is the only other trigger.
            RecordRendererCensus();

            // Re-evaluate on area change only (AC4) — never per frame. This is the exact signal
            // Replicator.OnAreaEntered already consumes for the same reason (see the ticket).
            if (_areaDirector != null)
                _areaDirector.PlayerCrossedIntoArea += OnPlayerCrossedIntoArea;
        }

        /// <summary>MV-978: the renderer census's only live-refresh path outside world build — called by
        /// <see cref="MaxWorlds.Dev.Mv503DiagnosticOverlay"/> from its own 0.25s-throttled perf-line
        /// rebuild, itself only reached while the overlay is actually open. Guarded to Development
        /// builds/the Editor (never TestFlight's release config) on top of that, matching the ticket's
        /// own "only in Development builds or when the '?' overlay is open thereafter" rule — a stray
        /// call from anywhere else costs nothing worse than one redundant walk, but must never become a
        /// second path back into the per-frame hot loop.</summary>
        public void RefreshRendererCensusIfDevelopment()
        {
            if (!Application.isEditor && !Debug.isDebugBuild) return;
            RecordRendererCensus();
        }

        private void OnDestroy()
        {
            if (_areaDirector != null)
                _areaDirector.PlayerCrossedIntoArea -= OnPlayerCrossedIntoArea;
            if (Active == this) Active = null;
        }

        private void OnPlayerCrossedIntoArea(int area) => ApplyAreaGate($"area{area}", ResolveMaxPosition());

        /// <summary>MV-972: Max's own live position, lazily resolved and cached the same way
        /// <see cref="TickGateSelfHeal"/> already did inline — shared now so every
        /// <see cref="ApplyAreaGate"/> call site (not just the self-heal) can pass Max's real position
        /// for the 22 m neighbour-distance and chase-override rules. Null with no "Player"-tagged
        /// object in the scene (an EditMode test that never spawned one) — every caller of this treats
        /// that as "cannot judge distance", not as Max standing at the origin.</summary>
        private Vector3? ResolveMaxPosition()
        {
            if (_target == null)
            {
                var p = GameObject.FindGameObjectWithTag("Player");
                if (p == null) return null;
                _target = p.transform;
            }
            return _target.position;
        }

        /// <summary>MV-925: the gate's own self-heal. <see cref="AreaAccumulationDirector"/>'s tracker
        /// (and the <see cref="OnPlayerCrossedIntoArea"/> event it fires) only ever advances between
        /// zones an authored <see cref="MapLink"/> actually joins — right for the ambient-population
        /// tracker's own accumulation rules, wrong for this gate, which must never leave Max standing
        /// somewhere its own walls and deck went dark. A Blink over a wall, or <see cref="MapData.ZoneAt(float,float,float)"/>
        /// resolving to an overlay that carries no <see cref="MapLink"/> of its own (World 2's a15/a17,
        /// this ticket's own measured trigger), both leave the tracker refusing to move while Max's real
        /// position has already jumped — <see cref="AreaAccumulationDirector.Update"/> logs "blocked an
        /// area-tracker jump" and holds, and nothing before this fix ever re-checked the gate again.
        ///
        /// Deliberately independent of the tracker entirely: this asks only "is the zone under Max's own
        /// feet part of the active set <see cref="ApplyAreaGate"/> last computed" — regardless of why it
        /// might not be — and re-applies the gate to THAT zone the instant it isn't. Never touches
        /// <see cref="AreaAccumulationDirector"/> or any of its garrison/accumulation state.</summary>
        private void Update()
        {
            // MV-940: the gate self-heal's own per-frame cost — MV-925/937 shipped this check without
            // any FrameCost attribution at all, so whatever it cost (a ZoneAt scan every frame, plus a
            // full ApplyAreaGate rebuild on a miss) landed silently in "other". A ticket lead ("gate
            // self-heal on decks") named this exact system as a candidate before it had a bucket of its
            // own to prove or rule out.
            FrameCost.Begin(FrameCost.Bucket.Gate);
            try
            {
                TickGateSelfHeal();
                TickDynamicGate();
            }
            finally
            {
                FrameCost.End(FrameCost.Bucket.Gate);
            }
        }

        private void TickGateSelfHeal()
        {
            if (_map == null || _rendererZones == null) return;

            Vector3? maxPosition = ResolveMaxPosition();
            if (maxPosition == null) return;

            MapZone zone = _map.ZoneAt(maxPosition.Value.x, maxPosition.Value.y, maxPosition.Value.z);
            if (zone == null) return;
            if (_activeZoneIds != null && _activeZoneIds.Contains(zone.id)) return;

            ApplyAreaGate(zone.id, maxPosition);
        }

        /// <summary>MV-972: the ticket's own "evaluate on zone change and at most 4x/second, never per
        /// frame" rule for the 22 m neighbour-distance and chase-override checks — both depend on Max's
        /// exact position within his own current zone, which can change every frame even while he never
        /// crosses a zone boundary (walking up to a gate, or a robot chasing him across one), so
        /// <see cref="TickGateSelfHeal"/>'s own "only reapply on an actual zone change" guard alone is
        /// not enough to keep those two rules live. Throttled, not per-frame; re-runs the exact same
        /// <see cref="ApplyAreaGate"/> the self-heal and zone-change paths already use, over the reusable
        /// scratch buffers (no allocation per evaluation, per the ticket).</summary>
        private void TickDynamicGate()
        {
            if (string.IsNullOrEmpty(_currentGateZoneId)) return;
            if (Time.time < _nextDynamicGateTime) return;
            _nextDynamicGateTime = Time.time + DynamicGateIntervalSeconds;

            ApplyAreaGate(_currentGateZoneId, ResolveMaxPosition());
        }

        /// <summary>MV-887: enables every renderer this build tagged as belonging to
        /// <paramref name="currentZoneId"/> or to one of its gate-connected neighbours (read straight off
        /// <see cref="MapData.links"/> — the map's own zone/gate graph, not a separately invented
        /// adjacency source), disables every other tagged one. A renderer this build never tagged (the
        /// single map-spanning floor slab, and anything gameplay-owned — robots, replicators, factories,
        /// bosses, area gates, all explicitly out of scope per the ticket's own "renderers only, and not
        /// gameplay's renderers either" rule) is never touched here and keeps whatever state it already
        /// had.
        ///
        /// MV-890, fix 2: a renderer in <see cref="_dressedHidden"/> is skipped outright — see that
        /// field's own doc for why a dressed-away cover box must never come back.
        ///
        /// MV-890, fix 3: <paramref name="currentZoneId"/>'s own gate-linked neighbours are only half of
        /// what "active" means. A deck/hatch overlay (<see cref="MapZone.level"/> &gt; 0) shares its exact
        /// XZ footprint with the level-0 zone it roofs (<see cref="MapZone.ShareFootprint"/>, MV-697/
        /// MV-832) but is reached by a ramp, not a doorway — so it carries NO <see cref="MapLink"/> of its
        /// own to that floor zone, and the loop above alone never adds it to <c>active</c> no matter which
        /// floor zone is current. World 2's own data proves this is real, not hypothetical: "area17"
        /// (Junction Hall deck) links only sideways to area16/area18, never down to "area3" (Junction Hall
        /// floor) that it overlays — so a17's own renderers went dark for every player standing in a3
        /// looking up at them, exactly the reported "a17's upper floor is gone". Every zone sharing a
        /// footprint with an already-active one is folded in below, symmetrically (floor activates its
        /// deck and a deck, if ever current itself, keeps its own floor lit) — the same footprint test,
        /// not a second hand-authored adjacency list to drift out of sync with the first.
        ///
        /// MV-972: a gate-linked neighbour is now also range-gated — active only while
        /// <paramref name="maxPosition"/> sits within <see cref="NeighbourGateRangeMetres"/> of the
        /// doorway the link actually cuts (<see cref="MapGeometry.Doorway"/> — the same hole
        /// <see cref="MapGeometry.Walls"/> cuts the wall for, so this never invents a second notion of
        /// where a link's own gate stands). No position supplied (a caller with no way to judge
        /// distance — an EditMode test with no "Player"-tagged object, same reasoning
        /// <see cref="ResolveMaxPosition"/> already documents) or a link whose two zones don't spatially
        /// touch (should never happen past <see cref="MapValidation"/>) both fall back to the pre-MV-972
        /// behaviour of an unconditionally active neighbour, rather than guessing. Footprint-sharing
        /// (the loop below) is deliberately NOT range-gated the same way — a deck and the floor it
        /// roofs occupy the exact same XZ footprint, so there is no separate "gate" to stand near; it
        /// stays active whenever whatever it overlays is (see that loop's own history, MV-890 fix 3,
        /// above).
        ///
        /// MV-972 also drives every registered <see cref="IZoneGatedActor"/> (<see cref="_gatedActors"/>
        /// — currently every live robot) off this SAME active set, with one addition: an actor within
        /// <see cref="NeighbourGateRangeMetres"/> of Max himself is never hidden regardless of its own
        /// zone tag — the ticket's own "an object chasing Max across a boundary is never hidden" rule.
        /// A robot's zone tag is its HOME area (stamped once at spawn, MV-820), not live-updated as it
        /// walks, so without this a robot chasing Max out of its own home zone would wink out the moment
        /// that zone drops out of the active set — this override is what a live per-actor zone tracker
        /// would otherwise be needed for, at a fraction of the per-frame cost (see <see cref="IZoneGatedActor"/>'s
        /// own doc).</summary>
        public void ApplyAreaGate(string currentZoneId, Vector3? maxPosition = null)
        {
            if (_rendererZones == null || string.IsNullOrEmpty(currentZoneId)) return;

            ApplyAreaGateCallCount++;

            _activeScratch.Clear();
            _activeScratch.Add(currentZoneId);

            if (_map?.links != null)
            {
                foreach (MapLink link in _map.links)
                {
                    if (link == null) continue;
                    string neighbour = link.from == currentZoneId ? link.to
                                      : link.to == currentZoneId ? link.from
                                      : null;
                    if (neighbour == null) continue;

                    if (maxPosition.HasValue &&
                        MapGeometry.Doorway(_map, link, out bool runsAlongX, out float coord, out Span hole))
                    {
                        Vector2 doorMouth = runsAlongX ? new Vector2(hole.Mid, coord) : new Vector2(coord, hole.Mid);
                        float dx = maxPosition.Value.x - doorMouth.x;
                        float dz = maxPosition.Value.z - doorMouth.y;
                        if (dx * dx + dz * dz > NeighbourGateRangeSq) continue;
                    }

                    _activeScratch.Add(neighbour);
                }
            }

            if (_map?.zones != null)
            {
                _activeZonesScratch.Clear();
                foreach (MapZone z in _map.zones)
                    if (z != null && _activeScratch.Contains(z.id)) _activeZonesScratch.Add(z);

                foreach (MapZone z in _map.zones)
                {
                    if (z == null || _activeScratch.Contains(z.id)) continue;
                    foreach (MapZone match in _activeZonesScratch)
                    {
                        if (!MapZone.ShareFootprint(z, match)) continue;
                        _activeScratch.Add(z.id);
                        break;
                    }
                }
            }

            foreach (KeyValuePair<Renderer, List<string>> pair in _rendererZones)
            {
                Renderer r = pair.Key;
                if (r == null) continue;
                if (_dressedHidden != null && _dressedHidden.Contains(r)) continue;
                r.enabled = pair.Value.Exists(_activeScratch.Contains);
            }

            // MV-925 item 4 (superseded by MV-978): used to re-record the census on every call — see
            // RecordRendererCensus's own doc for why that walk moved off this hot path. Item 2's own
            // self-heal check (Update, above) still reads _activeZoneIds every frame — it needs this
            // call's own result, not whatever the last call computed. Reference-equal to _activeScratch
            // (MV-972: reused, not reallocated) — always fully repopulated above before either is read.
            //
            // MV-981: set BEFORE the actor loop below, not after. A stale puddle registration used to
            // throw out of that loop and abort the whole call before this line ever ran — freezing
            // _currentGateZoneId on the previous zone forever, which is what actually produced the
            // reported strobe (TickDynamicGate/TickGateSelfHeal re-fighting each other over a zone this
            // field never advanced past). Now this call's own zone/active-set result lands regardless of
            // what the actor loop below does to any one actor.
            _currentGateZoneId = currentZoneId;
            _activeZoneIds = _activeScratch;

            if (_gatedActors.Count > 0)
            {
                // MV-981: a destroyed actor (a CorrosionPuddle past its lifetime, unregistered on
                // OnDestroy — see UnregisterGatedActor) can still momentarily be in here if something
                // else destroys it directly rather than going through that path; Unity's fake-null
                // (MV-657's own reasoning) makes `actor == null` true for it despite the interface
                // reference not literally being null. Collected and dropped after the loop rather than
                // removed mid-enumeration, and each actor's own visibility call is wrapped so one
                // actor throwing (a defensive backstop, not the expected path any more) can never abort
                // every actor after it in enumeration order — which is exactly how MV-981's puddle bug
                // left ~95% of World 2's robots permanently invisible.
                List<IZoneGatedActor> deadActors = null;
                foreach (KeyValuePair<IZoneGatedActor, string> kv in _gatedActors)
                {
                    IZoneGatedActor actor = kv.Key;
                    if (actor is Object o && o == null)
                    {
                        (deadActors ??= new List<IZoneGatedActor>()).Add(actor);
                        continue;
                    }

                    try
                    {
                        bool visible = _activeScratch.Contains(kv.Value);
                        if (!visible && maxPosition.HasValue)
                        {
                            Vector3 ap = actor.ZoneGatePosition;
                            float dx = ap.x - maxPosition.Value.x;
                            float dz = ap.z - maxPosition.Value.z;
                            visible = dx * dx + dz * dz <= NeighbourGateRangeSq;
                        }
                        actor.SetZoneGateVisible(visible);
                    }
                    catch (System.Exception ex)
                    {
                        Debug.LogException(ex);
                        (deadActors ??= new List<IZoneGatedActor>()).Add(actor);
                    }
                }

                if (deadActors != null)
                    foreach (IZoneGatedActor dead in deadActors)
                        _gatedActors.Remove(dead);
            }
        }

        /// <summary>MV-932: generalises the area-gate registration that used to run for World 2's
        /// "Stormdrain Dressing" alone (MV-887/904/925) across every world's own dressing — World 3's
        /// hull circuit spine and cover props, and World 1's kit props / home shed / entry door — so
        /// dressing that never used to be gated (World 3: always-on since it's built under the same
        /// area root as everything else; World 1: not even counted, since it builds on its own
        /// scene-root GameObject entirely outside <c>areaRoot</c>) is now disabled outside Max's own
        /// zone and its linked neighbours exactly like World 2's already was. A whole-world piece (the
        /// ocean backdrop, the neighbourhood beyond the fence) is deliberately left untouched here —
        /// it is not per-area, so it stays always-on, same as before this ticket.</summary>
        private void TagWorldDressing()
        {
            if (_map == null || _rendererZones == null) return;

            Transform areaRoot = transform.parent != null ? transform.parent : transform;

            TagStormdrainDressing(areaRoot);
            TagReefDressing(areaRoot);
            TagBackyardDressing();
        }

        // MV-904: walks the WHOLE "Stormdrain Dressing" host, not just its "Sludge" child — see this
        // method's own call site (above) for why the narrower Sludge-only walk left every other dressing
        // renderer permanently enabled regardless of the area gate.
        //
        // MV-925 (lower-severity item 3): a wall panel run (StormdrainDressing.DressWallPanels' own
        // "Wall Panels" host, one "Wall Run" per StructuralWall it replaces) sits exactly ON a shared
        // boundary the same way the wall box itself does — a single-point probe can resolve it to only
        // ONE of the two zones it actually borders (MapData.ZoneAt is inclusive at both ends of a shared
        // edge), going permanently dark on the side that single point didn't land on. Every renderer
        // under a given "Wall Run" is tagged with the SAME two-sided zone ids TagWallZones already
        // resolves for the StructuralWall it replaces, not its own individual position.
        //
        // MV-932: unchanged from before this ticket — kept as its own method, rather than folded into a
        // single loop over a list of host names, precisely so the "Wall Panels" two-sided handling stays
        // scoped to the one host that actually has that hierarchy and nothing about World 2's own result
        // moves.
        private void TagStormdrainDressing(Transform areaRoot)
        {
            Transform dressing = areaRoot.Find("Stormdrain Dressing");
            if (dressing == null) return;

            Transform wallPanels = dressing.Find("Wall Panels");
            List<WallSegment> wallSegments = wallPanels != null ? MapGeometry.Walls(_map) : null;

            foreach (Renderer r in dressing.GetComponentsInChildren<Renderer>(true))
            {
                List<string> ids = wallPanels != null && r.transform.IsChildOf(wallPanels)
                    ? WallPanelZoneIds(r.transform, wallPanels, wallSegments)
                    : null;

                if (ids != null) AddRendererZones(r, ids);
                else TagRendererSimple(r);
            }
        }

        /// <summary>MV-932, change item 2: World 3's own per-wall dressing — <see cref="ReefKit.BuildCircuitSpine"/>'s
        /// "Circuit Spine" strips one per <see cref="StructuralWall"/>, sitting exactly at that wall's own
        /// position — and "Reef Props" (<see cref="MaxWorlds.Arena.ReefDressing"/>'s coolant turrets, one
        /// per Machinery cover piece). Both are siblings of this map's own root (the same "built under
        /// <c>host</c>, right after <c>MapRuntime.Build</c> returns, in the same <c>Awake</c>" idiom World
        /// 2's Stormdrain host already uses), so the same <c>areaRoot.Find</c> lookup applies unchanged.
        /// <see cref="ReefKit.DressHull"/> itself re-skins renderers <c>MapRuntime.Build</c> already
        /// tagged (the floor and the walls), so there is nothing new to tag for the hull.
        /// The "Ocean Backdrop" (the four parallax layers, MV-713) is deliberately never looked up here —
        /// it is a whole-world skyline, not per-area, and stays always-on exactly as before.
        ///
        /// A circuit strip sits exactly ON its wall's own centreline the same way a Wall Panel run does,
        /// so it gets the SAME two-sided zone probe (<see cref="NearestWallZoneIds"/>) rather than the
        /// plain single-point one — a strip built for a wall that borders two rooms must stay lit from
        /// both, not go dark on whichever side <see cref="MapData.ZoneAt(float,float,float)"/>'s
        /// single-point test didn't land on.</summary>
        private void TagReefDressing(Transform areaRoot)
        {
            Transform circuitSpine = areaRoot.Find("Circuit Spine");
            // MV-1054: "Observation Glass" is the frame/top-strip/mullion overlay ReefKit builds on
            // top of each outer-edge wall — new geometry sitting exactly at that wall's own position,
            // same situation Circuit Spine already solved, so it needs the same two-sided wall-zone
            // probe or it stays permanently enabled while the wall it overlays is gated off.
            Transform observationGlass = areaRoot.Find("Observation Glass");
            if (circuitSpine != null || observationGlass != null)
            {
                List<WallSegment> wallSegments = MapGeometry.Walls(_map);

                if (circuitSpine != null)
                    foreach (Renderer r in circuitSpine.GetComponentsInChildren<Renderer>(true))
                    {
                        List<string> ids = NearestWallZoneIds(r.transform.position, wallSegments);
                        if (ids != null) AddRendererZones(r, ids);
                        else TagRendererSimple(r);
                    }

                if (observationGlass != null)
                    foreach (Renderer r in observationGlass.GetComponentsInChildren<Renderer>(true))
                    {
                        List<string> ids = NearestWallZoneIds(r.transform.position, wallSegments);
                        if (ids != null) AddRendererZones(r, ids);
                        else TagRendererSimple(r);
                    }
            }

            Transform reefProps = areaRoot.Find("Reef Props");
            if (reefProps != null)
                foreach (Renderer r in reefProps.GetComponentsInChildren<Renderer>(true))
                    TagRendererSimple(r);

            TagCrateCornerCaps();
        }

        /// <summary>MV-1052: a crate's own four "CrateCap" corner accents (<see cref="ReefKit.ApplyCrateSkin"/>,
        /// MV-1019) are built under its body by <see cref="ReefDressing.DressCover"/>, called from
        /// <c>BackyardPath.Awake</c> AFTER <see cref="MapRuntime.Build"/>'s own <c>TagStatic</c> walk has
        /// already tagged that body — so the caps never joined <see cref="_rendererZones"/> and sat
        /// permanently enabled, orphaned from the gate that correctly hides their own parent crate body
        /// the instant its zone goes inactive. With the body gone dark and the caps left lit, all that
        /// was left drawing was four thin orange slivers where a full crate should be — Lee's own "one
        /// slab ... part-drawn" (MV-1052).
        ///
        /// MV-1302: walks a SNAPSHOT of every renderer already in <see cref="_rendererZones"/>, not
        /// just <see cref="_statics"/> — a destructible crate's own body (<c>hp &gt; 0</c>,
        /// <see cref="BuildProps"/>'s MV-1298 branch) is deliberately never added to <see cref="_statics"/>
        /// (it must keep its own un-combined renderer for <see cref="MaxWorlds.Factories.DestructibleCover"/>'s
        /// crack/break stages) but IS still <c>TagStatic</c>'d into <see cref="_rendererZones"/>, so the
        /// old <see cref="_statics"/>-only walk never found its "Corner Caps" child either — the same
        /// orphaned-cap defect MV-1052 fixed, reintroduced the moment MV-1302 made the first Reef crate
        /// (dressing <c>reef_crate</c>, which carries corner caps) destructible. A snapshot, not the live
        /// dictionary, because <see cref="AddRendererZones"/> below adds the cap renderers themselves as
        /// NEW keys to <see cref="_rendererZones"/> — mutating it while enumerating it directly would
        /// throw. Every cap is tagged with the SAME zone ids its own parent body already carries, so it
        /// tracks the gate exactly as that body does without needing its own probe.</summary>
        private void TagCrateCornerCaps()
        {
            if (_rendererZones == null) return;

            foreach (Renderer body in new List<Renderer>(_rendererZones.Keys))
            {
                if (body == null) continue;
                Transform caps = body.transform.Find("Corner Caps");
                if (caps == null) continue;

                if (!_rendererZones.TryGetValue(body, out List<string> zones)) continue;

                foreach (Renderer cap in caps.GetComponentsInChildren<Renderer>(true))
                    AddRendererZones(cap, zones);
            }
        }

        /// <summary>MV-932, change item 3: World 1's dressing builds on its own scene-root GameObject —
        /// <see cref="MaxWorlds.Arena.BackyardDressing"/>, <see cref="MaxWorlds.Arena.BackyardBackdrop"/>,
        /// <see cref="MaxWorlds.Arena.BackyardHomeShed"/> and <see cref="MaxWorlds.Arena.BackyardEntryDoor"/>
        /// each self-install via <c>[RuntimeInitializeOnLoadMethod(AfterSceneLoad)]</c> rather than being
        /// parented under this map's own <c>host</c> transform the way World 2/3's dressing is — so
        /// <c>areaRoot.Find</c> finds none of them, and each is found by type instead (the scene carries
        /// at most one of each, same "install once" guarantee its own <c>Install</c> already enforces).
        /// <c>AfterSceneLoad</c> fires after every <c>Awake</c> this frame (including
        /// <see cref="BackyardPath"/>'s, which these depend on) but before any <c>Start</c> — the same
        /// "already built by the time this class's own Start runs" guarantee World 2/3's dressing relies
        /// on, just via a different Unity callback.
        ///
        /// Only the per-area dressing is tagged: <c>BackyardDressing</c>'s "Kit Props" (the fence line,
        /// trees, planters and cover dressing — <see cref="MaxWorlds.Arena.BackyardDressing.DressCover"/>'s
        /// own footprint is a single <see cref="MaxWorlds.Arena.CoverPiece"/>, which sits in exactly one
        /// zone), and the home shed / entry door (built flush against the entry area's own boundary
        /// wall). <c>BackyardDressing</c>'s own "Yard Surround" and <c>BackyardBackdrop</c>'s
        /// "Neighbourhood" are never tagged — both wrap the WHOLE map (the ticket's own "far backdrop/
        /// neighbourhood stays always-on") — but every root found here is still recorded in
        /// <see cref="_externalDressingRoots"/> so <see cref="RecordRendererCensus"/> can count them
        /// (change item 4), gated or not.</summary>
        private void TagBackyardDressing()
        {
            var backyardDressing = Object.FindFirstObjectByType<MaxWorlds.Arena.BackyardDressing>();
            if (backyardDressing != null)
            {
                _externalDressingRoots.Add(backyardDressing.transform);
                Transform kitProps = backyardDressing.transform.Find("Kit Props");
                if (kitProps != null)
                    foreach (Renderer r in kitProps.GetComponentsInChildren<Renderer>(true))
                        TagRendererSimple(r);
            }

            var backyardBackdrop = Object.FindFirstObjectByType<MaxWorlds.Arena.BackyardBackdrop>();
            if (backyardBackdrop != null) _externalDressingRoots.Add(backyardBackdrop.transform);

            var homeShed = Object.FindFirstObjectByType<MaxWorlds.Arena.BackyardHomeShed>();
            if (homeShed != null)
            {
                _externalDressingRoots.Add(homeShed.transform);
                Transform maxsShed = homeShed.transform.Find("MaxsShed");
                if (maxsShed != null)
                    foreach (Renderer r in maxsShed.GetComponentsInChildren<Renderer>(true))
                        TagRendererSimple(r);
            }

            var entryDoor = Object.FindFirstObjectByType<MaxWorlds.Arena.BackyardEntryDoor>();
            if (entryDoor != null)
            {
                _externalDressingRoots.Add(entryDoor.transform);
                Transform door = entryDoor.transform.Find("EntryDoor");
                if (door != null)
                    foreach (Renderer r in door.GetComponentsInChildren<Renderer>(true))
                        TagRendererSimple(r);
            }
        }

        /// <summary>MV-932: the plain single-point probe + nearest-floor-zone fallback World 2's own
        /// dressing tagging already used, extracted so every world's dressing can share it rather than
        /// each re-implementing the same two lines.</summary>
        private void TagRendererSimple(Renderer r)
        {
            Vector3 p = r.transform.position;
            MapZone zone = _map.ZoneAt(p.x, p.y, p.z) ?? MapRuntime.NearestFloorZone(_map, p.x, p.z);
            if (zone == null) return;
            AddRendererZones(r, new List<string>(1) { zone.id });
        }

        /// <summary>Merges <paramref name="ids"/> into whatever zone ids <paramref name="r"/> already
        /// carries in <see cref="_rendererZones"/> — the same de-duplicating merge every tagging path
        /// here needs, extracted once (MV-932) rather than repeated per caller.</summary>
        private void AddRendererZones(Renderer r, List<string> ids)
        {
            if (ids == null) return;
            if (!_rendererZones.TryGetValue(r, out List<string> zones))
                _rendererZones[r] = zones = new List<string>(ids.Count);
            foreach (string id in ids)
                if (!zones.Contains(id)) zones.Add(id);
        }

        /// <summary>MV-934: replaces MV-882's <see cref="StaticBatchingUtility"/>.Combine call, which
        /// reduced per-object CPU setup but never reduced the actual draw-call/set-pass count — Unity's
        /// static batching still submits one draw call per original renderer, it only shares one big
        /// vertex/index buffer between them. Measured live at World 2 a10: 10,487 enabled renderers,
        /// 5,968 set-pass calls, despite MV-882 already static-batching every wall/cover/prop. This
        /// folds every combinable renderer's mesh into ONE real <see cref="Mesh.CombineMeshes"/> result
        /// per (zone id, material) — the exact granularity <see cref="ApplyAreaGate"/> already gates by
        /// — so the gate keeps switching whole zones on and off, just as one draw call each instead of
        /// hundreds. A renderer tagged with more than one zone id (a boundary wall/panel) is baked into
        /// EACH of those zones' own combined meshes — a little duplicated geometry, never a shared one
        /// that the gate could only half-hide.
        ///
        /// Three combinable groups, chosen to match exactly what MV882StaticBatchingTests already proves
        /// never moves or repaints:
        ///  * <see cref="_statics"/> — MapRuntime's own walls/cover/props/deck edge-and-post dressing
        ///    (the deck SLAB itself is never in this list; <see cref="DeckVisibility"/> repaints it).
        ///  * Sludge — <see cref="MapRuntime.BuildSludge"/>'s own flat tile, found by its
        ///    <see cref="SludgeFlow"/> component, which this method moves onto the combined mesh (one
        ///    per zone/tone group) so the scroll keeps working there instead of on the now-disabled
        ///    originals.
        ///  * The "Stormdrain Dressing" subtree <see cref="TagDressingSludge"/> just tagged — kerbs,
        ///    pipe banks, soffits, panel joints/bays/stains, hazard-bulkhead structure: MV-904's own
        ///    measured 16,106-renderer figure that MV-887 never even gated, let alone batched. MV-938's
        ///    sludge flow dressing (bands/chevrons/foam) lives here too now — it is already ONE renderer
        ///    per tile with its own per-tile material (see <c>StormdrainKit.BuildSludgeFlowSurface</c>),
        ///    so it passes through this bucketing like anything else; a unique material just means it
        ///    ends up as its own one-renderer "combined" bucket, which costs nothing extra.
        ///
        /// What never goes in a bucket, on purpose:
        ///  * Anything in <see cref="_dressedHidden"/> — combining a dressed-away cover box's geometry
        ///    back in would draw it again the moment its zone gates on, reopening the exact MV-890
        ///    regression ("pipes encased in grey blocks") that field exists to prevent.
        ///  * Anything under a <see cref="GrateShudder"/> or a <see cref="LightFittingPulse"/> (the
        ///    hazard-lamp and LED-cell blink) — see <see cref="HasAnimatedAncestor"/>. Folding a moving
        ///    piece into a static combined mesh would freeze it mid-animation, which is a visible change
        ///    this ticket's AC explicitly forbids. MV-938 removed the sludge bands/chevrons/foam's own
        ///    entry here along with <c>SludgeFlowRig</c> itself — that fill is a static shader-animated
        ///    mesh now, not a per-frame Transform move, so it has nothing left to exclude for.
        ///  * A renderer with zero or more than one material — <see cref="Mesh.CombineMeshes"/> with
        ///    <c>mergeSubMeshes: true</c> needs exactly one, and nothing this map builds is authored
        ///    with more, so this is a defensive skip, not an expected path.
        ///
        /// Colliders are never touched: the original GameObject (and whatever collider it carries) stays
        /// exactly where it was — only its <see cref="Renderer"/> is switched off (AC3) and its zone tag
        /// moved onto the new combined renderer, which carries no collider of its own.</summary>
        private void CombineZoneGeometry()
        {
            if (_rendererZones == null || _rendererZones.Count == 0) return;

            var staticsSet = _statics != null ? new HashSet<GameObject>(_statics) : new HashSet<GameObject>();

            Transform areaRoot = transform.parent != null ? transform.parent : transform;
            Transform dressing = areaRoot.Find("Stormdrain Dressing");
            var dressingSet = dressing != null
                ? new HashSet<Renderer>(dressing.GetComponentsInChildren<Renderer>(true))
                : null;

            // (zone id, material) -> every renderer whose mesh belongs in that one combined result.
            var buckets = new Dictionary<(string zoneId, Material material), List<Renderer>>();

            foreach (KeyValuePair<Renderer, List<string>> pair in _rendererZones)
            {
                Renderer r = pair.Key;
                if (r == null || (_dressedHidden != null && _dressedHidden.Contains(r))) continue;

                bool combinable = staticsSet.Contains(r.gameObject)
                    || r.GetComponent<SludgeFlow>() != null
                    || (dressingSet != null && dressingSet.Contains(r));
                if (!combinable || HasAnimatedAncestor(r)) continue;

                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                Material[] mats = r.sharedMaterials;
                if (mats.Length != 1 || mats[0] == null) continue;

                foreach (string zoneId in pair.Value)
                {
                    var key = (zoneId, mats[0]);
                    if (!buckets.TryGetValue(key, out List<Renderer> list))
                        buckets[key] = list = new List<Renderer>(8);
                    list.Add(r);
                }
            }
            if (buckets.Count == 0) return;

            var combinedAway = new HashSet<Renderer>();
            int index = 0;

            foreach (KeyValuePair<(string zoneId, Material material), List<Renderer>> entry in buckets)
            {
                List<Renderer> pieces = entry.Value;
                var combine = new CombineInstance[pieces.Count];
                bool isSludge = false;
                Vector2 sludgeScrollSpeed = default;

                for (int i = 0; i < pieces.Count; i++)
                {
                    Renderer piece = pieces[i];
                    combine[i].mesh = piece.GetComponent<MeshFilter>().sharedMesh;
                    combine[i].transform = transform.worldToLocalMatrix * piece.transform.localToWorldMatrix;

                    if (piece.TryGetComponent(out SludgeFlow flow))
                    {
                        isSludge = true;
                        sludgeScrollSpeed = flow.ScrollSpeed;
                    }
                    combinedAway.Add(piece);
                }

                // MV-934, watch the 65k vertex limit: 32-bit indices rather than splitting the mesh.
                var combined = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                combined.CombineMeshes(combine, mergeSubMeshes: true, useMatrices: true);

                var go = new GameObject($"Combined {entry.Key.zoneId} {index++}");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = combined;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = entry.Key.material;
                // MV-939: the pieces folded into this mesh already carried the tint they were bucketed
                // by — WorldMaterials.Apply / RuntimeSurfaceDirector.Sweep must leave it alone the same
                // way they leave any other KeepsOwnMaterial renderer alone, or this repaints grey.
                go.AddComponent<KeepsOwnMaterial>();
                if (isSludge) go.AddComponent<SludgeFlow>().Configure(mr, entry.Key.material, sludgeScrollSpeed);

                _rendererZones[mr] = new List<string>(1) { entry.Key.zoneId };
            }

            foreach (Renderer r in combinedAway)
            {
                r.enabled = false;
                _rendererZones.Remove(r);
            }
        }

        /// <summary>MV-969 (root-cause review 2026-09-26): no generated world geometry — StormdrainKit,
        /// StormdrainDressing, StormdrainLightKit, this class's own combined meshes — has ever set
        /// <see cref="Renderer.shadowCastingMode"/>, so floor stains, panel joints, kerbs, pools and
        /// decals all render into both 2048 shadow cascades while the phone camera sits ~14.6 m from
        /// Max. A HEIGHT test, not a per-kind allowlist: a piece low enough to be a decal or a floor
        /// dressing (own resolved world-space bounds no taller than
        /// <see cref="LowProfileShadowHeight"/>) casts a shadow nobody can see and gains nothing from
        /// switching it off; a wall, cover, a deck, a pipe, a shed, a Replicator or a boss is tall
        /// enough that this test always leaves it exactly as Unity defaults it (On). This is also
        /// exactly the test this ticket's own AC1 asserts against, so the rule and the proof are the
        /// same test. Runs once, after <see cref="CombineZoneGeometry"/>, over <paramref name="areaRoot"/>
        /// (this map's own root, walked up to its parent) — not just this GameObject's own children,
        /// because StormdrainDressing's "Stormdrain Dressing" host is a SIBLING of the map root, not
        /// nested under it (see <see cref="CombineZoneGeometry"/>'s own <c>areaRoot</c> walk and
        /// <see cref="TagStormdrainDressing"/>'s doc for the same fact). Sweeping only this map's own
        /// children left every one of StormdrainDressing's kerbs/pipes/panel joints/pools/decals — the
        /// ticket's own named geometry — casting shadows unchanged. Robot parts are untouched (already
        /// Off, set unconditionally by <see cref="MaxWorlds.VFX.CharacterPart.Add"/> regardless of
        /// height) and never appear here anyway until
        /// <see cref="MaxWorlds.Enemies.AreaAccumulationDirector"/> spawns them, well after this runs.</summary>
        private const float LowProfileShadowHeight = 0.3f;

        private void ApplyLowProfileShadowCasting()
        {
            Transform areaRoot = transform.parent != null ? transform.parent : transform;
            foreach (Renderer r in areaRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                if (r.bounds.size.y <= LowProfileShadowHeight)
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        /// <summary>MV-934: true if <paramref name="r"/> sits under (or on) a GameObject that some
        /// per-frame system moves, resizes or repaints on its own — see <see cref="CombineZoneGeometry"/>'s
        /// own doc for why a piece like this must never be folded into a static combined mesh.</summary>
        private static bool HasAnimatedAncestor(Renderer r) =>
            r.GetComponentInParent<GrateShudder>() != null ||
            r.GetComponentInParent<LightFittingPulse>() != null ||
            // MV-938: not "animated" any more (the sludge flow mesh scrolls entirely in-shader, no
            // per-frame Transform move) but still combine-exempt for its own reason — see
            // SludgeFlowSurfaceMarker's own doc.
            r.GetComponentInParent<SludgeFlowSurfaceMarker>() != null;

        /// <summary>MV-925: the two-sided zone ids for the <see cref="WallSegment"/> that
        /// <paramref name="rendererTransform"/>'s own "Wall Run" ancestor was built for — found by nearest
        /// centre match against <see cref="MapGeometry.Walls"/> (a pure function of the map, so it
        /// reproduces the exact same segments <c>MapRuntime.Build</c>'s own wall loop already built;
        /// <c>StormdrainKit.BuildWallPanels</c> plants each "Wall Run" at that segment's own
        /// <see cref="WallSegment.Center"/> with no transform in between). Null (falls back to the
        /// ordinary single-point probe) if <paramref name="rendererTransform"/> isn't under a "Wall Run"
        /// or no segment matches — should never happen for a real build, but never worth an exception if
        /// a future change to the dressing kit's own hierarchy ever breaks the assumption.</summary>
        private List<string> WallPanelZoneIds(Transform rendererTransform, Transform wallPanels, List<WallSegment> wallSegments)
        {
            if (wallSegments == null) return null;

            Transform run = rendererTransform;
            while (run != null && run.parent != wallPanels) run = run.parent;
            if (run == null) return null;

            return NearestWallZoneIds(run.position, wallSegments);
        }

        /// <summary>MV-932: <see cref="WallPanelZoneIds"/>'s own nearest-centre match against
        /// <see cref="MapGeometry.Walls"/>, extracted so <see cref="TagReefDressing"/>'s circuit-spine
        /// strips (which sit directly at a wall's own position, one per wall, with no "Wall Run" ancestor
        /// to walk up to first) can use the exact same two-sided probe World 2's wall-panel dressing
        /// uses, rather than a re-derived copy.</summary>
        private List<string> NearestWallZoneIds(Vector3 worldPos, List<WallSegment> wallSegments)
        {
            if (wallSegments == null || wallSegments.Count == 0) return null;

            WallSegment best = wallSegments[0];
            float bestDistSqr = float.MaxValue;
            foreach (WallSegment seg in wallSegments)
            {
                float distSqr = (seg.Center - worldPos).sqrMagnitude;
                if (distSqr < bestDistSqr) { bestDistSqr = distSqr; best = seg; }
            }

            List<string> ids = MapRuntime.ResolveWallZoneIds(_map, best);
            return ids.Count > 0 ? ids : null;
        }

        /// <summary>MV-886 item 2: a census of this area's own Renderer population, taken at the same
        /// "everything this area starts with already exists" point the static-batch combine above relies
        /// on (see class comment), and handed to <see cref="FrameCost"/> to cache and display — never
        /// recomputed per frame (AC3). MV-925: re-run on every <see cref="ApplyAreaGate"/> call (not just
        /// once, as originally built), so the readout's own "enabled" figure and gate zone id can never go
        /// stale the way the fixed-at-Start reading used to whenever the gate re-applied later. Walks up
        /// to this map's own parent (the transform
        /// <see cref="BackyardPath"/>/each world's own area script builds both the map and, for World 2,
        /// <c>StormdrainDressing</c>'s "Stormdrain Dressing" root under) rather than just this GameObject's
        /// own children, because dressing is a SIBLING of the map root, not nested under it — MapRuntime.
        /// Build and StormdrainDressing.Dress are both called with the same parent transform.
        ///
        /// Robots are not built here at all (they spawn later, from a factory/Replicator's own timer), so
        /// the robots bucket below genuinely read 0 the one time this ever ran (right after <c>Build</c>,
        /// before any robot existed) — before MV-925 made this a repeating call. Called again on a later
        /// gate change, it counts whatever is actually alive under <c>areaRoot</c> at that moment, same as
        /// every other bucket here — an honest live reading, not a second, competing source of truth for
        /// population (that stays <c>PopulationReadout</c>'s own job, its own line).
        ///
        /// MV-932, change item 4: World 1's dressing builds on its OWN scene-root GameObject, not as a
        /// sibling of <c>areaRoot</c> the way World 2/3's dressing is — walking <c>areaRoot</c> alone
        /// would keep reading 0 for it forever, the same "never counted" defect the ticket's own context
        /// names. <see cref="_externalDressingRoots"/> (populated once, in <see cref="TagBackyardDressing"/>)
        /// is walked alongside <c>areaRoot</c> below so every world's dressing is counted, not just the
        /// ones that happen to already sit under this map's own parent.</summary>
        private void RecordRendererCensus()
        {
            RendererCensusRunCount++;
            Transform areaRoot = transform.parent != null ? transform.parent : transform;

            Transform sludgeHost = null;
            Transform dressing = areaRoot.Find("Stormdrain Dressing");
            if (dressing != null) sludgeHost = dressing.Find("Sludge");

            int mapGeometry = 0, replicators = 0, robots = 0, sludge = 0, opaque = 0, transparent = 0, enabledCount = 0;

            // MV-887: counts every renderer regardless of Renderer.enabled now (the area gate disables
            // most of them outside the current area+neighbours) — the census's own job is to report the
            // WORLD's total population (AC3), with enabledCount reporting the gate's live effect on top,
            // not to silently shrink to "whatever happens to be on right now" the way the pre-gate skip
            // here used to (harmless before this ticket, since nothing but two invisible blockers ever
            // disabled a renderer).
            foreach (Renderer r in CensusRenderers(areaRoot))
            {
                bool isSludge = sludgeHost != null && r.transform.IsChildOf(sludgeHost);
                bool isRobot = !isSludge && r.GetComponentInParent<RobotEnemy>() != null;
                bool isReplicator = !isSludge && !isRobot &&
                    (r.GetComponentInParent<Replicator>() != null ||
                     r.GetComponentInParent<MowerHutch>() != null ||
                     r.GetComponentInParent<BigBermudaBoss>() != null);

                if (isSludge) sludge++;
                else if (isRobot) robots++;
                else if (isReplicator) replicators++;
                else mapGeometry++;

                if (r.enabled) enabledCount++;

                Material mat = r.sharedMaterial;
                if (mat != null && mat.renderQueue >= (int)UnityEngine.Rendering.RenderQueue.Transparent) transparent++;
                else opaque++;
            }

            FrameCost.RecordAreaRendererCensus(mapGeometry, replicators, robots, sludge, opaque, transparent, enabledCount, _currentGateZoneId);
        }

        /// <summary>MV-932: every renderer <see cref="RecordRendererCensus"/> should count — everything
        /// under <paramref name="areaRoot"/> (World 2/3's dressing already lives there) plus every root
        /// <see cref="TagBackyardDressing"/> found off-tree for World 1. Extracted rather than inlined so
        /// the "count everything, gated or not" contract has one place to read, not two loops that could
        /// drift apart.</summary>
        private IEnumerable<Renderer> CensusRenderers(Transform areaRoot)
        {
            foreach (Renderer r in areaRoot.GetComponentsInChildren<Renderer>(false))
                yield return r;

            foreach (Transform root in _externalDressingRoots)
            {
                if (root == null) continue;
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
                    yield return r;
            }
        }
    }

    /// <summary>
    /// Builds a playable arena out of a <see cref="MapData"/> (YT-89): the floor, the walls, the cover
    /// and props — and then puts the actors where the map says they go, and wires them to each other
    /// the way the map says they connect.
    ///
    /// That second half is the point. The level's shape used to live in the scene YAML and the actors
    /// standing in it were placed separately by hand, so the two drifted apart and an editor scaffold
    /// existed for the sole purpose of shoving them back into agreement every time a number moved
    /// (Stage68). Now the map is the only thing that says where the factories stand, where the gate is,
    /// and which factories open it — so there is nothing left to keep in sync.
    ///
    /// Two kinds of actor, and the difference is exactly the one the level cares about:
    ///
    ///   * The ONE-OF actors — Max, the gate — are ADOPTED. The scene owns one of each and the map
    ///     moves and wires it.
    ///
    ///   * FACTORIES ARE BUILT (YT-92), and so is the BOSS (MV-561). A level can have as many of
    ///     either as it likes, so there is nothing for the scene to own one of, and the hand-placed
    ///     hutch (and boss) it used to own stand down. This is not just plumbing for a second factory:
    ///     the scene's copy of the hutch had been quietly carrying a body colour from three tickets
    ///     ago, overriding the code's, which is precisely the failure mode the code-driven-scenes rule
    ///     exists to stop. Built factories (and bosses) cannot disagree with each other or with the
    ///     code, because there is only one recipe each.
    ///
    /// Only shapes are set here. The stylised look is applied automatically by the rendering layer
    /// (flat → ground, tall → wall, short → prop), so nothing here touches a material — and so nothing
    /// here can ship magenta.
    /// </summary>
    public static class MapRuntime
    {
        public static MapBuild Build(MapData map, Transform parent)
        {
            var built = new MapBuild();
            if (map == null) return built;

            RetireLegacyGround();

            // Before anything registers: the scene's hand-placed hutch stands down, and the census
            // forgets whatever it may already have counted (its Awake may or may not have run — the
            // order of two Awakes in one scene load is nobody's to promise).
            RetireSceneFactories();
            FactoryCensus.Reset();

            // MV-1294: same reasoning as FactoryCensus.Reset() above, one level up — a level loaded a
            // second time (the game, or a test run) must count its own pylons, not the previous level's
            // (or the previous test's) ghosts. ResetRegistry, not Reset — see that method's own doc
            // comment for why a MonoBehaviour can't name a static method "Reset".
            Pylon.ResetRegistry();

            // MV-1296: same reasoning as Pylon.ResetRegistry() above, one ticket later — a level loaded
            // a second time must count its own canisters, not the previous level's (or the previous
            // test's) ghosts.
            Canister.ResetRegistry();

            // MV-1305: same reasoning again, one ticket later — a level loaded a second time must
            // reset its own airlock panels (no Blowing/Recharging state, no stale pull on a mover)
            // rather than carrying the previous level's (or the previous test's) forward.
            AirlockPanel.ResetRegistry();

            // MV-1318: same reasoning again — a level loaded a second time must count its own challenge
            // pads, not the previous level's (or the previous test's) ghosts.
            ChallengePad.ResetRegistry();

            // MV-1319: same reasoning again — a level loaded a second time must count its own repair
            // bays, not the previous level's (or the previous test's) ghosts.
            RepairBay.ResetRegistry();

            // MV-1298: same reasoning again — a level loaded a second time must count its own
            // destructible cover pieces, not the previous level's (or the previous test's) ghosts.
            DestructibleCover.ResetRegistry();

            // MV-1501: robot-proof / low-prop collider sets belong to ONE built level.
            RobotProofCover.Reset();

            // MV-1320: same reasoning again — a level loaded a second time must count its own secret
            // caches, not the previous level's (or the previous test's) ghosts.
            SecretCensus.Reset();
            int secretTotal = 0;
            foreach (MapEntity e in map.entities)
                if (e != null && e.secret) secretTotal++;
            SecretCensus.SeedTotal(secretTotal);

            // MV-1448: and again for Rocket Crates - a level built a second time starts with none collected
            // (a checkpoint restore re-applies its own collected set after the build).
            RocketCrateCensus.Reset();
            ShedDeviceTethers.Reset();   // MV-1532: same reasoning - tethers belong to ONE built level

            // MV-1321: same reasoning again — a level loaded a second time must count its own vaults,
            // not the previous level's (or the previous test's) ghosts.
            Vault.ResetRegistry();
            PartsCache.ResetRegistry();   // MV-1478

            // MV-829: a fresh level starts with no area-entered history — see AreaVisitCensus's own
            // doc comment for why "the last level's (or the last test's) areas" can never be trusted.
            AreaVisitCensus.Reset();

            // MV-561: the scene's hand-placed Big Bermuda (Stage27BossScaffold) stands down the same
            // way the hutch does above — the map builds its own boss(es) now, so a scene copy is not a
            // spare, it is an extra boss standing in the wrong place with no area of its own.
            RetireSceneBosses();

            // MV-542: same reasoning, one level up — a level loaded a second time must count its own
            // bosses, not the previous level's (or the previous test's) ghosts.
            BossCensus.Reset();

            // A new level is a new Invasion Level clock (YT-181) — a run's escalation must not carry
            // over from whatever the last level (or the last test) left it at.
            DifficultyDirector.Reset();

            // Pump-housing count a world's dressing pass builds (MV-794) — a world with no drain
            // dressing at all (World 1, World 3) must read 0, not the last World 2 level's count.
            // StormdrainDressing.Dress (called later, from this world's own dressing sweep) overwrites
            // this for real when there is a drain to dress.
            StormdrainDressing.Reset();

            // Same reasoning for the Blinker squad jump's cooldown (MV-366) — a fresh run starts its
            // own clock rather than inheriting whatever the last level left mid-countdown.
            BlinkerSquadDirector.Reset();

            // Belt-and-braces against a robot whose OnDisable hasn't run yet when the next level (or
            // test) starts counting toward the field-wide spawn budget (YT-186).
            RobotEnemy.ResetRegistry();

            // A stale attack-token count must never survive into the next level (MV-428) — the last
            // level's Rushers/Blinkers are all being wiped by the reset above without ever reaching
            // Recover to hand their tokens back.
            LungeTokenPool.Reset();

            // Sentinels aren't pooled — a fresh level must tear any leftover ones down outright, not
            // just forget them (MV-362).
            Sentinel.DestroyAllActive();

            // A new level is a new set of directions. The robots cache the map they navigate (YT-93),
            // and a cache that outlives its level would route this yard's robots around the last one's
            // walls.
            EnemyNavigation.Reset();

            // MV-773: a fresh map owns its own grates — the last level's (or the last test's) registered
            // GrateShudder instances are gone, so a stale entry can never eat a RobotEnemy's trigger.
            GrateShudder.ClearRegistry();

            var root = new GameObject($"Map: {map.name}").transform;
            root.SetParent(parent, false);

            // MV-882: every renderer built below that never moves once the map is up is collected here
            // and combined into one draw call per material (MapStaticBatchRoot.Start, above) instead of
            // submitting its own draw call every frame — measured at plausibly thousands per frame in a
            // dense World 2 area, since MapRuntime never batched anything (World 1's hand-authored
            // dressing layers — BackyardBackdrop/BackyardDressing/BackyardHomeShed/BackyardEntryDoor —
            // always did). Collecting into a list rather than reparenting under a new child root: the
            // (gos, staticBatchRoot) Combine overload doesn't require or create any such parenting, so
            // every object this method builds keeps the exact same parent it always had.
            var staticGeometry = new List<GameObject>(64);

            // MV-887: every renderer this build tags with the zone(s) it belongs to, so
            // MapStaticBatchRoot can enable only the ones in Max's current area and its gate-connected
            // neighbours (see that class's own ApplyAreaGate). A renderer never added here — the single
            // map-spanning "Map Floor" below, or anything gameplay-owned (robots, replicators, factories,
            // bosses, area gates) — is never gated and keeps behaving exactly as before.
            var rendererZones = new Dictionary<Renderer, List<string>>(512);

            FloorSlab floor = MapGeometry.Floor(map);
            // blocksSight: false — you cannot hide behind the ground, and a ground collider on the
            // cover layer would have every sight-line ray graze it. Never tagged (see rendererZones'
            // own doc above) — one slab spans the whole map, so there is no single zone to gate it by,
            // and it is cheap enough (one renderer) that leaving it always on costs nothing.
            GameObject floorGo = Box(root, "Map Floor", floor.Center, floor.Size, blocksSight: false, isStatic: true);
            // MV-954: FloorThickness grew to 2.0 m so a stall-inflated physics sub-step can never clear
            // it — thick enough that WorldMaterials.KindOf's shape heuristic no longer reads it as flat.
            // Say what it is explicitly, same as StructuralWall does for walls (MV-742).
            floorGo.AddComponent<StructuralFloor>();
            AddStatic(floorGo, staticGeometry);

            foreach (WallSegment w in MapGeometry.Walls(map))
            {
                // MV-742: mark it a wall explicitly — WorldMaterials.KindOf's height heuristic alone
                // cannot tell a boundary wall from cover once a world authors walls shorter than its
                // own cover (World 2's wallHeight 1.5 m vs cover up to 1.6 m), and this box is built
                // knowing exactly what it is, so it says so rather than making KindOf guess from shape.
                GameObject wallGo = Box(root, w.Name, w.Center, w.Size, blocksSight: true, isStatic: true);
                ApplyBevelledBoxMesh(wallGo, w.Size);
                // MV-1054: a face with no room on it looks out of the map entirely (WallFace.FacesRoom
                // mirrors this same RoomLower/RoomUpper pair) — exactly the walls ReefKit's observation
                // glass pass needs to find.
                wallGo.AddComponent<StructuralWall>().Configure(!w.RoomLower || !w.RoomUpper);
                TagWallZones(map, wallGo, w, rendererZones);
                AddStatic(map, wallGo, staticGeometry, rendererZones, autoTag: false);
            }

            // MV-997: the world's own finale exit door -- real map geometry from boot, not a runtime
            // CutWallGap. MapGeometry.Walls has already left the physical gap (collider and mesh, via
            // exitDoorway's own hole in the wall loop above); this builds the closed AreaGate that fills
            // it, before CombineZoneGeometry (deferred to MapStaticBatchRoot.Start) ever folds the wall's
            // visible geometry into a combined mesh.
            if (map.exitDoorway.HasValue)
                built.ExitGate = BuildExitDoorGate(map, root, map.exitDoorway.Value);

            BuildProps(map, root, staticGeometry, built, rendererZones);
            PlaceActors(map, root, built, rendererZones);
            BuildShedDeviceTethers(map, built, rendererZones);   // MV-1532
            SeedBossAuthoredCounts(map);
            WireGates(map, built);

            // MV-706: "REPLICATORS n/N" for a world with replicators and no sheds; "FACTORIES" wording
            // stays for a world (or a legacy fixture) that only ever has sheds — a world with neither
            // never shows this at all (HudModel's own count-driven visibility is unaffected either way).
            // MV-1247: Assembly Cradles are the Mothership's own replicator-shaped machine, so they take
            // the same branch — map.replicatorNoun ("CRADLES") is what actually picks the word, this
            // bool only decides "REPLICATORS-style wording" vs. "FACTORIES".
            bool hasReplicators = built.Replicators.Count > 0 || built.Cradles.Count > 0;
            bool hasSheds = built.Factories.Count > 0;
            HudSignals.EmitWorldFactoryWording(hasReplicators && !hasSheds, map.replicatorNoun);

            // MV-741: this world's own Invasion Dial wording (empty means "use World 1's default"),
            // fired the same way and at the same point as the factory wording just above.
            HudSignals.EmitPressureWording(map.pressureNoun, map.pressureCaption);

            // MV-1501: everything on the Cover layer that is not a low prop (walls, gates, props, hutches,
            // caches) plus every relay / pylon / vault / cache body is robot-proof. Cover pieces
            // registered themselves in BuildCover (hedge/pipe/see-through are off the Cover layer).
            RobotProofCover.RegisterTree(root, anyLayer: false);
            foreach (Replicator rp in built.Replicators) if (rp != null) RobotProofCover.RegisterTree(rp.transform, anyLayer: true);
            foreach (Pylon py in built.Pylons) if (py != null) RobotProofCover.RegisterTree(py.transform, anyLayer: true);
            foreach (Vault vt in built.Vaults) if (vt != null) RobotProofCover.RegisterTree(vt.transform, anyLayer: true);
            foreach (PartsCache pc in built.PartsCaches) if (pc != null) RobotProofCover.RegisterTree(pc.transform, anyLayer: true);

            root.gameObject.AddComponent<MapStaticBatchRoot>().Configure(staticGeometry.ToArray(), map, rendererZones);

            return built;
        }

        /// <summary>MV-1532: decides which sheds grant a Device (every other shed in play order, up to the number of RIG
        /// categories still locked at world start), pre-places each Device sealed in its shed's own area under a green
        /// shield, and ties it to the shed with a green line. See <see cref="ShedDeviceTethers"/>.</summary>
        /// <summary>MV-1584: families locked at the start of the world being built (set by BackyardPath before Build);
        /// -1 = unset, read live RigState (hand-built fixtures).</summary>
        public static int WorldStartLockedFamilies = -1;

        /// <summary>MV-1585: the world being built's booster placement thinning (set by BackyardPath before Build);
        /// null = every machine carries a booster (other worlds, hand-built fixtures).</summary>
        public static BoosterThinning WorldStartBoosterThinning;

        private static void BuildShedDeviceTethers(MapData map, MapBuild built,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            // MV-1584: a world entered through BackyardPath plans from the families locked at ITS start, not from
            // whatever RigState holds while the map builds (a RESUME restores its checkpoint only after the build).
            int locked = 0;
            if (WorldStartLockedFamilies >= 0) locked = WorldStartLockedFamilies;
            else foreach (string _ in MaxWorlds.Weapons.RigState.LockedCategoryIds()) locked++;
            List<ShedDeviceTethers.Assignment> plan = ShedDeviceTethers.Plan(map, locked, allSheds: true, thinning: WorldStartBoosterThinning);   // MV-1573: every machine gets a booster
            if (plan.Count == 0) return;

            PickupDirector director = PickupDirector.EnsureInstalled();
            foreach (ShedDeviceTethers.Assignment a in plan)
            {
                if (!built.Actors.TryGetValue(a.Shed.id, out GameObject shedGo) || shedGo == null) continue;

                System.Func<bool> alive = null;
                var hutch = shedGo.GetComponent<MowerHutch>();
                var replicator = shedGo.GetComponent<Replicator>();
                var cradle = shedGo.GetComponent<AssemblyCradle>();
                if (hutch != null) alive = () => hutch != null && hutch.IsAlive;
                else if (replicator != null) alive = () => replicator != null && replicator.IsAlive;
                else if (cradle != null) alive = () => cradle != null && cradle.IsAlive;
                if (alive == null) continue;

                var tether = new ShedDeviceTether
                {
                    ShedId = a.Shed.id,
                    Shed = shedGo.transform,
                    Alive = alive,
                    Area = a.Area,
                    DevicePos = a.Spot,
                    UsedFallback = a.Fallback,
                    GrantsDevice = a.GrantsDevice,
                    SeenAlive = alive(),
                };
                // MV-1585: a machine without a booster still registers a tether (so its death takes the normal path and a Device
                // machine still drops its Device) but places and draws nothing.
                if (!a.HasBooster) { ShedDeviceTethers.Register(tether); continue; }
                Pickup device = director.PlaceTetheredBooster(a.Spot, tether);
                if (device == null) continue;
                ShedDeviceTethers.BuildVisuals(tether);
                ShedDeviceTethers.Register(tether);
                TagStatic(map, device.gameObject, rendererZones);
                TagStatic(map, tether.Root, rendererZones);
            }
        }

        /// <summary>MV-887: which zone(s) <paramref name="w"/> actually borders, found by probing just
        /// inside each side of the wall's own line rather than testing the wall's boundary coordinate
        /// itself — <see cref="MapZone.Contains"/> is inclusive at both ends, so a point exactly on a
        /// shared edge would resolve to whichever zone happens to come first in <c>map.zones</c>, not
        /// necessarily either (or both) of the zones the wall actually separates. Sampled at both ends of
        /// the run and its middle, not just the centre, because a long merged run (MapGeometry.Walls'
        /// own <c>Solids</c> pass) can span more than one zone's edge when consecutive rooms share a line
        /// with no doorway cut between them. A side with no room at all (<see cref="WallSegment.RoomLower"/>/
        /// <see cref="WallSegment.RoomUpper"/> false, or the map boundary) simply resolves to null and is
        /// skipped, never invented.</summary>
        private static void TagWallZones(MapData map, GameObject wallGo, WallSegment w,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            Renderer renderer = wallGo.GetComponent<Renderer>();
            if (renderer == null) return;

            List<string> ids = ResolveWallZoneIds(map, w);
            if (ids.Count == 0) return;

            if (!rendererZones.TryGetValue(renderer, out List<string> zones))
                rendererZones[renderer] = zones = new List<string>(ids.Count);
            foreach (string id in ids)
                if (!zones.Contains(id)) zones.Add(id);
        }

        /// <summary>MV-925: <see cref="TagWallZones"/>'s own two-sided probe, extracted so a wall's OWN
        /// dressing (<see cref="MapStaticBatchRoot.WallPanelZoneIds"/>) can tag every piece of a wall's
        /// panel/rib/pilaster/coping/kerb run with the SAME zone ids the wall box itself carries, rather
        /// than resolving each small piece by its own single-point position — the "lower severity" defect
        /// this ticket also reports: a panel sitting exactly on a shared boundary can resolve to only one
        /// of the two zones it actually borders, going dark on the side that single point didn't land on.</summary>
        internal static List<string> ResolveWallZoneIds(MapData map, WallSegment w)
        {
            var ids = new List<string>(2);

            float length = w.AlongX ? w.Size.x : w.Size.z;
            float inset = Mathf.Max(map.wallThickness, 0.5f);
            float halfLength = length * 0.5f - 0.05f;
            float[] offsets = halfLength > 0f ? new[] { -halfLength, 0f, halfLength } : new[] { 0f };

            foreach (float offset in offsets)
            {
                Vector3 along = w.AlongX
                    ? new Vector3(w.Center.x + offset, w.Center.y, w.Center.z)
                    : new Vector3(w.Center.x, w.Center.y, w.Center.z + offset);

                Vector3 sideLower = w.AlongX
                    ? new Vector3(along.x, along.y, along.z - inset)
                    : new Vector3(along.x - inset, along.y, along.z);
                Vector3 sideUpper = w.AlongX
                    ? new Vector3(along.x, along.y, along.z + inset)
                    : new Vector3(along.x + inset, along.y, along.z);

                AddZoneId(map, sideLower, ids);
                AddZoneId(map, sideUpper, ids);
            }

            return ids;
        }

        private static void AddZoneId(MapData map, Vector3 worldPos, List<string> ids)
        {
            MapZone zone = map.ZoneAt(worldPos.x, worldPos.y, worldPos.z);
            if (zone != null && !ids.Contains(zone.id)) ids.Add(zone.id);
        }

        /// <summary>MV-887: resolves the zone at <paramref name="worldPos"/> and, if one exists, records
        /// <paramref name="renderer"/> as belonging to it — the shared primitive both <see cref="TagWallZones"/>
        /// and <see cref="TagStatic"/> build on.</summary>
        private static void TagRendererAt(MapData map, Renderer renderer, Vector3 worldPos,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            MapZone zone = map.ZoneAt(worldPos.x, worldPos.y, worldPos.z);
            if (zone == null) return;

            if (!rendererZones.TryGetValue(renderer, out List<string> zones))
                rendererZones[renderer] = zones = new List<string>(2);
            if (!zones.Contains(zone.id)) zones.Add(zone.id);
        }

        /// <summary>MV-887: tags every renderer under <paramref name="go"/> by its own resolved position
        /// — correct for anything that sits comfortably inside one room (cover, props, sludge, a deck's
        /// own pieces), unlike a wall which sits exactly on a shared boundary and needs <see cref="TagWallZones"/>'s
        /// two-sided probe instead.
        ///
        /// MV-904: unlike <see cref="TagRendererAt"/> (used by <see cref="TagWallZones"/>, where a side
        /// with no room really does border nothing and must stay untagged — see that method's own "never
        /// invented" doc), a piece this method tags is documented to always sit inside SOME room. A few
        /// measurably don't (e.g. a sludge tile's own scattered bubble prop landing outside every zone's
        /// footprint) — those fall back to the nearest floor zone by rect distance rather than leaking
        /// through the area gate as permanently-enabled, the same fallback <see cref="MapStaticBatchRoot.TagRendererSimple"/>
        /// uses for the same reason.</summary>
        private static void TagStatic(MapData map, GameObject go, Dictionary<Renderer, List<string>> rendererZones)
        {
            if (go == null) return;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                Vector3 p = r.transform.position;
                MapZone zone = map.ZoneAt(p.x, p.y, p.z) ?? NearestFloorZone(map, p.x, p.z);
                if (zone == null) continue;

                if (!rendererZones.TryGetValue(r, out List<string> zones))
                    rendererZones[r] = zones = new List<string>(2);
                if (!zones.Contains(zone.id)) zones.Add(zone.id);
            }
        }

        /// <summary>MV-904: the nearest zone to (<paramref name="px"/>, <paramref name="pz"/>) by distance
        /// to its own footprint rect (0 if the point already falls inside it) — the shared fallback both
        /// <see cref="TagStatic"/> and <see cref="MapStaticBatchRoot.TagRendererSimple"/> use when
        /// <see cref="MapData.ZoneAt(float,float,float)"/>'s exact containment test resolves to no zone
        /// at all (a kerb/pipe/overhead run hugging a long elevated corridor's OWN walls, where no floor
        /// zone sits underneath it — measured on World 2's own "area16", a 106 m deck with no underlying
        /// room), so it gates with whichever zone it visually reads as belonging to instead of leaking
        /// through the area gate as permanently-enabled forever.
        ///
        /// Every zone is a candidate, deck (<see cref="MapZone.level"/> &gt; 0) included: a standalone
        /// elevated corridor with nothing beneath it is the exact case this fallback exists for, and
        /// excluding it would silently reattribute its own dressing to whichever ordinary room happened
        /// to sit nearest instead — wrong both visually (it would light up in the wrong area) and for the
        /// gate's own measured effect (see this ticket's Jira comment for the count that caught it). Rect
        /// distance rather than centre distance so a long or irregularly-shaped zone (the same 106 m
        /// deck) is judged by how close the point actually sits to ITS footprint, not to its far-away
        /// centroid. Deliberately NOT used by <see cref="TagWallZones"/>: a wall genuinely bordering no
        /// room must stay untagged on that side, not backfilled to whatever zone happens to be nearest.</summary>
        internal static MapZone NearestFloorZone(MapData map, float px, float pz)
        {
            if (map?.zones == null) return null;

            MapZone best = null;
            float bestDistSqr = float.MaxValue;
            foreach (MapZone z in map.zones)
            {
                if (z == null) continue;
                float dx = Mathf.Max(0f, Mathf.Max(z.XMin - px, px - z.XMax));
                float dz = Mathf.Max(0f, Mathf.Max(z.ZMin - pz, pz - z.ZMax));
                float distSqr = dx * dx + dz * dz;
                if (distSqr < bestDistSqr) { bestDistSqr = distSqr; best = z; }
            }
            return best;
        }

        /// <summary>Everything the map creates from nothing: cover to fight around, and scenery with a
        /// body.</summary>
        private static void BuildProps(MapData map, Transform root, List<GameObject> staticGeometry, MapBuild built,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            if (IsReefMap(map)) BuildReefSludgePatches(map, root, rendererZones);

            foreach (MapEntity e in map.entities)
            {
                if (e == null) continue;

                switch (e.Kind)
                {
                    case EntityKind.Cover:
                    {
                        CoverPiece piece = BuildCover(root, e);
                        built.Cover.Add(piece);

                        if (e.hp > 0f)
                        {
                            // MV-1298: a destructible piece must keep its OWN renderer — Build()'s crack
                            // stages and Break()'s hide/rubble swap can't take effect on a renderer that
                            // has already been folded into the static combined mesh below. Same "never
                            // batch something whose look changes at runtime" reasoning TagStatic-only
                            // (no AddStatic) already gets Sludge (it flows) and every Pylon/Canister body
                            // (BuildPylon/BuildCanister, neither ever calls AddStatic either).
                            var destructible = piece.Body.AddComponent<DestructibleCover>();
                            destructible.SetId(e.id);
                            destructible.Configure(e, e.hp);
                            destructible.SetSecret(e.secret);
                            TagStatic(map, piece.Body, rendererZones);
                        }
                        else
                        {
                            // MV-882: cover never moves — YT-78 already removed the only thing that ever
                            // swayed it (AmbienceVfx's old prop-sway pass, which the class's own doc
                            // comment records as having swayed nothing since YT-75, and was deleted
                            // rather than fixed) — so it batches with the floor/walls instead of costing
                            // its own draw call. hp 0 means indestructible (MV-1298): every piece
                            // authored before that ticket keeps this exact path, unchanged.
                            AddStatic(map, piece.Body, staticGeometry, rendererZones);
                        }
                        break;
                    }

                    case EntityKind.Prop:
                    {
                        // Scenery with a body: it reads, and it breaks a sight-line, but the fight is
                        // not designed around it (the posts flanking the shed). Never moves — batches.
                        GameObject propGo = Box(root, e.id, e.GroundedCenter, e.Size, blocksSight: true, isStatic: true);
                        AddStatic(map, propGo, staticGeometry, rendererZones);
                        break;
                    }

                    case EntityKind.RocketCrate:
                    {
                        // MV-1448: a walk-over Rocket Crate, placed through the director (it pools and lights
                        // it), tagged for the area gate exactly like the map-authored cache below.
                        Pickup crate = PickupDirector.EnsureInstalled().PlaceRocketCrate(e.GroundedCenter, e.id);
                        if (crate != null) TagStatic(map, crate.gameObject, rendererZones);
                        break;
                    }

                    case EntityKind.Pickup:
                    {
                        // MV-644: currently only PowerupCadence.EnsureCoverage's guaranteed parts cache
                        // authors this kind — the same walk-over reward a shed drop already knows how to
                        // give (PickupDirector.PlacePartsCache), placed statically since there is no
                        // factory death here to hook it off.
                        //
                        // MV-972: tagged the same way as every other map-authored piece — a pickup built
                        // here exists before MapStaticBatchRoot does (Configure runs at the very end of
                        // Build), so PickupDirector's own runtime registration (for a robot-death/shed-
                        // destroyed drop, which always happens after the batch root exists) cannot reach
                        // this one; tag it here instead, exactly like BuildSludge/BuildRamp/BuildGrate.
                        List<Pickup> cache = PickupDirector.EnsureInstalled().PlacePartsCache(e.GroundedCenter);
                        foreach (Pickup p in cache)
                            if (p != null) TagStatic(map, p.gameObject, rendererZones);
                        break;
                    }

                    case EntityKind.Sludge:
                    {
                        // MV-882: excluded from the static batch — it flows (SludgeFlow scrolls its
                        // own material's UVs every frame).
                        // MV-1648: the Reef merges its rects into organic patches (BuildReefSludgePatches,
                        // run once below) instead of one flat cube per rect.
                        if (IsReefMap(map)) break;
                        GameObject sludgeGo = BuildSludge(map, root, e);
                        TagStatic(map, sludgeGo, rendererZones);
                        break;
                    }

                    case EntityKind.Deck:
                        BuildDeck(map, root, staticGeometry, e, rendererZones);
                        break;

                    case EntityKind.Ramp:
                    {
                        // MV-882: excluded from the static batch per the ticket's own instruction.
                        GameObject rampGo = BuildRamp(map, root, e);
                        TagStatic(map, rampGo, rendererZones);
                        break;
                    }

                    case EntityKind.Hatch:
                        // MV-882: excluded from the static batch — a hatch is an AreaGate and opens.
                        // MV-887: an AreaGate is gameplay (HP, hinge, opens on destruction), so it is
                        // never tagged/gated here — same exemption as BuildAreaGate below.
                        BuildHatch(map, e, root, built);
                        break;

                    case EntityKind.Grate:
                    {
                        // MV-882: excluded from the static batch — GrateShudder moves each grille bar's
                        // local position when a garrisoned Lurker rises through it (MV-773), so a grate
                        // combined into a static mesh would freeze mid-shudder or shudder in place while
                        // the (baked) visual stayed put.
                        GameObject grateGo = StormdrainKit.BuildGrate(root, e.id, new Vector2(e.x, e.z));
                        TagStatic(map, grateGo, rendererZones);
                        break;
                    }

                    case EntityKind.Vent:
                    {
                        // MV-1240: excluded from the static batch — PlasmaVentVisual retints the grille
                        // and toggles the flame column every cycle, same reasoning as Sludge/Grate above.
                        GameObject ventGo = BuildVent(root, e);
                        TagStatic(map, ventGo, rendererZones);
                        break;
                    }

                    case EntityKind.Current:
                    {
                        // MV-1335: excluded from the static batch — MapCurrentLaneVisual scrolls and
                        // pulses the lane's own material every frame, same reasoning as Sludge/Grate/
                        // Vent above.
                        GameObject laneGo = BuildCurrentLane(root, e);
                        TagStatic(map, laneGo, rendererZones);
                        break;
                    }
                }
            }
        }

        /// <summary>MV-785: retoned onto <see cref="StormdrainKit.Sludge"/> — closing the divergence
        /// MV-783 documented on that constant (it retoned the dressing kit's own copy but explicitly left
        /// this tile fill out of scope). No longer acid-green (MV-692's original value).</summary>
        private static readonly Color SludgeColor = new Color(0.200f, 0.300f, 0.115f);

        /// <summary>W2 TEAL (MV-690, palette bridge #2fa3b0) — what the sludge grades toward within
        /// <see cref="OutfallGradeRadius"/> of the outfall gate, per the palette bridge's "teal in,
        /// acid-green out": seawater pushing in through the broken outfall before the flow has had
        /// time to turn.</summary>
        private static readonly Color SludgeTealColor = new Color(0.18f, 0.64f, 0.69f);

        /// <summary>How fast a sludge tile's own material scrolls (MV-690) — closing the "[ART]
        /// follow-up gives it a flowing UV scroll" note this file used to carry on
        /// <see cref="SludgeColor"/>.</summary>
        private static readonly Vector2 SludgeScrollSpeed = new Vector2(0f, 0.12f);

        /// <summary>The id a world authors on the one <see cref="EntityKind.AreaGate"/> the sludge grades
        /// toward (MV-690) — e.g. World 2's a1 west wall, "the sludge rises where the sea gets in".
        /// Authoring convention, not a schema field: a gate is marked the outfall purely by giving it
        /// this id, the same way <c>"big_bermuda"</c> names a boss without a dedicated flag.</summary>
        private const string OutfallGateId = "outfall";

        /// <summary>Metres from the outfall gate a sludge tile still grades toward teal (MV-690, the
        /// ticket's own number).</summary>
        private const float OutfallGradeRadius = 12f;

        /// <summary>Flat grate grey (MV-692) — same "flat colour is acceptable" scope as
        /// <see cref="SludgeColor"/>.</summary>
        private static readonly Color DeckGrateColor = new Color(0.42f, 0.44f, 0.47f);

        private const float SludgeThickness = 0.05f;

        /// <summary>MV-821: the rail's replacement — a flat hazard edge at most this tall above the
        /// deck top (the ticket's own cap: "nothing on an edge may stand taller than 0.10 m"), striped
        /// with the approved <see cref="StormdrainKit.BuildHazardBanding"/> banding so the edge reads
        /// as a painted hazard line rather than a barrier.</summary>
        private const float DeckEdgeBandHeight = 0.10f;

        /// <summary>The ticket's own "0.12 m-wide painted stripe" figure — the banding plate's depth
        /// across the deck's outer edge.</summary>
        private const float DeckEdgeBandWidth = 0.12f;

        /// <summary>A visible structural beam under each deck edge (MV-821 change 2), built entirely
        /// OUTSIDE the deck's own footprint (hung off the outer face) so it never counts as infill under
        /// the walkway.</summary>
        private const float DeckEdgeBeamDepth = 0.15f;
        private const float DeckEdgeBeamThickness = 0.10f;

        /// <summary>Support posts (MV-821 change 2): 0.2 m square, floor to slab underside, at every
        /// corner and at no more than this spacing along each edge — the only thing allowed to occupy
        /// the open space under a deck.</summary>
        private const float DeckPostSize = 0.2f;
        private const float DeckPostSpacing = 4.0f;

        /// <summary>The ground shadow band under a deck's footprint (MV-821 change 3) — a flush decal,
        /// proud of the floor by a hair (same idiom as <see cref="StormdrainKit.HazardStripeProud"/>),
        /// so it reads as covered floor rather than as an obstruction under the walkway.</summary>
        private const float DeckShadowThickness = 0.02f;
        private const float DeckShadowProud = 0.01f;
        private const float DeckShadowDarken = 0.30f;

        /// <summary>MV-852 — a walled deck's parapet: 1.0 m tall, built in the same
        /// <see cref="StormdrainKit.BuildHazardBanding"/> look as the ordinary MV-821 edge band, but
        /// with a real, non-stripped collider (a plain invisible box coincident with the visual) that
        /// blocks Max/robots. Projectiles pass through untouched with no extra work: every raycast this
        /// game's weapons run against world geometry (<see cref="MaxWorlds.Weapons.HomingSteering.BlockedByGeometry"/>)
        /// is restricted to <see cref="CoverLayer"/>, which this parapet is never assigned to.</summary>
        private const float DeckParapetHeight = 1.0f;

        /// <summary>The parapet's own collision-only box thickness across the deck's outer edge — same
        /// figure as <see cref="DeckEdgeBandWidth"/>, just given its own name since the two no longer
        /// always share a wall (a walled deck skips the ordinary band/beam entirely).</summary>
        private const float DeckParapetThickness = 0.12f;

        private const float RampThickness = 0.15f;

        /// <summary>Roughly one bubble emitter's worth of bubbles per this many square metres of sludge
        /// (MV-769) — low density, so a lane reads as textured without turning into a fizzing bath.</summary>
        private const float SludgeBubbleDensityArea = 12f;

        /// <summary>A sludge slow-zone's ground overlay (MV-692) — visual only, no collider: a mover's
        /// slow is decided by <see cref="MapSlowZones"/> sampling its footprint, not by a physical
        /// trigger, so nothing here needs to catch anything. MV-690 gives it a flowing UV scroll
        /// (<see cref="SludgeFlow"/>) and grades its tone toward teal near the outfall. MV-769 adds the
        /// same rising-bubble treatment the Sludge Drone's own puddle now carries, at a low density, so
        /// every body of sludge in the world reads as one living material.</summary>
        private static GameObject BuildSludge(MapData map, Transform root, MapEntity e)
        {
            GameObject body = Spawn(root, e.id, PrimitiveType.Cube,
                new Vector3(e.x, SludgeThickness * 0.5f, e.z), new Vector3(e.width, SludgeThickness, e.depth));
            StripCollider(body);
            body.isStatic = true;

            Color tone = SludgeToneAt(map, e.CenterXz);
            Material material = MaterialLibrary.Tinted(SurfaceKind.Prop, tone);
            Tint(body, material);
            body.AddComponent<SludgeFlow>().Configure(body.GetComponent<Renderer>(), material, SludgeScrollSpeed);

            int seed = Mathf.RoundToInt(e.x * 977f + e.z * 733f);
            int bubbleCount = Mathf.Max(1, Mathf.RoundToInt((e.width * e.depth) / SludgeBubbleDensityArea));
            SludgeBubbles.Attach(body.transform, "Bubbles", new Vector2(e.width * 0.5f, e.depth * 0.5f),
                SludgeThickness * 0.5f, seed, bubbleCount, tone);

            return body;
        }

        /// <summary>Plain acid green, graded toward <see cref="SludgeTealColor"/> the closer this tile
        /// stands to the map's outfall gate (MV-690) — "teal in, acid-green out". A map with no gate
        /// carrying <see cref="OutfallGateId"/> grades nothing, which is exactly what every non-Stormdrain
        /// map (and today's placeholder World 2 config, which authors no outfall gate yet) already
        /// does: plain acid green, same as MV-692 shipped.</summary>
        private static Color SludgeToneAt(MapData map, Vector2 at)
        {
            MapEntity outfall = map.Entity(OutfallGateId);
            if (outfall == null || outfall.Kind != EntityKind.AreaGate) return SludgeColor;

            float distance = Vector2.Distance(at, outfall.CenterXz);
            if (distance >= OutfallGradeRadius) return SludgeColor;

            float t = 1f - distance / OutfallGradeRadius;
            return Color.Lerp(SludgeColor, SludgeTealColor, t);
        }

        /// <summary>MV-1648: the Reef is the only world whose sludge is built as merged organic patches.
        /// Identified by its authored world name (WorldMapLoader copies <c>cfg.world</c> into
        /// <see cref="MapData.name"/>: "World 4 - The Reef").</summary>
        internal static bool IsReefMap(MapData map)
            => map != null && map.name != null && map.name.IndexOf("Reef", System.StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>MV-1648: one <see cref="ReefSludgePatch"/> per 4-connected set of authored sludge rects,
        /// with the acid-green bubbles scattered inside each source rect. Damage and slow still read the
        /// authored rects (<see cref="MapSludgeDamage"/>/<see cref="MapSlowZones"/>) — this is visual only.</summary>
        private static void BuildReefSludgePatches(MapData map, Transform root, Dictionary<Renderer, List<string>> rendererZones)
        {
            var sludge = new List<MapEntity>();
            foreach (MapEntity e in map.entities)
                if (e != null && e.Kind == EntityKind.Sludge) sludge.Add(e);
            if (sludge.Count == 0) return;

            var rects = new List<Rect>(sludge.Count);
            foreach (MapEntity e in sludge)
                rects.Add(new Rect(e.x - e.width * 0.5f, e.z - e.depth * 0.5f, e.width, e.depth));

            foreach (List<int> group in ReefSludgeKit.MergePatches(rects))
            {
                var groupRects = new List<Rect>(group.Count);
                var ids = new string[group.Count];
                for (int k = 0; k < group.Count; k++) { groupRects.Add(rects[group[k]]); ids[k] = sludge[group[k]].id; }

                MapEntity first = sludge[group[0]];
                int seed = Mathf.RoundToInt(first.x * 977f + first.z * 733f);
                GameObject patch = ReefSludgeKit.BuildPatch(root, first.id + "_patch", groupRects, ids, seed);
                if (patch == null) continue;

                for (int k = 0; k < group.Count; k++)
                {
                    MapEntity e = sludge[group[k]];
                    int bubbleCount = Mathf.Max(1, Mathf.RoundToInt((e.width * e.depth) / SludgeBubbleDensityArea));
                    SludgeBubbles b = SludgeBubbles.Attach(patch.transform, e.id + "_Bubbles",
                        new Vector2(e.width * 0.5f, e.depth * 0.5f), ReefSludgeKit.RimY + 0.01f,
                        Mathf.RoundToInt(e.x * 977f + e.z * 733f), bubbleCount, ReefSludgeKit.BubbleColor);
                    b.transform.position = new Vector3(e.x, 0f, e.z);
                }
                TagStatic(map, patch, rendererZones);
            }
        }

        private const float VentThickness = 0.05f;

        /// <summary>The flame column's radius as a fraction of the vent's own smaller footprint
        /// dimension — comfortably inside the rect's edges on either authored size (2.5x2.5 or 2x4,
        /// ticket table) so the column never pokes past the grille it rises from.</summary>
        private const float VentColumnRadiusFraction = 0.35f;

        /// <summary>A plasma vent's floor grille plus its own flame column (MV-1240) — a flat tinted tile
        /// (same "flat colour is acceptable" scope as <see cref="BuildSludge"/>) carrying a child cylinder
        /// that <see cref="PlasmaVentVisual"/> shows only while the column is live. Excluded from the
        /// static batch by its caller for the same reason Sludge/Grate are.</summary>
        private static GameObject BuildVent(Transform root, MapEntity e)
        {
            GameObject body = Spawn(root, e.id, PrimitiveType.Cube,
                new Vector3(e.x, VentThickness * 0.5f, e.z), new Vector3(e.width, VentThickness, e.depth));
            StripCollider(body);

            Material grilleMaterial = MaterialLibrary.Tinted(SurfaceKind.Metal, PlasmaVentVisual.IdleOrange);
            Tint(body, grilleMaterial);

            float columnRadius = Mathf.Min(e.width, e.depth) * VentColumnRadiusFraction;
            GameObject column = Spawn(body.transform, "FlameColumn", PrimitiveType.Cylinder,
                new Vector3(0f, MapVentDamage.ColumnHeight * 0.5f, 0f),
                new Vector3(columnRadius, MapVentDamage.ColumnHeight * 0.5f, columnRadius));
            StripCollider(column);
            Tint(column, MaterialLibrary.Tinted(SurfaceKind.Prop, PlasmaVentVisual.ColumnColor));

            body.AddComponent<PlasmaVentVisual>().Configure(body.GetComponent<Renderer>(), column.transform);
            return body;
        }

        /// <summary>Roughly one bubble emitter's worth of bubbles per this many square metres of lane
        /// (MV-1335) — sparser than <see cref="SludgeBubbleDensityArea"/>: the ticket asks for "a few
        /// small drifting bubbles", not the denser treatment a body of sludge gets.</summary>
        private const float CurrentBubbleDensityArea = 20f;

        /// <summary>Pale cyan-white (MV-1335) — a current lane's bubbles read as clear water, never the
        /// sludge's own acid tone.</summary>
        private static readonly Color CurrentBubbleTone = new Color(0.65f, 0.88f, 0.95f);

        /// <summary>A current lane's own visual (MV-1335): a translucent band with scrolling chevrons
        /// over the lane's exact rect (<see cref="ReefCurrentLaneKit.BuildLane"/>), a few drifting
        /// bubbles (same low-density treatment every other body of water in this project gets), and
        /// <see cref="MapCurrentLaneVisual"/> to resolve/apply the reversal and pre-flip pulse every
        /// frame off the same shared clock <see cref="MapGeometry.CurrentDriftAt"/> itself reads.</summary>
        private static GameObject BuildCurrentLane(Transform root, MapEntity e)
        {
            Vector3 dir = MapGeometry.CurrentDirectionVector(e.facing);
            // ReefCurrentLaneKit.BuildLane's own quad mesh already offsets up by LaneY locally (the
            // same "GameObject sits at the floor datum, mesh offsets up" idiom StormdrainKit.DressSludgeTile
            // uses for its own flow surface) -- this must stay at floor height, not LaneY again, or the
            // band would sit proud by 2x LaneY.
            var center = new Vector3(e.x, 0f, e.z);

            GameObject laneGo = ReefCurrentLaneKit.BuildLane(root, e.id, center, e.width, e.depth, dir, out Material material);
            // MV-1335: the lane's flat, wide quad (bounds.y near 0, width/depth often > 4 m) is exactly
            // the shape WorldMaterials.KindOf's flat-shape heuristic reads as SurfaceKind.Ground -- same
            // "leave my own material alone" tag Tint() already stamps on Sludge/Vent's own bodies, needed
            // here too since this GameObject is built by ReefCurrentLaneKit (a Rendering-assembly class
            // that cannot call MapRuntime's own private Tint). Without it, WorldMaterials.Apply/
            // ReefKit.DressHull's generic Ground sweep repaints this renderer onto the SHARED
            // WorldMaterials.M_ShipFloor material and re-tiles that shared material from THIS lane's own
            // tiny bounds, corrupting the real floor's plate tiling for every other renderer sharing it
            // (caught by MV1053ReefDeckFloorTests going red the moment a Reef world grew its first lane).
            laneGo.AddComponent<KeepsOwnMaterial>();

            var footprint = new Rect(e.x - e.width * 0.5f, e.z - e.depth * 0.5f, e.width, e.depth);
            laneGo.AddComponent<MapCurrentLaneVisual>().Configure(
                e.id, footprint, dir, e.CurrentSpeedMps, e.CurrentReverseEverySec, material);

            int seed = Mathf.RoundToInt(e.x * 977f + e.z * 733f);
            int bubbleCount = Mathf.Max(1, Mathf.RoundToInt((e.width * e.depth) / CurrentBubbleDensityArea));
            SludgeBubbles.Attach(laneGo.transform, "Bubbles", new Vector2(e.width * 0.5f, e.depth * 0.5f),
                ReefCurrentLaneKit.LaneY, seed, bubbleCount, CurrentBubbleTone);

            return laneGo;
        }

        /// <summary>A deck's walkable top slab, built as an open raised walkway rather than a walled
        /// block (MV-821): a flat hazard edge (skipped on whichever wall a ramp/bridge actually climbs
        /// into, so the mouth stays open, same as the rails it replaces), a structural edge beam and
        /// corner/spacing posts holding it up with the floor beneath left visibly open, and a darker
        /// ground shadow so that open floor still reads as covered space Max can walk into. Carries
        /// <see cref="DeckVisibility"/> so the grate still fades out from directly under Max (readability
        /// rule, change item 5) — it now has no rails to hide.
        ///
        /// MV-882: the slab itself (<c>body</c>) is deliberately left OUT of the static batch — it
        /// carries <see cref="DeckVisibility"/>, which repaints it every frame via a
        /// MaterialPropertyBlock while Max stands underneath, and a combined static renderer does not
        /// reliably take a material/property-block change after it has been batched. Everything else
        /// this method builds (parapet, edge band, edge beam, posts, ground shadow) never moves or
        /// repaints, so those are added to <paramref name="staticGeometry"/> instead.</summary>
        private static void BuildDeck(MapData map, Transform root, List<GameObject> staticGeometry, MapEntity e,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            DeckSlab slab = default;
            bool found = false;
            foreach (DeckSlab d in MapGeometry.Decks(map))
                if (d.Id == e.id) { slab = d; found = true; break; }
            if (!found) return;

            GameObject body = Spawn(root, e.id, PrimitiveType.Cube, slab.Center, slab.Size);
            ApplyBevelledBoxMesh(body, slab.Size);
            Tint(body, MaterialLibrary.Tinted(SurfaceKind.Metal, DeckGrateColor));
            body.isStatic = false; // MV-692: DeckVisibility repaints it every frame it's near Max
            TagStatic(map, body, rendererZones); // MV-887: excluded from AddStatic, tagged directly

            HashSet<Wall> mouths = DeckMouthWalls(map, e);
            foreach (Wall wall in AllWalls)
            {
                if (mouths.Contains(wall)) continue;
                if (e.walled)
                {
                    // MV-859: a [DECK] gate's own doorway can meet this exact edge. MV-899: a SECOND
                    // deck at the same height can also occupy the far side of this edge, at a corner or
                    // T-join where a walkway bends — either way the parapet must open a gap rather than
                    // standing solid across ground Max can already walk onto, the way MV-852 built every
                    // edge blind to both.
                    var holes = AbuttingDeckSpans(map, e, wall);
                    if (TryDeckGateSpan(map, e, wall, out Span gateSpan)) holes.Add(gateSpan);
                    BuildDeckParapetOpenAt(map, root, staticGeometry, e, wall, slab.TopY, holes, rendererZones);
                    continue;
                }
                BuildDeckEdgeBand(map, root, staticGeometry, e, wall, slab.TopY, rendererZones);
                BuildDeckEdgeBeam(map, root, staticGeometry, e, wall, slab.TopY, rendererZones);
            }

            BuildDeckPosts(map, root, staticGeometry, e, slab.TopY, rendererZones);
            BuildDeckGroundShadow(map, root, staticGeometry, e, slab.TopY, rendererZones);

            var footprint = new Rect(e.x - e.width * 0.5f, e.z - e.depth * 0.5f, e.width, e.depth);
            body.AddComponent<DeckVisibility>().Configure(
                body.GetComponent<Renderer>(), System.Array.Empty<GameObject>(), footprint, slab.TopY);
        }

        private static readonly Wall[] AllWalls = { Wall.N, Wall.E, Wall.S, Wall.W };

        /// <summary>Which of this deck's own walls a ramp actually climbs into (MV-692) — the mirror of
        /// the ramp's own <see cref="RampSlab.ClimbsToward"/>, found by matching each ramp's resolved
        /// top point against this deck's footprint — PLUS, for a bridge deck (MV-711), the two short
        /// ends it meets its areas on, carried on the otherwise-ramp-only <see cref="MapEntity.facing"/>
        /// field as a comma-separated wall list (<see cref="WorldMapLoader"/>'s "reuse the shape, not
        /// the meaning" idiom) — a bridge has no ramp, but Max must still be able to walk straight onto
        /// and off it, so those two ends stay open exactly like a ramp mouth does.</summary>
        private static HashSet<Wall> DeckMouthWalls(MapData map, MapEntity deck)
        {
            var mouths = new HashSet<Wall>();
            const float tolerance = 0.05f;
            var expanded = new Rect(deck.x - deck.width * 0.5f - tolerance, deck.z - deck.depth * 0.5f - tolerance,
                deck.width + tolerance * 2f, deck.depth + tolerance * 2f);

            foreach (RampSlab ramp in MapGeometry.Ramps(map))
            {
                var top = new Vector2(ramp.TopCenter.x, ramp.TopCenter.z);
                if (expanded.Contains(top)) mouths.Add(WallEnums.Opposite(ramp.ClimbsToward));
            }

            if (!string.IsNullOrEmpty(deck.facing))
                foreach (string token in deck.facing.Split(','))
                    if (WallEnums.TryParse(token.Trim(), out Wall w)) mouths.Add(w);

            return mouths;
        }

        /// <summary>The flat hazard edge that replaces the old 1.5 m rail (MV-821 change 1): the
        /// approved <see cref="StormdrainKit.BuildHazardBanding"/> banding, capped at
        /// <see cref="DeckEdgeBandHeight"/> and rising from the deck top rather than blocking the view
        /// down onto (or off) the walkway. Positioned exactly on the deck's outer edge, same convention
        /// the rail it replaces used.</summary>
        private static void BuildDeckEdgeBand(MapData map, Transform root, List<GameObject> staticGeometry, MapEntity deck, Wall wall, float topY,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            float halfW = deck.width * 0.5f, halfD = deck.depth * 0.5f;
            float bandCenterY = topY + DeckEdgeBandHeight * 0.5f;
            Vector3 centre;
            float length;
            bool alongX;
            switch (wall)
            {
                case Wall.N:
                    centre = new Vector3(deck.x, bandCenterY, deck.z + halfD);
                    length = deck.width; alongX = true;
                    break;
                case Wall.S:
                    centre = new Vector3(deck.x, bandCenterY, deck.z - halfD);
                    length = deck.width; alongX = true;
                    break;
                case Wall.E:
                    centre = new Vector3(deck.x + halfW, bandCenterY, deck.z);
                    length = deck.depth; alongX = false;
                    break;
                default: // Wall.W
                    centre = new Vector3(deck.x - halfW, bandCenterY, deck.z);
                    length = deck.depth; alongX = false;
                    break;
            }

            GameObject band = StormdrainKit.BuildHazardBanding(root, centre, length, DeckEdgeBandHeight, alongX, DeckEdgeBandWidth);
            band.name = $"{deck.id}_edge_{wall}";
            AddStatic(map, band, staticGeometry, rendererZones);
        }

        /// <summary>MV-899: the sub-span(s) of <paramref name="deck"/>'s <paramref name="wall"/> edge
        /// that ANOTHER deck rect authored in the SAME area already occupies on the far (outward) side
        /// of that line — two rects of one bending walkway meeting flush edge-to-edge (their footprints
        /// just touch), or one rect's edge running straight through a perpendicular rect's footprint at
        /// a corner or T-join (the bug this ticket reports — see the Jira comment for World 2's own
        /// abutting pairs), both show up here. A deck that merely touches the line without extending
        /// past it (its own far edge exactly on the line, same as <paramref name="deck"/>'s) does NOT
        /// count — that is two rects independently ending at the same place, not one continuing past the
        /// other.
        ///
        /// Deliberately scoped to decks in the SAME area (same <c>"&lt;areaId&gt;_deck..."</c> id prefix
        /// every world config's own decks already follow — MV-821's own test already relies on the same
        /// convention). A bending walkway is always authored as multiple rects inside ONE area's own
        /// <c>decks</c> list (there is no other way to author it); two DIFFERENT areas' decks meeting
        /// edge-to-edge (World 2's own a14/a15, MV-859's g32) are joined by an <see cref="AreaGate"/> on
        /// purpose — that boundary must stay a real wall except exactly at the gate's own span
        /// (<see cref="TryDeckGateSpan"/>), never fall open just because the two rects happen to touch.</summary>
        private static List<Span> AbuttingDeckSpans(MapData map, MapEntity deck, Wall wall)
        {
            var spans = new List<Span>();
            const float heightTolerance = 0.05f;
            const float lineTolerance = 0.05f;
            string areaPrefix = DeckAreaPrefix(deck.id);

            bool alongX = wall == Wall.N || wall == Wall.S;
            float halfW = deck.width * 0.5f, halfD = deck.depth * 0.5f;
            float edgeCoord = wall switch
            {
                Wall.N => deck.z + halfD,
                Wall.S => deck.z - halfD,
                Wall.E => deck.x + halfW,
                _ => deck.x - halfW, // W
            };
            float wallMin = alongX ? deck.x - halfW : deck.z - halfD;
            float wallMax = alongX ? deck.x + halfW : deck.z + halfD;
            bool outwardIsMax = wall == Wall.N || wall == Wall.E; // outward = +coord for N/E, -coord for S/W

            foreach (DeckSlab other in MapGeometry.Decks(map))
            {
                if (other.Id == deck.id) continue;
                if (DeckAreaPrefix(other.Id) != areaPrefix) continue;
                if (Mathf.Abs(other.TopY - deck.height) > heightTolerance) continue;

                float oHalfW = other.Size.x * 0.5f, oHalfD = other.Size.z * 0.5f;
                float perpMin = alongX ? other.Center.z - oHalfD : other.Center.x - oHalfW;
                float perpMax = alongX ? other.Center.z + oHalfD : other.Center.x + oHalfW;

                // The other deck must reach the line (no gap) AND genuinely extend past it on the
                // outward side — merely touching from the SAME side as this deck's own body is not an
                // abutment, it is two decks independently ending at the same coordinate.
                bool reachesAndCrosses = outwardIsMax
                    ? perpMin <= edgeCoord + lineTolerance && perpMax > edgeCoord + lineTolerance
                    : perpMax >= edgeCoord - lineTolerance && perpMin < edgeCoord - lineTolerance;
                if (!reachesAndCrosses) continue;

                float alongMin = alongX ? other.Center.x - oHalfW : other.Center.z - oHalfD;
                float alongMax = alongX ? other.Center.x + oHalfW : other.Center.z + oHalfD;
                float from = Mathf.Max(wallMin, alongMin);
                float to = Mathf.Min(wallMax, alongMax);
                if (to - from > lineTolerance) spans.Add(new Span(from, to));
            }
            return spans;
        }

        /// <summary>MV-899: the area a deck id belongs to, per the <c>"&lt;areaId&gt;_deck..."</c>
        /// convention every world config's own decks author (verified against all three shipped
        /// configs). Falls back to the whole id for anything that doesn't match — a bridge deck (e.g.
        /// <c>"b1"</c>) never collides with a real area id this way, so it simply never matches any
        /// area's own decks, exactly as it should (a bridge's own ends already open via
        /// <see cref="DeckMouthWalls"/>, never via this path).</summary>
        private static string DeckAreaPrefix(string deckId)
        {
            int idx = deckId.IndexOf("_deck", System.StringComparison.Ordinal);
            return idx >= 0 ? deckId.Substring(0, idx) : deckId;
        }

        /// <summary>MV-852 — a walled deck's parapet, replacing the ordinary open edge band/beam on
        /// every non-mouth wall: the SAME <see cref="StormdrainKit.BuildHazardBanding"/> visual, just
        /// <see cref="DeckParapetHeight"/> tall instead of <see cref="DeckEdgeBandHeight"/>, plus a
        /// separate, coincident, invisible box that keeps its default (non-stripped) collider — the one
        /// thing every other deck-edge primitive in this file deliberately strips. Never assigned to
        /// <see cref="CoverLayer"/>, so it blocks Max/robots (ordinary <c>CharacterController.Move</c>
        /// collision, layer-agnostic) while every projectile in the game passes straight through it.
        ///
        /// MV-899: <paramref name="holes"/> generalises MV-859's single gate-doorway opening to any
        /// number of spans to leave open — a gate's own span, another deck abutting this edge (see
        /// <see cref="AbuttingDeckSpans"/>), or both at once. Empty holes builds one continuous parapet,
        /// exactly as before.</summary>
        private static void BuildDeckParapetOpenAt(MapData map, Transform root, List<GameObject> staticGeometry, MapEntity deck, Wall wall, float topY,
            List<Span> holes, Dictionary<Renderer, List<string>> rendererZones)
        {
            bool alongX = wall == Wall.N || wall == Wall.S;
            float halfW = deck.width * 0.5f, halfD = deck.depth * 0.5f;
            float wallMin = alongX ? deck.x - halfW : deck.z - halfD;
            float wallMax = alongX ? deck.x + halfW : deck.z + halfD;
            float fixedCoord = wall switch
            {
                Wall.N => deck.z + halfD,
                Wall.S => deck.z - halfD,
                Wall.E => deck.x + halfW,
                _ => deck.x - halfW, // W
            };
            float centerY = topY + DeckParapetHeight * 0.5f;

            if (holes.Count == 0)
            {
                BuildParapetSpan(map, root, staticGeometry, deck, wall, alongX, fixedCoord, centerY, wallMin, wallMax, 0, rendererZones);
                return;
            }

            holes.Sort((a, b) => a.Min.CompareTo(b.Min));
            float cursor = wallMin;
            int index = 0;
            foreach (Span hole in holes)
            {
                float from = cursor, to = Mathf.Min(hole.Min, wallMax);
                if (to - from > 0.05f)
                    BuildParapetSpan(map, root, staticGeometry, deck, wall, alongX, fixedCoord, centerY, from, to, ++index, rendererZones);
                cursor = Mathf.Max(cursor, hole.Max);
            }
            if (wallMax - cursor > 0.05f)
                BuildParapetSpan(map, root, staticGeometry, deck, wall, alongX, fixedCoord, centerY, cursor, wallMax, ++index, rendererZones);
        }

        /// <summary>MV-859: does a <c>[DECK]</c> gate's own doorway meet this deck's edge on
        /// <paramref name="wall"/>? <see cref="MapGeometry.Doorway"/> is still used to CONFIRM which
        /// link/gate belongs on this wall (same resolution <see cref="MapGeometry.Walls"/> itself uses),
        /// but MV-919: its own hole is centred and sized against the two AREAS' full shared wall — for a
        /// floor-level gate that IS the deck's own edge, but a deck's edge is only a narrow slice of that
        /// wall (World 2's decks sit at one end of a much taller area rect), so trusting that hole
        /// verbatim could leave it straddling the deck's own bounds: mostly outside them at one end
        /// (wasted) and short of covering the doorway's own reach at the other, leaving a stray sliver of
        /// parapet neither the doorway nor the deck's own genuine edge needs (World 2's a15/a10/a11/a12/a16
        /// gate joins, confirmed on the live build - see the MV-919 Jira comment for the measured before/
        /// after). The fix re-centres the SAME authored doorway width on the gate's own resolved
        /// position, clamped into THIS deck's own span — never wider than the deck's own edge, and never
        /// escaping it — so the opening is always exactly what the gate needs and nothing the deck's own
        /// edge doesn't already own.</summary>
        private static bool TryDeckGateSpan(MapData map, MapEntity deck, Wall wall, out Span span)
        {
            span = default;
            if (map.links == null) return false;

            bool wallAlongX = wall == Wall.N || wall == Wall.S;
            float halfW = deck.width * 0.5f, halfD = deck.depth * 0.5f;
            float wallCoord = wall switch
            {
                Wall.N => deck.z + halfD,
                Wall.S => deck.z - halfD,
                Wall.E => deck.x + halfW,
                _ => deck.x - halfW, // W
            };
            float spanMin = wallAlongX ? deck.x - halfW : deck.z - halfD;
            float spanMax = wallAlongX ? deck.x + halfW : deck.z + halfD;

            foreach (MapLink link in map.links)
            {
                if (link == null) continue;
                MapEntity gate = map.Entity(link.gate);
                if (gate == null || gate.Kind != EntityKind.AreaGate || gate.level <= 0) continue;
                if (!MapGeometry.Doorway(map, link, out bool runsAlongX, out float coord, out Span hole)) continue;
                if (runsAlongX != wallAlongX || Mathf.Abs(coord - wallCoord) > 0.05f) continue;

                // The hole must actually fall along THIS deck's own span on the wall, not some other
                // gate sharing the same infinite line elsewhere in the level.
                if (hole.Max <= spanMin + 0.05f || hole.Min >= spanMax - 0.05f) continue;

                float gateCoord = wallAlongX ? gate.x : gate.z;
                float half = (link.doorway > 0f ? Mathf.Min(link.doorway, spanMax - spanMin) : spanMax - spanMin) * 0.5f;
                float centre = Mathf.Clamp(gateCoord, spanMin + half, spanMax - half);
                span = new Span(centre - half, centre + half);
                return true;
            }
            return false;
        }

        /// <summary>One stretch of a parapet (MV-859, generalised MV-899 by <see cref="BuildDeckParapetOpenAt"/>)
        /// — the same visual/collider pairing whether it is the single continuous run covering a whole
        /// edge or one piece either side of a hole, just clipped to <paramref name="from"/>..
        /// <paramref name="to"/>. A non-positive length means a hole reaches (or overruns) this end, so
        /// there is nothing left of this stretch to build.</summary>
        private static void BuildParapetSpan(MapData map, Transform root, List<GameObject> staticGeometry, MapEntity deck, Wall wall, bool alongX, float fixedCoord,
            float centerY, float from, float to, int index, Dictionary<Renderer, List<string>> rendererZones)
        {
            float length = to - from;
            if (length <= 0.05f) return;

            float mid = (from + to) * 0.5f;
            Vector3 centre = alongX ? new Vector3(mid, centerY, fixedCoord) : new Vector3(fixedCoord, centerY, mid);

            GameObject visual = StormdrainKit.BuildHazardBanding(root, centre, length, DeckParapetHeight, alongX, DeckParapetThickness);
            visual.name = $"{deck.id}_parapet_{wall}_{index}";
            AddStatic(map, visual, staticGeometry, rendererZones);

            Vector3 blockerSize = alongX
                ? new Vector3(length, DeckParapetHeight, DeckParapetThickness)
                : new Vector3(DeckParapetThickness, DeckParapetHeight, length);
            GameObject blocker = Spawn(root, $"{deck.id}_parapet_{wall}_{index}_collider", PrimitiveType.Cube, centre, blockerSize);
            foreach (Renderer r in blocker.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        }

        /// <summary>A visible structural beam hung off each deck edge (MV-821 change 2) — built entirely
        /// outside the deck's own horizontal footprint (pushed outward by half its own thickness), so it
        /// reads as a beam bolted to the walkway's edge rather than as infill closing the open space
        /// underneath.</summary>
        private static void BuildDeckEdgeBeam(MapData map, Transform root, List<GameObject> staticGeometry, MapEntity deck, Wall wall, float topY,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            float halfW = deck.width * 0.5f, halfD = deck.depth * 0.5f;
            float underside = topY - MapGeometry.DeckThickness;
            float beamCenterY = underside - DeckEdgeBeamDepth * 0.5f;
            float outward = DeckEdgeBeamThickness * 0.5f;
            Vector3 center;
            Vector3 size;
            switch (wall)
            {
                case Wall.N:
                    center = new Vector3(deck.x, beamCenterY, deck.z + halfD + outward);
                    size = new Vector3(deck.width, DeckEdgeBeamDepth, DeckEdgeBeamThickness);
                    break;
                case Wall.S:
                    center = new Vector3(deck.x, beamCenterY, deck.z - halfD - outward);
                    size = new Vector3(deck.width, DeckEdgeBeamDepth, DeckEdgeBeamThickness);
                    break;
                case Wall.E:
                    center = new Vector3(deck.x + halfW + outward, beamCenterY, deck.z);
                    size = new Vector3(DeckEdgeBeamThickness, DeckEdgeBeamDepth, deck.depth);
                    break;
                default: // Wall.W
                    center = new Vector3(deck.x - halfW - outward, beamCenterY, deck.z);
                    size = new Vector3(DeckEdgeBeamThickness, DeckEdgeBeamDepth, deck.depth);
                    break;
            }

            AddStatic(map, StormdrainKit.Box(root, $"{deck.id}_beam_{wall}", center, size, DeckGrateColor, SurfaceKind.Metal), staticGeometry, rendererZones);
        }

        /// <summary>Support posts at every corner and at no more than <see cref="DeckPostSpacing"/>
        /// along each edge (MV-821 change 2), floor to slab underside — the only thing built in the open
        /// space under a deck, so that space still reads as visibly open between them. Corners are added
        /// once each (two edges would otherwise both claim the same corner point).</summary>
        private static void BuildDeckPosts(MapData map, Transform root, List<GameObject> staticGeometry, MapEntity deck, float topY,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            float halfW = deck.width * 0.5f, halfD = deck.depth * 0.5f;
            float underside = topY - MapGeometry.DeckThickness;
            float postHeight = Mathf.Max(0.01f, underside);
            float postCenterY = postHeight * 0.5f;

            var seen = new HashSet<Vector2Int>();
            var posts = new List<Vector2>();

            void Add(float x, float z)
            {
                var key = new Vector2Int(Mathf.RoundToInt(x * 100f), Mathf.RoundToInt(z * 100f));
                if (seen.Add(key)) posts.Add(new Vector2(x, z));
            }

            Add(deck.x - halfW, deck.z - halfD);
            Add(deck.x + halfW, deck.z - halfD);
            Add(deck.x + halfW, deck.z + halfD);
            Add(deck.x - halfW, deck.z + halfD);

            AddEdgePosts(Add, deck.x - halfW, deck.x + halfW, deck.z - halfD, alongX: true);
            AddEdgePosts(Add, deck.x - halfW, deck.x + halfW, deck.z + halfD, alongX: true);
            AddEdgePosts(Add, deck.z - halfD, deck.z + halfD, deck.x - halfW, alongX: false);
            AddEdgePosts(Add, deck.z - halfD, deck.z + halfD, deck.x + halfW, alongX: false);

            for (int i = 0; i < posts.Count; i++)
            {
                Vector3 center = new Vector3(posts[i].x, postCenterY, posts[i].y);
                AddStatic(map, StormdrainKit.Box(root, $"{deck.id}_post{i}", center,
                    new Vector3(DeckPostSize, postHeight, DeckPostSize), DeckGrateColor, SurfaceKind.Metal), staticGeometry, rendererZones);
            }
        }

        /// <summary>Interior posts along one edge, spaced no more than <see cref="DeckPostSpacing"/>
        /// apart — the corners themselves are added separately by the caller.</summary>
        private static void AddEdgePosts(System.Action<float, float> add, float from, float to, float fixedCoord, bool alongX)
        {
            float length = to - from;
            int intervals = Mathf.Max(1, Mathf.CeilToInt(length / DeckPostSpacing));
            for (int i = 1; i < intervals; i++)
            {
                float t = from + length * i / (float)intervals;
                if (alongX) add(t, fixedCoord); else add(fixedCoord, t);
            }
        }

        /// <summary>The ground under a deck's footprint reads as covered floor, not empty space (MV-821
        /// change 3): a thin decal, proud of the floor by a hair, tinted <see cref="DeckShadowDarken"/>
        /// darker than this world's own resolved ground tone.</summary>
        private static void BuildDeckGroundShadow(MapData map, Transform root, List<GameObject> staticGeometry, MapEntity deck,
            float topY, Dictionary<Renderer, List<string>> rendererZones)
        {
            Color ground = MaterialLibrary.Palette.GroundBase;
            Color tone = new Color(ground.r * (1f - DeckShadowDarken), ground.g * (1f - DeckShadowDarken),
                                    ground.b * (1f - DeckShadowDarken), 1f);

            float centerY = DeckShadowProud + DeckShadowThickness * 0.5f;
            GameObject shadow = Spawn(root, $"{deck.id}_ground_shadow", PrimitiveType.Cube,
                new Vector3(deck.x, centerY, deck.z), new Vector3(deck.width, DeckShadowThickness, deck.depth));
            StripCollider(shadow);
            Tint(shadow, MaterialLibrary.Tinted(SurfaceKind.Ground, tone));
            shadow.isStatic = true;
            AddStatic(shadow, staticGeometry);

            // MV-887: tagged at the DECK's own height, not the shadow's own near-floor Y — an open
            // (unwalled) deck lets Max look straight down through its edge at this patch (that is the
            // whole point of MV-821's open-walkway redesign), so it must gate with the deck above it,
            // not with whatever floor zone happens to sit underneath.
            Renderer shadowRenderer = shadow.GetComponent<Renderer>();
            if (shadowRenderer != null) TagRendererAt(map, shadowRenderer, new Vector3(deck.x, topY, deck.z), rendererZones);
        }

        /// <summary>A ramp's walkable slope (MV-692) — one box, tilted so its top face runs continuously
        /// from the floor to the deck it climbs to; Unity's own <c>CharacterController</c> slope-climb
        /// walks it without any code change on either mover's side.</summary>
        private static GameObject BuildRamp(MapData map, Transform root, MapEntity e)
        {
            RampSlab slab = default;
            bool found = false;
            foreach (RampSlab r in MapGeometry.Ramps(map))
                if (r.Id == e.id) { slab = r; found = true; break; }
            if (!found) return null; // no recognised facing — MapValidation should never let this through

            Vector3 bottom = slab.BottomCenter, top = slab.TopCenter;
            Vector3 mid = (bottom + top) * 0.5f;
            Vector3 along = top - bottom;
            float slopeLength = along.magnitude;
            Quaternion rot = along.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(along.normalized, Vector3.up)
                : Quaternion.identity;

            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = e.id;
            body.transform.SetParent(root, false);
            body.transform.localPosition = mid;
            body.transform.localRotation = rot;
            ApplyBevelledBoxMesh(body, new Vector3(slab.Width, RampThickness, slopeLength));
            Tint(body, MaterialLibrary.Tinted(SurfaceKind.Metal, DeckGrateColor));
            body.isStatic = true;
            return body;
        }

        /// <summary>MV-829: a locked hatch is a barrier standing across the ramp head it guards, not a
        /// flat panel lying on the deck — the old 0.3 m-thick slab a locked <see cref="AreaGate"/> still
        /// left walkable, the bug this ticket's own observation names. Built exactly like a wall gate
        /// mechanically (<see cref="BuildAreaGate"/>: its own HP, breakable by sustained primary fire,
        /// opens on destruction, <see cref="AreaGate.ForceOpen"/> for a condition), standing on TOP of
        /// the deck surface (<see cref="MapEntity.height"/> is that resolved Y — <see cref="WorldMapLoader"/>'s
        /// own doc comment on the field) instead of upright in a floor wall, at the map's own
        /// <see cref="MapData.wallHeight"/> so <c>WorldRunner.RefreshGateLocks</c>'s hatch loop and every
        /// wall gate agree on how tall "blocks Max" is.
        ///
        /// <see cref="AreaGate.StartHingeSwing"/> always pivots on local X — exactly like
        /// <see cref="BuildAreaGate"/>'s E/W-wall case, a hatch whose authored SPAN runs along Z (its
        /// depth bigger than its width — every hatch but a6's two) has to be built rotated 90° so the
        /// hinge pivots on the real span, not the 1 m-deep approach edge.</summary>
        private static void BuildHatch(MapData map, MapEntity e, Transform root, MapBuild built)
        {
            bool spansAlongX = e.width >= e.depth;
            float span = spansAlongX ? e.width : e.depth;
            float thickness = spansAlongX ? e.depth : e.width;

            float baseY = e.height; // the deck's own resolved surface height, not a size — see doc above
            var center = new Vector3(e.x, baseY + map.wallHeight * 0.5f, e.z);

            GameObject body = Spawn(root, e.id, PrimitiveType.Cube, center,
                new Vector3(span, map.wallHeight, thickness));
            if (!spansAlongX) body.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);

            Tint(body, MaterialLibrary.Tinted(SurfaceKind.Metal, DeckGrateColor));
            MarkDiscoverable(body);
            body.AddComponent<AreaGate>(); // Locked defaults false — WorldRunner.RefreshGateLocks sets it from opensWith

            built.Actors[e.id] = body;
        }

        private static void StripCollider(GameObject go)
        {
            var collider = go.GetComponent<Collider>();
            if (collider != null) Object.DestroyImmediate(collider);
        }

        private static void Tint(GameObject go, Material material)
        {
            if (material == null) return;
            var renderer = go.GetComponent<Renderer>();
            if (renderer != null) renderer.sharedMaterial = material;
            if (go.GetComponent<KeepsOwnMaterial>() == null) go.AddComponent<KeepsOwnMaterial>();
        }

        public static CoverPiece BuildCover(Transform root, MapEntity e)
        {
            ArenaCover cover = e.ToCover();

            // The cylinder mesh is 2 units tall, so half its height goes into the Y scale.
            Vector3 scale = cover.Shape == CoverShape.Cylinder
                ? new Vector3(cover.Size.x, cover.Size.y * 0.5f, cover.Size.z)
                : cover.Size;

            // MV-882: the "ambience layer sways this" reasoning this comment used to give for leaving
            // cover isStatic-false is stale — AmbienceVfx's old prop-sway pass was deleted outright by
            // YT-78 (its own doc comment: it had swayed nothing since YT-75, every kit prop already
            // being static). Cover batches with the floor/walls now (see BuildProps); isStatic itself
            // was never load-bearing for that either way — see the ticket's own diagnosis that it
            // never produced batching on its own.
            GameObject body = Spawn(root, e.id,
                cover.Shape == CoverShape.Cylinder ? PrimitiveType.Cylinder : PrimitiveType.Cube,
                cover.Center, scale);

            // MV-778: cylinders (hedges) are untouched — only the box shape gets a chamfered mesh.
            if (cover.Shape == CoverShape.Wedge)
                ApplyWedge(body, cover); // MV-1412
            else if (cover.Shape != CoverShape.Cylinder)
                ApplyBevelledBoxMesh(body, scale);

            // This is the line that turns a prop from scenery into a mechanic (YT-83) — except for a
            // hedge row (MV-400), a pipe barrier (MV-863, Lee's decision 2026-09-17), or anything
            // authored with an explicit see-through CoverKind (MV-917): all three keep blocking a
            // footstep (the collider Spawn() just built is untouched) while stopping blocking a
            // sight-line or a shot, so they are left off the Cover layer. LineOfSight, WaterBlaster's
            // spray and HomingMissile all cast against CoverLayer.Mask, so skipping the assign here is
            // the single point that makes robots see, and shoot, straight through a plant row, a pipe
            // run, or any piece authored see-through.
            //
            // MV-917 ORs its explicit cover.Kind check onto the existing dressing check rather than
            // replacing it: world2_config.json's 29 shipped "pipe" pieces carry no coverKind yet (that
            // data lands separately, in the design workbook re-author) and CoverKind defaults to Solid,
            // so replacing the dressing check outright would silently revert those pieces to blocking
            // sight and shots — undoing the MV-863 decision by accident, exactly what MV-917's own
            // schema default is meant to prevent.
            if (cover.Kind != CoverKind.SeeThrough
                && cover.Dressing != CoverDressing.Hedge && cover.Dressing != CoverDressing.Pipe)
                CoverLayer.Assign(body);

            // MV-1501: a low prop (solid, indestructible, < 1 m) does not block a robot body; every
            // other piece - destructible, hedge, pipe, see-through, tall solid - is robot-proof.
            Collider bodyCollider = body.GetComponent<Collider>();
            if (RobotProofCover.IsLowProp(cover.Kind, cover.Dressing, cover.Size.y, e.hp))
                RobotProofCover.RegisterLow(bodyCollider);
            else
                RobotProofCover.RegisterProof(bodyCollider);

            return new CoverPiece(cover, body);
        }

        /// <summary>Put the actors where the map says they stand: adopt the one-of ones, build the
        /// factories and bosses. An adopted actor's Y is left alone — the map authors a floor plan, not
        /// heights — while a built one gets a Y from its own body, so it can never be authored
        /// half-buried.</summary>
        private static void PlaceActors(MapData map, Transform root, MapBuild built,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            foreach (MapEntity e in map.entities)
            {
                if (e == null) continue;

                switch (e.Kind)
                {
                    case EntityKind.PlayerSpawn:
                        Adopt(e, built, GameObject.FindGameObjectWithTag("Player"));
                        break;

                    case EntityKind.Factory:
                        built.Factories.Add(BuildFactory(map, e, root, built, rendererZones));
                        break;

                    case EntityKind.Replicator:
                        built.Replicators.Add(BuildReplicator(map, e, root, built, rendererZones));
                        break;

                    case EntityKind.Cradle:
                        built.Cradles.Add(BuildCradle(map, e, root, built, rendererZones));
                        break;

                    case EntityKind.AreaGate:
                        BuildAreaGate(map, e, root, built);
                        break;

                    case EntityKind.Gate:
                        GameObject gate = MarkDiscoverable(Adopt(e, built, Find<SubZoneGate>()));
                        // A gate is exactly as wide as the doorway it fills, plus the wall it seals
                        // against each side. Its width is NOT authored — it is read off the link, so a
                        // widened doorway can never leave a gap beside its gate.
                        if (gate != null)
                        {
                            gate.transform.localScale = new Vector3(SealWidth(map, e), e.height, e.depth);

                            // A shut gate stops sight, not just footsteps (YT-107). The walls around
                            // it already block (Box(blocksSight: true)), but the gate filling the
                            // doorway did not — so the boss could be discovered straight through a
                            // door that has never been opened, and a robot could watch Max through it.
                            // Nothing has to close this again: SubZoneGate.Open disables its collider
                            // the instant it starts sinking, so the sight-line opens with the gate.
                            CoverLayer.Assign(gate);

                            // Robots must not be routed at (and grind on) a gate that is still shut
                            // (MV-364, same reasoning as BuildAreaGate below) — this is what tells
                            // EnemyNavigation which live SubZoneGate a link's "gate" id actually points
                            // to, so a shut one counts as impassable instead of reading as open.
                            EnemyNavigation.RegisterGate(e.id, gate.GetComponent<SubZoneGate>(), map);
                        }
                        break;

                    case EntityKind.Boss:
                        built.Bosses.Add(BuildBoss(map, e, root, built, rendererZones));
                        break;

                    case EntityKind.Pylon:
                        built.Pylons.Add(BuildPylon(map, e, root, built, rendererZones));
                        break;

                    case EntityKind.Canister:
                        built.Canisters.Add(BuildCanister(map, e, root, built, rendererZones));
                        break;

                    case EntityKind.Airlock:
                        built.Airlocks.Add(BuildAirlock(map, e, root, built, rendererZones));
                        break;

                    case EntityKind.Challenge:
                        built.Challenges.Add(BuildChallenge(map, e, root, built, rendererZones));
                        break;

                    case EntityKind.RepairBay:
                        built.RepairBays.Add(BuildRepairBay(map, e, root, built, rendererZones));
                        break;

                    case EntityKind.Vault:
                        built.Vaults.Add(BuildVault(map, e, root, built, rendererZones));
                        break;

                    case EntityKind.PartsCache:
                        built.PartsCaches.Add(BuildPartsCache(map, e, root, built, rendererZones));
                        break;

                    case EntityKind.ZeroPointPlinth:
                        // MV-1606: only while e_zp is not owned - a replay that already has it gets no duplicate.
                        if (!MaxWorlds.Weapons.RigState.IsOwned(MaxWorlds.Weapons.ZeroPointTuning.NodeId))
                        {
                            var plinthGo = new GameObject(e.id);
                            plinthGo.transform.SetParent(root, false);
                            plinthGo.transform.position = e.GroundedCenter - new Vector3(0f, e.height * 0.5f, 0f);
                            var plinth = plinthGo.AddComponent<ZeroPointPlinth>();
                            plinth.Build();
                            TagStatic(map, plinthGo, rendererZones);
                            built.ZeroPointPlinths.Add(plinth);
                        }
                        break;
                }
            }
        }

        /// <summary>MV-1193: seed <see cref="BossCensus"/> with each area's AUTHORED boss count, counted
        /// straight off <paramref name="map"/>'s own entity list rather than threading a
        /// <see cref="MaxWorlds.Arena.WorldConfig"/> through <see cref="Build"/> — every authored
        /// <c>WorldArea.Bosses()</c> entry became exactly one <see cref="EntityKind.Boss"/> entity by the
        /// time <see cref="WorldMapLoader"/> finished, so counting those per resolved area is the same
        /// number with no second data source to keep in sync. This is what lets
        /// <see cref="BossCensus.ReportDefeated"/> tell "every boss here has died" from "no REGISTERED
        /// boss is alive" — the two read as the same question only by coincidence until a second boss in
        /// one area (World 1's a20, a30) stays Dormant, never <see cref="BossCensus.Register"/>-ed, while
        /// its sibling wakes, fights and dies (Lee, device, 15 Oct: a30's second Big Bermuda never woke,
        /// no orb, exit stays LOCKED). Called AFTER <see cref="PlaceActors"/> (so every boss entity has
        /// already been placed to read a position from) and after this method's own
        /// <see cref="BossCensus.Reset"/> above (so a seed here is never the one that gets wiped).</summary>
        private static void SeedBossAuthoredCounts(MapData map)
        {
            var countByArea = new Dictionary<int, int>(4);
            foreach (MapEntity e in map.entities)
            {
                if (e == null || e.Kind != EntityKind.Boss) continue;
                MapZone zone = map.ZoneAt(e.x, e.z);
                int areaIndex = zone != null ? AreaAccumulationDirector.AreaIndexOf(zone.id) : 0;
                countByArea[areaIndex] = countByArea.TryGetValue(areaIndex, out int c) ? c + 1 : 1;
            }
            foreach (KeyValuePair<int, int> kv in countByArea)
                BossCensus.SeedAuthoredCount(kv.Key, kv.Value);
        }

        /// <summary>
        /// Say that this landmark has to be found before the map will admit it exists (YT-107).
        ///
        /// Here rather than in each landmark's own Awake because THIS is the code that knows what
        /// kind of thing it is placing — the boss and the gate are adopted from the scene, and asking
        /// them to mark themselves would mean a scene-authored gate quietly behaves differently from
        /// a map-authored one.
        /// </summary>
        private static GameObject MarkDiscoverable(GameObject landmark)
        {
            if (landmark != null && landmark.GetComponent<Discoverable>() == null)
                landmark.AddComponent<Discoverable>();
            return landmark;
        }

        /// <summary>
        /// A Mower Hutch, from data (YT-92). Every factory in every map is this one recipe, so a
        /// level's second factory cannot be a slightly different machine from its first.
        ///
        /// The body is built and SIZED first, and only then given its components, because
        /// <see cref="MowerHutch"/> reads its own scale in Awake to size a health bar in metres
        /// (YT-71) — and AddComponent runs that Awake there and then. Add the script to a
        /// default-sized cube and you get a bar built for a 1 m machine on a 3 m one.
        ///
        /// Nothing here sets a material. The body is damageable, so the rendering layer skins it as a
        /// Structure exactly as it skins the hutch the scene used to hold, and both directors leave a
        /// damageable renderer alone — which is what keeps a code-built factory off the magenta path.
        ///
        /// MV-683: also hands a mobile shed its own leash — the footprint of whichever zone it was
        /// authored inside, the same <c>map.ZoneAt(e.x, e.z).Footprint</c> convention <see cref="BuildBoss"/>
        /// already uses for a boss's wake area — so a static shed's <see cref="MowerHutch.TickMobility"/>
        /// (a permanent no-op for it) never even reads the field.
        /// </summary>
        private static MowerHutch BuildFactory(MapData map, MapEntity e, Transform root, MapBuild built,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            GameObject body = Spawn(root, e.id, PrimitiveType.Cube, e.GroundedCenter, e.Size);

            // Before the hutch, not after: MowerHutch.Awake runs inside the AddComponent below and
            // asks whether it has been found yet, so that the name badge and the glowing core are
            // never built visible and hidden a frame later. A one-frame flash of "MOWER HUTCH" on
            // the horizon is exactly the telegraph this ticket exists to remove.
            MarkDiscoverable(body);

            // MV-548 (shed roadmap stage 3): a mobile shed pursues Max via the same
            // CharacterController.SafeMove pattern Big Bermuda uses (MV-386) — one physical shape only,
            // so the primitive's stray BoxCollider is stripped first, exactly as BuildBoss does below.
            // A static shed (the default) is untouched — it keeps the plain BoxCollider it always had.
            if (e.mobile)
            {
                var stray = body.GetComponent<BoxCollider>();
                if (stray != null) Object.DestroyImmediate(stray);

                // MV-1021: body is active (Spawn() makes it so), and AddComponent<CharacterController>
                // on an active GameObject creates the native PhysX controller synchronously. Deactivate
                // first so the add itself is always safe, then only bring the body back active once the
                // resolved transform+size is checked — an authored shed's own e.GroundedCenter/e.Size are
                // level data (never rejected — see CLAUDE.md's "authored level data is authority"), but
                // the WORLD-scaled size this controller resolves to is a runtime PhysX invariant, not a
                // content rule, so refusing an impossible one is this guard's job either way.
                bool wasActive = body.activeSelf;
                body.SetActive(false);
                CharacterController cc = body.AddComponent<CharacterController>();
                // LOCAL (unscaled) unit-cube extents, exactly like BigBermudaBoss.FitColliderToRenderedBody
                // — CharacterController.height/radius/center are in local space and Unity scales them by
                // transform.lossyScale automatically. Passing e.Size (already world-space) here would
                // double-scale into an oversized, geometrically invalid capsule (2*radius > height).
                cc.center = Vector3.zero;
                cc.height = 1f;
                cc.radius = 0.5f;

                if (CharacterControllerSafety.CanCreate(body.transform, cc, out string mobileReason))
                {
                    body.SetActive(wasActive);
                }
                else
                {
                    // The shed itself must still render and take damage — only the CONTROLLER (and with
                    // it, TickMobility) is refused. Left disabled forever: nothing else in this project
                    // ever flips a shed's own CharacterController back on.
                    cc.enabled = false;
                    CharacterControllerSafety.LogRefusal("MapRuntime.BuildFactory", body.name,
                        mobileReason, body.transform.position, body.transform.lossyScale);
                    body.SetActive(wasActive);
                }
            }

            // RequireComponent brings the EnemySpawner with it — the factory's mouth is part of what a
            // factory IS, not something a scene has to remember to bolt on.
            var hutch = body.AddComponent<MowerHutch>();
            if (e.mobile)
            {
                hutch.ConfigureMobility(true);
                MapZone zone = map.ZoneAt(e.x, e.z);
                if (zone != null) hutch.SetAreaFootprint(zone.Footprint);

                // MV-1022: a mobile shed's own EnemySpawner.Bodies() container must not ride on the
                // shed's moving body — see ConfigureMobileRobotsRoot's own doc for why. root is this
                // map's own static build root (never moves, unscaled), the same one this shed's own body
                // was just spawned under above.
                EnemySpawner mobileSpawner = body.GetComponent<EnemySpawner>();
                if (mobileSpawner != null) mobileSpawner.ConfigureMobileRobotsRoot(root);
            }

            ProductionFor(map, e, out DeviceProduction shedProd, out int shedArea, out int shedAreas);
            body.GetComponent<EnemySpawner>().SetProduction(shedProd, shedArea, shedAreas);   // MV-1683
            ThreatFor(map, e, ToughnessClass.Shed, out float threatHealth, out float gunHealth, out float threatDamage);
            hutch.SetThreatHealth(threatHealth);   // MV-1671
            BuildShedFittings(body, e, hutch, gunHealth, threatDamage);

            // MV-972: the shed's own body renderer plus every fitting riding on it (fittings are
            // parented to this same body, above) — tagged by resolved position exactly like any other
            // static prop, so the area gate can hide a shed the same way it already hides cover/props.
            // A mobile shed never leaves its own zone's footprint (SetAreaFootprint above leashes it),
            // so a one-time tag at build time is correct for it too, not just a static shed.
            TagStatic(map, body, rendererZones);

            built.Actors[e.id] = body;
            return hutch;
        }

        /// <summary>Roof-corner weapon fittings (MV-547, shed roadmap stage 2) — up to 4 small,
        /// independently destroyable turrets riding on this shed. Parented to the shed's own body, so a
        /// mobile shed's <see cref="MowerHutch.MoveBody"/> carries them along for free, with no separate
        /// motion code of their own. World position is set BEFORE parenting (<c>worldPositionStays: true</c>)
        /// so the corner offsets below are in plain metres regardless of the body's own
        /// <see cref="MapEntity.Size"/> scale — the same trap <see cref="MowerHutch.BuildHealthBar"/>'s
        /// own "cancel the parent's scale" comment documents.</summary>
        private static readonly Vector2[] FittingCornerSigns =
        {
            new Vector2(-1f, -1f), new Vector2(1f, -1f), new Vector2(1f, 1f), new Vector2(-1f, 1f),
        };

        private const float FittingInset = 0.85f;   // fraction of the half-extent, so a corner turret doesn't overhang
        private const float FittingSize = 0.5f;     // a small turret, not a shed-sized object

        // MV-1058: the collider has to cover ShedTurretRig's own dome (built in real metres, independent
        // of FittingSize) so a turret this prominent is as easy to hit as it now looks. The host's own
        // localScale is FittingSize, so the BoxCollider's LOCAL size has to be the world coverage divided
        // back out by that scale, or Unity would shrink it to FittingSize again.
        // MV-1072: the rig shrank its dome from Ø 0.86 m to Ø 0.45 m — shrunk to match, with the same
        // "a little margin over the dome" slack MV-1058 left (0.95 / 0.86 ~= 1.10x there; 0.6 / 0.45 ~= 1.33x
        // here, since the smaller dome needs proportionally more margin to stay as easy to hit).
        private const float FittingColliderCoverage = 0.6f; // world metres, >= the dome's 0.45 m diameter

        // MV-1547: a Replicator's (World 2 replicators, City relays) mount points - its two REAR top
        // corners (local +z; the IN lane / OUT hatch sits on local -z, see Replicator.HatchOutwardNormal),
        // so the fittings never sit over the IN lane, the OUT pad or a relay's beam-down aperture.
        private static readonly Vector2[] ReplicatorFittingCornerSigns =
        {
            new Vector2(-1f, 1f), new Vector2(1f, 1f),
        };

        /// <summary>MV-1662: the area-threat health / damage multipliers for the area the entity stands in (1, 1 when the map has
        /// no resolved world or the entity sits in no area).</summary>
        private static void ThreatFor(MapData map, MapEntity e, ToughnessClass cls, out float hp, out float gunHp, out float damageMult)
        {
            hp = gunHp = 0f; damageMult = 1f;   // MV-1671: 0 hp = keep the authored health
            if (map == null || map.worldIndex < 0) return;
            MapZone zone = map.ZoneAt(e.x, e.z);
            int area = zone != null ? AreaAccumulationDirector.AreaIndexOf(zone.id) : 0;
            if (area < 1) return;
            hp = AreaThreat.TargetHealth(map.worldIndex, area, cls);
            gunHp = AreaThreat.TargetHealth(map.worldIndex, area, ToughnessClass.Gun);
            damageMult = AreaThreat.DamageMultiplier(map.worldIndex, area);
        }

        /// <summary>MV-1683: the world's device production table, the area the entity stands in, and the world's area count
        /// (defaults, area 1 of 1, when the map has no resolved world).</summary>
        private static void ProductionFor(MapData map, MapEntity e, out DeviceProduction production, out int area, out int areaCount)
        {
            production = null; area = 1; areaCount = 1;
            if (map == null || map.worldIndex < 0) return;
            production = AreaThreat.ProductionFor(map.worldIndex, out int n);
            if (n >= 1) areaCount = n;
            MapZone zone = map.ZoneAt(e.x, e.z);
            int a = zone != null ? AreaAccumulationDirector.AreaIndexOf(zone.id) : 0;
            if (a >= 1) area = a;
        }

        private static void BuildShedFittings(GameObject body, MapEntity e, IDamageable hutch, float threatHealth = 0f, float threatDamage = 1f)
        {
            ShedFittingKind kind = ShedFittingKindEnums.Parse(e.fittingKind);
            if (kind == ShedFittingKind.None) return;

            bool rep = hutch is Replicator;
            Vector2[] signs = rep ? ReplicatorFittingCornerSigns : FittingCornerSigns;
            Quaternion rot = rep ? body.transform.rotation : Quaternion.identity;
            int count = Mathf.Clamp(e.fittingCount, 0, signs.Length);
            Vector3 center = body.transform.position;
            // MV-1547: a Replicator's collider must stay inside its own 2 m footprint (Ø 0.6 m box centred
            // 0.7 m out = 1.0 m edge), or it overhangs into the robot queue/lane of a neighbouring machine.
            float inset = hutch is Replicator ? 0.7f : FittingInset;
            float halfW = e.width * 0.5f * inset;
            float halfD = e.depth * 0.5f * inset;
            float roofY = center.y + e.height * 0.5f + FittingSize * 0.5f;

            for (int i = 0; i < count; i++)
            {
                Vector2 sign = signs[i];

                // MV-1058: every kind now gets ShedTurretRig's generated-mesh body (built inside
                // ShedFitting.Bind) riding on a bare collider host — CreatePrimitive would leave a
                // stray Unity cube mesh/renderer behind the rig, exactly the primitive the ticket's
                // AC test asserts is gone, for all three kinds now (not just Missile, MV-913's old scope).
                var go = new GameObject();
                var collider = go.AddComponent<BoxCollider>();
                collider.size = Vector3.one * (FittingColliderCoverage / FittingSize);

                go.name = $"{e.id}_fitting{i + 1}";
                Vector3 offset = rot * new Vector3(sign.x * halfW, 0f, sign.y * halfD);
                go.transform.position = new Vector3(center.x + offset.x, roofY, center.z + offset.z);
                go.transform.localScale = Vector3.one * FittingSize;
                go.transform.SetParent(body.transform, worldPositionStays: true);

                var fitting = go.AddComponent<ShedFitting>();
                fitting.SetThreat(threatHealth, threatDamage);   // MV-1662: before Bind builds the health
                fitting.Bind(hutch, kind);
            }
        }

        /// <summary>
        /// A Replicator, from data (MV-706) — World 2's factory, built the same "one recipe, however
        /// many a level authors" way <see cref="BuildFactory"/> already builds a shed. RequireComponent
        /// brings the EnemySpawner with it; <see cref="Replicator.Configure"/> is called AFTER
        /// AddComponent (same ordering as <see cref="MowerHutch.ConfigureMobility"/>) so the box reads
        /// its own scale in Awake before anything else touches it.
        /// </summary>
        private static Replicator BuildReplicator(MapData map, MapEntity e, Transform root, MapBuild built,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            GameObject body = Spawn(root, e.id, PrimitiveType.Cube, e.GroundedCenter, e.Size);
            MarkDiscoverable(body);

            var replicator = body.AddComponent<Replicator>();
            replicator.Configure(e.capacity);
            ProductionFor(map, e, out DeviceProduction repProd, out int repArea, out int repAreas);
            replicator.SetProduction(repProd, repArea, repAreas);   // MV-1683
            replicator.SetFacing(e.facing); // MV-860: which side is the IN face, "S" = today's behaviour
            ThreatFor(map, e, ToughnessClass.Shed, out float threatHealth, out float gunHealth, out float threatDamage);
            replicator.SetThreatHealth(threatHealth);   // MV-1671
            BuildShedFittings(body, e, replicator, gunHealth, threatDamage); // MV-1547: corner guns, same tiers as a shed

            // MV-972: a Replicator never moves — tag it the same way BuildFactory now tags a shed.
            TagStatic(map, body, rendererZones);

            built.Actors[e.id] = body;
            return replicator;
        }

        /// <summary>
        /// A Parts Cache, from data (MV-1478) - the built cube is the solid collider (it blocks Max and shots like cover);
        /// <see cref="PartsCache"/> hides it and dresses the pod. Its area is the zone it stands in.
        /// </summary>
        private static PartsCache BuildPartsCache(MapData map, MapEntity e, Transform root, MapBuild built,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            GameObject body = Spawn(root, e.id, PrimitiveType.Cube, e.GroundedCenter, e.Size);
            MarkDiscoverable(body);

            MapZone zone = map.ZoneAt(e.x, e.z);
            int areaIndex = zone != null ? AreaAccumulationDirector.AreaIndexOf(zone.id) : 0;

            var cache = body.AddComponent<PartsCache>();
            cache.Configure(e.id, e.worldIndex, areaIndex);
            cache.Build();   // Awake does not run on AddComponent outside Play mode

            TagStatic(map, body, rendererZones);

            built.Actors[e.id] = body;
            return cache;
        }

        /// <summary>
        /// A City substation pylon, from data (MV-1294) — same "one recipe, however many a level
        /// authors" shape as <see cref="BuildReplicator"/>/<see cref="BuildCradle"/>. Built AFTER every
        /// shed/replicator/cradle/boss (<see cref="WorldMapLoader.TryLoad"/> appends pylons to the
        /// entity list last, for exactly this reason): <see cref="MapEntity.feeds"/> names a relay or
        /// boss entity id that must already be standing in <paramref name="built"/>.Actors for this
        /// pylon to find and feed its cable toward. A <c>feeds</c> id that resolves to nothing (typo, or
        /// a target not yet built) leaves the pylon with no cable rather than throwing — the same
        /// "forward compatible, never refuses to build" idiom <see cref="EntityKind.Unknown"/> already
        /// keeps for an unrecognised entity kind.
        /// </summary>
        private static Pylon BuildPylon(MapData map, MapEntity e, Transform root, MapBuild built,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            GameObject body = Spawn(root, e.id, PrimitiveType.Cube, e.GroundedCenter, e.Size);
            MarkDiscoverable(body);

            var pylon = body.AddComponent<Pylon>();
            pylon.SetId(e.id);
            pylon.Configure(e.feeds);
            pylon.SetAfter(e.after);
            if (e.linkedWindowSeconds > 0f) LinkedPylonWindow.Seconds = e.linkedWindowSeconds;
            if (e.driftSpeed > 0f) pylon.SetDrift(e.driftSpeed, e.driftAlongX, e.driftLo, e.driftHi, e.driftSign);
            pylon.SetWorldIndex(map.worldIndex);   // MV-1687: the world's signed-off prefab
            ThreatFor(map, e, ToughnessClass.Pylon, out float threatHealth, out float gunHealth, out float threatDamage);
            pylon.SetThreatHealth(threatHealth);   // MV-1671 / MV-1682 own toughness row
            BuildPylonGuns(body, e, pylon, gunHealth, threatDamage);

            if (!string.IsNullOrEmpty(e.feeds) && built.Actors.TryGetValue(e.feeds, out GameObject targetGo) && targetGo != null)
            {
                Vector3 tp = targetGo.transform.position;
                pylon.SetFeedTarget(targetGo.transform, CableRoute(map, e.id, e.x, e.z, tp.x, tp.z));
            }

            // A pylon never moves — tag it the same way BuildReplicator tags its own box. MV-1685: except a Reef pylon that drifts.
            if (!pylon.IsDrifting) TagStatic(map, body, rendererZones);

            built.Actors[e.id] = body;
            return pylon;
        }

        /// <summary>MV-1682: roof guns on a pylon, slots A (front left), B (front right), C (rear) - same stats and threat as shed guns.</summary>
        private static void BuildPylonGuns(GameObject body, MapEntity e, Pylon pylon, float gunHealth, float threatDamage)
        {
            if (e.pylonGuns == null) return;
            // MV-1687: the prefab's mounts are chosen by kind (A spiker, B laser, C missile), one mount per kind.
            var seen = new HashSet<ShedFittingKind>();
            var kinds = new List<ShedFittingKind>();
            for (int i = 0; i < e.pylonGuns.Length && i < 3; i++)
            {
                ShedFittingKind kind = ShedFittingKindEnums.Parse(e.pylonGuns[i]);
                if (kind != ShedFittingKind.None && seen.Add(kind)) kinds.Add(kind);
            }
            pylon.SetListedGuns(kinds);
            foreach (ShedFittingKind kind in kinds)
            {
                var go = new GameObject($"{e.id}_gun_{kind}");
                var collider = go.AddComponent<BoxCollider>();
                collider.size = Vector3.one * (FittingColliderCoverage / FittingSize);
                go.transform.position = body.transform.position;
                go.transform.localScale = Vector3.one * FittingSize;
                go.transform.SetParent(body.transform, worldPositionStays: true);
                var fitting = go.AddComponent<ShedFitting>();
                fitting.SetThreat(gunHealth, threatDamage);
                fitting.Bind(pylon, kind, buildVisual: false);   // only the prefab's gun shows
                pylon.AttachGun(fitting, kind);
            }
        }

        /// <summary>
        /// MV-1657: the cable polyline for a pylon at (<paramref name="sx"/>,<paramref name="sz"/>) feeding a target at
        /// (<paramref name="tx"/>,<paramref name="tz"/>). Null (= the classic same-area L) when both sit in the same
        /// area, or when no route exists (one warning naming the pylon; never throws). Otherwise: pylon, the centre of
        /// every doorway on the shortest area-to-area path over <see cref="MapData.links"/>, target - each leg an
        /// axis-aligned L whose corner lies in the area holding both ends. The leg's bend is chosen so the run that
        /// crosses a doorway is perpendicular to its wall (a run along the wall line would be hidden inside it).
        /// </summary>
        public static List<Vector3> CableRoute(MapData map, string pylonId, float sx, float sz, float tx, float tz)
        {
            MapZone from = FloorZoneAt(map, sx, sz);
            MapZone to = FloorZoneAt(map, tx, tz);
            if (from == null || to == null || from == to) return null;

            // BFS over zones through links that have a real doorway.
            var prev = new Dictionary<MapZone, (MapZone zone, MapLink link)>();
            var queue = new Queue<MapZone>();
            queue.Enqueue(from);
            prev[from] = (null, null);
            while (queue.Count > 0 && !prev.ContainsKey(to))
            {
                MapZone cur = queue.Dequeue();
                if (map.links == null) break;
                foreach (MapLink l in map.links)
                {
                    if (l == null) continue;
                    MapZone other = l.from == cur.id ? map.Zone(l.to) : l.to == cur.id ? map.Zone(l.from) : null;
                    if (other == null || other.level != 0 || prev.ContainsKey(other)) continue;
                    if (!MapGeometry.Doorway(map, l, out _, out _, out _)) continue;
                    prev[other] = (cur, l);
                    queue.Enqueue(other);
                }
            }

            if (!prev.ContainsKey(to))
            {
                Debug.LogWarning($"[MapRuntime] Pylon {pylonId}: no gate path from {from.id} to {to.id}; keeping the straight L cable.");
                return null;
            }

            var chain = new List<MapLink>();
            for (MapZone z = to; prev[z].zone != null; z = prev[z].zone) chain.Add(prev[z].link);
            chain.Reverse();

            var pts = new List<Vector3> { new Vector3(sx, 0f, sz) };
            var gateRunsAlongX = new List<bool>();
            foreach (MapLink l in chain)
            {
                MapGeometry.Doorway(map, l, out bool runsAlongX, out float coord, out Span hole);
                pts.Add(runsAlongX ? new Vector3(hole.Mid, 0f, coord) : new Vector3(coord, 0f, hole.Mid));
                gateRunsAlongX.Add(runsAlongX);
            }
            pts.Add(new Vector3(tx, 0f, tz));

            var route = new List<Vector3> { pts[0] };
            for (int i = 0; i < pts.Count - 1; i++)
            {
                Vector3 a = pts[i], b = pts[i + 1];
                Vector3 bend;
                if (i > 0)
                    // leaves a doorway: first run perpendicular to that wall (wall along X -> run along Z)
                    bend = gateRunsAlongX[i - 1] ? new Vector3(a.x, 0f, b.z) : new Vector3(b.x, 0f, a.z);
                else if (i < gateRunsAlongX.Count)
                    // first leg, pylon -> doorway: last run perpendicular to the wall
                    bend = gateRunsAlongX[i] ? new Vector3(b.x, 0f, a.z) : new Vector3(a.x, 0f, b.z);
                else
                    bend = new Vector3(b.x, 0f, a.z);
                route.Add(bend);
                route.Add(b);
            }
            return route;
        }

        private static MapZone FloorZoneAt(MapData map, float x, float z)
        {
            if (map.zones == null) return null;
            foreach (MapZone zn in map.zones)
                if (zn != null && zn.level == 0 && zn.Contains(x, z)) return zn;
            return null;
        }

        /// <summary>
        /// An explosive canister, from data (MV-1296) — same "one recipe, however many a level authors"
        /// shape as <see cref="BuildPylon"/>/<see cref="BuildReplicator"/>. Built as a Cylinder (the
        /// drum itself), unlike every other actor here, which spawns a Cube and either hides or dresses
        /// it — a canister's real collision/visual shape already IS the primitive, so there is no cosmetic
        /// cube to hide.
        /// </summary>
        private static Canister BuildCanister(MapData map, MapEntity e, Transform root, MapBuild built,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            // The cylinder mesh is 2 units tall, so half its height goes into the Y scale (same
            // compensation BuildCover already documents for its own CoverShape.Cylinder case).
            Vector3 scale = new Vector3(e.width, e.height * 0.5f, e.depth);
            GameObject body = Spawn(root, e.id, PrimitiveType.Cylinder, e.GroundedCenter, scale);
            MarkDiscoverable(body);

            var canister = body.AddComponent<Canister>();
            canister.SetId(e.id);

            // A canister never moves — tag it the same way BuildPylon/BuildReplicator tag their own body.
            TagStatic(map, body, rendererZones);

            built.Actors[e.id] = body;
            return canister;
        }

        /// <summary>
        /// An airlock panel, from data (MV-1305) — same "one recipe, however many a level authors"
        /// shape as <see cref="BuildPylon"/>/<see cref="BuildCanister"/>. The built cube IS the hull
        /// door (<see cref="AirlockPanel"/> dresses it with hazard edging and a status light); it never
        /// moves, so it is tagged static the same way a pylon/canister body is.
        /// </summary>
        private static AirlockPanel BuildAirlock(MapData map, MapEntity e, Transform root, MapBuild built,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            GameObject body = Spawn(root, e.id, PrimitiveType.Cube, e.GroundedCenter, e.Size);
            body.transform.rotation = CradleFacingRotation(e.facing);
            MarkDiscoverable(body);

            var airlock = body.AddComponent<AirlockPanel>();
            airlock.SetId(e.id);

            TagStatic(map, body, rendererZones);

            built.Actors[e.id] = body;
            return airlock;
        }

        /// <summary>
        /// A challenge pad, from data (MV-1318) — same "one recipe, however many a level authors" shape
        /// as <see cref="BuildPylon"/>/<see cref="BuildCanister"/>/<see cref="BuildAirlock"/>, but with no
        /// primitive body: unlike those, a pad is something Max stands INSIDE, not an obstacle, so this
        /// spawns a bare GameObject (<see cref="ChallengePad.Build"/> grows its own ring/icon visuals as
        /// children, the same "AddComponent's Awake builds synchronously" idiom <see cref="Canister.Build"/>
        /// already documents) with no collider to walk through at all. <see cref="MapEntity.challengeComposition"/>
        /// (resolved by <see cref="WorldMapLoader"/>, which alone holds the <see cref="WorldConfig"/> a
        /// dial fallback needs) is handed straight to <see cref="ChallengePad.SetComposition"/>.
        /// </summary>
        private static ChallengePad BuildChallenge(MapData map, MapEntity e, Transform root, MapBuild built,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            var go = new GameObject(e.id);
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(e.x, 0f, e.z);
            MarkDiscoverable(go);

            var pad = go.AddComponent<ChallengePad>();
            pad.SetId(e.id);
            pad.SetComposition(e.challengeComposition);
            pad.SetSize(e.padW, e.padD);

            TagStatic(map, go, rendererZones);

            built.Actors[e.id] = go;
            return pad;
        }

        /// <summary>
        /// A repair bay, from data (MV-1319) — same "one recipe, however many a level authors, bare
        /// GameObject, no collider" shape as <see cref="BuildChallenge"/>: a bay is something Max stands
        /// INSIDE, not an obstacle, and <see cref="RepairBay.Build"/> grows its own ring/icon visuals as
        /// children.
        /// </summary>
        private static RepairBay BuildRepairBay(MapData map, MapEntity e, Transform root, MapBuild built,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            var go = new GameObject(e.id);
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(e.x, 0f, e.z);
            MarkDiscoverable(go);

            var bay = go.AddComponent<RepairBay>();
            bay.SetId(e.id);

            TagStatic(map, go, rendererZones);

            built.Actors[e.id] = go;
            return bay;
        }

        private static readonly Color GoldDoorColor = new Color(0.90f, 0.70f, 0.18f); // ticket: "a 2.4 m gold door"

        /// <summary>
        /// A vault, from data (MV-1321) — a 4-wall greybox enclosure with a <see cref="Vault.DoorWidth"/>
        /// gold door centred on its authored <see cref="MapEntity.facing"/> side, built directly here
        /// (same "MapRuntime builds the box, AddComponent wires behaviour" split <see cref="BuildCover"/>
        /// already uses for <see cref="DestructibleCover"/>) rather than inside <see cref="Vault.Build"/>
        /// itself, since the walls need real collision and the door needs a live <see cref="Transform"/>
        /// the component can slide. The three non-door walls are each one solid <see cref="Box"/>; the
        /// door wall splits into two segments flanking the gap.
        /// </summary>
        private static Vault BuildVault(MapData map, MapEntity e, Transform root, MapBuild built,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            if (!WallEnums.TryParse(e.facing, out Wall doorWall)) doorWall = Wall.S;

            var go = new GameObject(e.id);
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(e.x, 0f, e.z);
            MarkDiscoverable(go);

            float halfW = e.width * 0.5f, halfD = e.depth * 0.5f;
            foreach (Wall wall in AllWalls)
                BuildVaultWall(map, go.transform, e.id, wall, wall == doorWall, halfW, halfD, rendererZones);

            bool doorAlongX = doorWall == Wall.N || doorWall == Wall.S;
            Vector3 doorClosedLocal = doorWall switch
            {
                Wall.N => new Vector3(0f, Vault.WallHeight * 0.5f, halfD),
                Wall.S => new Vector3(0f, Vault.WallHeight * 0.5f, -halfD),
                Wall.E => new Vector3(halfW, Vault.WallHeight * 0.5f, 0f),
                _ => new Vector3(-halfW, Vault.WallHeight * 0.5f, 0f), // W
            };
            Vector3 doorSize = doorAlongX
                ? new Vector3(Vault.DoorWidth, Vault.WallHeight, Vault.WallThickness)
                : new Vector3(Vault.WallThickness, Vault.WallHeight, Vault.DoorWidth);

            GameObject door = Box(go.transform, $"{e.id}_door", doorClosedLocal, doorSize, blocksSight: true, isStatic: false);
            MeshRenderer doorRenderer = door.GetComponent<MeshRenderer>();
            if (doorRenderer != null) doorRenderer.sharedMaterial = MaterialLibrary.Tinted(SurfaceKind.Metal, GoldDoorColor);

            // Slides sideways along the wall it sits in (greybox stand-in for "slides open" — there is
            // no separate door-pocket mesh to retract into).
            Vector3 slideAxis = doorAlongX ? Vector3.right : Vector3.forward;
            Vector3 doorOpenLocal = doorClosedLocal + slideAxis * Vault.DoorWidth;

            var vault = go.AddComponent<Vault>();
            vault.Configure(e.id, door.transform, doorClosedLocal, doorOpenLocal);
            vault.Build();

            built.Actors[e.id] = go;
            return vault;
        }

        /// <summary>One wall of a vault's 4-wall box (MV-1321) — a single solid <see cref="Box"/> on
        /// every side but the door's, which splits into two segments flanking
        /// <see cref="Vault.DoorWidth"/> so the gap sits centred on that side exactly as
        /// authored.</summary>
        private static void BuildVaultWall(MapData map, Transform vaultRoot, string vaultId, Wall wall, bool isDoorWall,
            float halfW, float halfD, Dictionary<Renderer, List<string>> rendererZones)
        {
            bool alongX = wall == Wall.N || wall == Wall.S;
            float length = alongX ? halfW * 2f : halfD * 2f;
            float fixedCoord = wall switch
            {
                Wall.N => halfD,
                Wall.S => -halfD,
                Wall.E => halfW,
                _ => -halfW, // W
            };

            if (!isDoorWall)
            {
                BuildVaultWallSegment(map, vaultRoot, $"{vaultId}_wall_{wall}", alongX, fixedCoord, -length * 0.5f, length * 0.5f, rendererZones);
                return;
            }

            float segLength = (length - Vault.DoorWidth) * 0.5f;
            if (segLength <= 0.05f) return; // the door fills (or exceeds) this side entirely — no wall segment to build
            BuildVaultWallSegment(map, vaultRoot, $"{vaultId}_wall_{wall}_a", alongX, fixedCoord, -length * 0.5f, -length * 0.5f + segLength, rendererZones);
            BuildVaultWallSegment(map, vaultRoot, $"{vaultId}_wall_{wall}_b", alongX, fixedCoord, length * 0.5f - segLength, length * 0.5f, rendererZones);
        }

        private static void BuildVaultWallSegment(MapData map, Transform vaultRoot, string segName,
            bool alongX, float fixedCoord, float from, float to, Dictionary<Renderer, List<string>> rendererZones)
        {
            float mid = (from + to) * 0.5f;
            float len = to - from;
            Vector3 center = alongX
                ? new Vector3(mid, Vault.WallHeight * 0.5f, fixedCoord)
                : new Vector3(fixedCoord, Vault.WallHeight * 0.5f, mid);
            Vector3 size = alongX
                ? new Vector3(len, Vault.WallHeight, Vault.WallThickness)
                : new Vector3(Vault.WallThickness, Vault.WallHeight, len);

            GameObject wall = Box(vaultRoot, segName, center, size, blocksSight: true, isStatic: true);
            TagStatic(map, wall, rendererZones);
        }

        /// <summary>N = world +Z, E = +X, W = -X, S (and anything unrecognised) = -Z — an Assembly
        /// Cradle's own <see cref="MaxWorlds.Factories.AssemblyCradle.PlaceOnOutPad"/> reads
        /// <c>transform.forward</c> straight as the direction the finished robot walks out, so unlike
        /// <see cref="Replicator.SetFacing"/>'s hatch (which sits on the OPPOSITE side to its own
        /// forward) this is a plain, uninverted compass lookup.</summary>
        private static Quaternion CradleFacingRotation(string facing)
        {
            Vector3 dir = facing switch
            {
                "N" => Vector3.forward,
                "E" => Vector3.right,
                "W" => Vector3.left,
                _ => Vector3.back, // "S", the default, and any unrecognised value
            };
            return Quaternion.LookRotation(dir, Vector3.up);
        }

        /// <summary>An Assembly Cradle, from data (MV-1232 — the schema wiring <see cref="AssemblyCradle"/>
        /// itself never got when MV-1223/1227 built its behaviour and look). Same recipe as
        /// <see cref="BuildReplicator"/>: <c>AddComponent</c> runs the cradle's own <c>Awake</c>/<c>Build</c>
        /// synchronously, so the body is spawned and sized FIRST, exactly as that method's own doc
        /// explains for <see cref="MowerHutch"/>. <see cref="MapEntity.cradleComposition"/> (null unless
        /// the ticket's own "composition for the cradle" is authored) is handed straight to the
        /// cradle's own <see cref="EnemySpawner.ConfigureAreaComposition"/> — falling back to a single
        /// rusher (the Mothership's own Drone) so an unauthored cradle still builds something rather
        /// than sitting silently empty. MV-1246: <see cref="MapEntity.fittingKind"/> (the area's own
        /// <c>shedFittings</c>, resolved by <see cref="WorldMapLoader"/>) is handed to
        /// <see cref="AssemblyCradle.SetTurretKind"/> so the two turret housings MV-1227 built actually
        /// fire — "none" leaves them drawn but silent, same as an unauthored shed corner.</summary>
        private static AssemblyCradle BuildCradle(MapData map, MapEntity e, Transform root, MapBuild built,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            GameObject body = Spawn(root, e.id, PrimitiveType.Cube, e.GroundedCenter, e.Size);
            MarkDiscoverable(body);
            body.transform.rotation = CradleFacingRotation(e.facing);

            var cradle = body.AddComponent<AssemblyCradle>();
            ThreatFor(map, e, ToughnessClass.Shed, out float threatHealth, out float gunHealth, out float threatDamage);
            cradle.SetThreat(threatHealth, gunHealth, threatDamage);   // MV-1671
            cradle.SetTurretKind(ShedFittingKindEnums.Parse(e.fittingKind)); // MV-1246
            ProductionFor(map, e, out DeviceProduction cradleProd, out int cradleArea, out int cradleAreas);
            cradle.SetProduction(cradleProd, cradleArea, cradleAreas);   // MV-1683
            body.GetComponent<EnemySpawner>().ConfigureAreaComposition(
                e.cradleComposition ?? new WorldComposition { rusher = 1 });

            TagStatic(map, body, rendererZones);

            built.Actors[e.id] = body;
            return cradle;
        }

        /// <summary>
        /// A boss, from data (MV-561) — same recipe <see cref="Stage27BossScaffold"/> used to hand-
        /// place once, now built per entity so an area can carry as many as it authors. The stray
        /// BoxCollider <c>CreatePrimitive</c> leaves behind is stripped before <c>AddComponent</c>,
        /// exactly as the scaffold always did — a boss's required CharacterController is the sole
        /// physical shape it carries (MV-410), and Unity does not support both on one GameObject.
        ///
        /// MV-572: also hands the boss its own wake area — the footprint of whichever zone it was
        /// authored inside. <see cref="MapValidation"/> already requires every non-gate entity
        /// (including a boss) to sit inside a zone, so <c>ZoneAt</c> is resolved here, not defended
        /// against being null.
        ///
        /// MV-1145: dispatch is now by one table, <see cref="BossKinds"/> — resolved from this entity's
        /// authored <see cref="MapEntity.bossKind"/>, falling back to its own id, then to Big Bermuda
        /// (<see cref="BossKinds.Resolve"/>). <see cref="MapValidation"/> already refuses an unknown kind
        /// before a map ever reaches this method, so every row here is guaranteed to exist.
        /// </summary>
        private static MonoBehaviour BuildBoss(MapData map, MapEntity e, Transform root, MapBuild built,
            Dictionary<Renderer, List<string>> rendererZones)
        {
            GameObject body = Spawn(root, e.id, PrimitiveType.Cube, e.GroundedCenter, e.Size);

            var stray = body.GetComponent<BoxCollider>();
            if (stray != null) Object.DestroyImmediate(stray);

            MarkDiscoverable(body);

            string resolvedKind = BossKinds.Resolve(e.bossKind, e.id);
            if (!BossKinds.TryGet(resolvedKind, out BossKinds.Row row))
                throw new System.InvalidOperationException(
                    $"boss '{e.id}' resolved to unknown kind '{resolvedKind}' — MapValidation should have refused this map");

            MonoBehaviour boss = row.Build(body, e, map);

            // MV-972: tagged AFTER the rig exists, so this also picks up every renderer the rig just
            // built, not just the placeholder body cube — a boss's own wake area keeps it inside one
            // zone, so a one-time tag at build time is correct.
            TagStatic(map, body, rendererZones);

            built.Actors[e.id] = body;
            return boss;
        }

        /// <summary>
        /// A gated room boundary, from data (WV-222) — the reusable mechanic behind the recut's 10-area
        /// arena (spec §1). Unlike the scene-adopted <see cref="EntityKind.Gate"/> — one per scene,
        /// moved into place — a level can have as many area gates as it has rooms, so like a factory it
        /// is BUILT, not adopted.
        ///
        /// Its width is NOT authored (see <see cref="MapEntity.width"/>'s doc) — it fills the doorway
        /// of the link that names it, read off the exact same <see cref="SealWidth"/> the scene-adopted
        /// gate uses, so the two kinds can never leave a doorway with a gap beside its seal.
        /// </summary>
        /// <summary>MV-246: a gate's authored depth is exactly <c>wallThickness</c> (both 0.6 in
        /// backyard_slice.json), and <see cref="SealWidth"/> deliberately overlaps the gate into the
        /// wall on each side of the doorway by that same thickness — so over the overlap, the gate's
        /// front/back faces sit on the EXACT SAME plane as the wall's, and the two flicker (z-fight)
        /// against each other. 2 cm proud on each face, the same margin <c>BackyardDressingSet</c>
        /// gives its fence panels for the identical reason, is enough to always win the depth test
        /// without being visible as a gap at this camera angle.
        ///
        /// MV-1102: <see cref="WorldMapLoader"/> authors a gate's <c>height</c> as exactly
        /// <c>wallHeight</c> (MV-277, so the gate matches whichever wall it's set into) and both are
        /// built from <c>baseY</c>, so a gate's top face sits on the exact same plane as the flanking
        /// wall's — a second, taller-area z-fight than the depth one above (Lee's "gate hinges
        /// flicker", device playtest, World 1, 2026-10-06), caught by
        /// <c>AreaGateTests.MV1102_GateRenderers_ShareNoCoplanarOverlap_AndNeverToggleAcrossMovingFrames</c>
        /// measuring the built gate's resolved bounds against its own adjoining wall. Fixed from the
        /// WALL side, not the gate's — <see cref="MapGeometry.Walls"/>'s own <c>WallTopZFightMargin</c>
        /// moves every wall's top face away from <c>wallHeight</c>, bottom untouched (see that constant's
        /// own doc for which way, and why) — because <c>MV771WorldTwoWallHeightTests</c> binds a wall
        /// GATE's resolved height to <c>wallHeight</c> to the millimetre ("it must match the map's
        /// wallHeight exactly") and this ticket's own "Do not re-raise: Gate look and size are unchanged"
        /// forbids growing the gate to fix it instead. The wall carries no such exact-match assertion
        /// (only <c>&gt;= 2.9</c> m for World 2), so it's the one free to flex.</summary>
        private const float AntiZFightMargin = 0.04f;

        private static GameObject BuildAreaGate(MapData map, MapEntity e, Transform root, MapBuild built)
        {
            // MV-697: a deck-level gate (opensWith carried "[DECK]") is built at deck height in the
            // wall instead of the floor — everything else about it (width, hinge, lock) is identical.
            float baseY = e.level > 0 ? map.deckHeight : 0f;
            var center = new Vector3(e.x, baseY + e.height * 0.5f, e.z);

            GameObject body = Spawn(root, e.id, PrimitiveType.Cube, center,
                new Vector3(SealWidth(map, e), e.height, e.depth + AntiZFightMargin));

            // The box is built for an N/S-wall doorway (width along local X, thickness along local Z —
            // same axes WallSegment's alongX case uses). An E/W-wall gate's doorway runs along Z instead
            // (MV-271: g1/g3/g5/g7 in world1_config), so the body is spun 90° to match — NOT rebuilt
            // with x/z swapped, because AreaGate.StartHingeSwing reads localScale.x as "the width" to
            // find its hinge pivot; swap the scale instead of rotating and the hinge would pivot on the
            // thin edge.
            if (!GateRunsAlongX(map, e))
                body.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);

            MarkDiscoverable(body);
            var gate = body.AddComponent<AreaGate>();

            // MV-320: tell the gate which way is "deeper into the level, away from Max" so its hinge
            // swing opens into the room ahead rather than the one the player is standing in — a chain
            // that doubles back (world1_config g3: area3 -> area4 runs -X, not +X like g1) needs the
            // real from/to direction, not a fixed assumption.
            gate.AwayFromPlayerDirection = AwayFromPlayerDirection(map, e);

            // Robots must not be routed at (and grind on) a gate that is still shut (MV-272) — this is
            // what tells EnemyNavigation which live AreaGate a link's "gate" id actually points to.
            EnemyNavigation.RegisterGate(e.id, gate, map);

            // Shut, an area gate blocks sight exactly like the scene-adopted one (YT-107). Cover goes on
            // the gate's THRESHOLD object, not the visible leaf (MV-386): the leaf's own collider no
            // longer disables when the gate opens (it stays solid and keeps following the hinge swing),
            // so putting Cover on it here would risk the sight-line staying blocked, or re-blocking
            // partway through the swing, depending on where the leaf ends up. The threshold still drops
            // the instant the gate breaks exactly like the old single collider did, so the sight-line
            // opens with the gate exactly as before.
            CoverLayer.Assign(gate.ThresholdObject);

            built.Actors[e.id] = body;
            return body;
        }

        /// <summary>MV-997: the world's own finale exit door — mechanically identical to
        /// <see cref="BuildAreaGate"/>'s ordinary link-gate case (same seal-width overlap, same E/W spin
        /// rule), but keyed off a doorway with no "to" zone at all, so there is no <see cref="MapLink"/>/
        /// <see cref="MapEntity"/> to read a width or an away-from-player direction off. Stays shut here
        /// — <see cref="MaxWorlds.VFX.WorldFinaleGate"/> forces it open on the world's own final boss
        /// death, exactly like an ordinary <c>opensWith</c> condition gate.
        ///
        /// MV-1111: unlike an ordinary link gate, this doc comment's own "exactly like an opensWith
        /// condition gate" promise was never actually kept — the gate below shipped with
        /// <see cref="AreaGate.Locked"/> left false, so it took ordinary sustained-primary-fire damage
        /// and broke open (<see cref="AreaGate.TakeDamage"/> -&gt; <see cref="AreaGate.Open"/>) like any
        /// other gate, letting Max walk a world's finale before its boss had even been found (Lee's
        /// device playtest, World 2, 2026-10-06). <c>Locked = true</c> is what an <c>opensWith</c>
        /// condition gate actually carries (see <c>BuildAreaGate</c>'s own locked-boss-gate case): it
        /// refuses ALL damage regardless of source (<c>TakeDamage</c>'s own guard) and hides the health
        /// bar for the existing locked-door readout (<see cref="AreaGate.ReadoutName"/>) instead of a
        /// "GATE" plate nobody can break. <see cref="AreaGate.ForceOpen"/> — the only path
        /// <see cref="MaxWorlds.VFX.WorldFinaleGate.Open"/> and <see cref="MaxWorlds.Intro.WorldJoinSequence.BuildExit"/>
        /// ever call on this gate — bypasses <c>Locked</c> entirely (it drives <c>_health</c> directly),
        /// so the finale's own real open path is untouched.
        ///
        /// Never dressed here: World 2's per-world sweep (<c>BackyardPath.ApplyWorldMaterials</c>)
        /// already re-skins EVERY <see cref="AreaGate"/> it finds in the scene with
        /// <see cref="AreaGate.ApplyStormdrainGateSkin"/>, and this gate already exists (built here, well
        /// before that sweep runs) so it is swept for free. World 1 and World 3 apply no gate skin at
        /// all, which is exactly "its normal garden gate" (MV-997's own ticket text).</summary>
        private static AreaGate BuildExitDoorGate(MapData map, Transform root, ExitDoorway doorway)
        {
            bool alongX = doorway.AlongX;
            float mid = doorway.Hole.Mid;
            float sealWidth = doorway.Hole.Length + map.wallThickness * 2f;

            Vector3 center = alongX
                ? new Vector3(mid, map.wallHeight * 0.5f, doorway.Coord)
                : new Vector3(doorway.Coord, map.wallHeight * 0.5f, mid);

            // MV-1102: same top-face z-fight against the flanking wall as BuildAreaGate's own gate
            // (both built from map.wallHeight, centred the same way) -- same fix: the wall moves
            // instead (MapGeometry.Walls' WallTopZFightMargin), this door's own height untouched.
            GameObject body = Spawn(root, "World Exit Door", PrimitiveType.Cube, center,
                new Vector3(sealWidth, map.wallHeight, map.wallThickness + AntiZFightMargin));

            // Same "spin 90 for an E/W-wall doorway" rule BuildAreaGate follows below -- AreaGate.
            // StartHingeSwing reads localScale.x as the width, so the box is spun rather than rebuilt
            // with x/z swapped.
            if (!alongX) body.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);

            MarkDiscoverable(body);
            var gate = body.AddComponent<AreaGate>();
            gate.AwayFromPlayerDirection = ExitOutwardDir(doorway.Wall);

            // MV-1111: a world's finale door opens ONLY through WorldFinaleGate.Open() -> ForceOpen(),
            // never by being shot like an ordinary area gate -- see this method's own doc comment.
            gate.Locked = true;

            // Shut, this gate blocks sight exactly like an ordinary one (YT-107) -- see BuildAreaGate's
            // own doc on why Cover goes on the THRESHOLD object, not the visible leaf.
            CoverLayer.Assign(gate.ThresholdObject);

            return gate;
        }

        /// <summary>World-outward direction for a wall (N/E extend toward +Z/+X, S/W toward -Z/-X) --
        /// the same convention <see cref="MaxWorlds.Intro.WorldJoinSequence"/> and
        /// <see cref="MaxWorlds.Arena.WorldJoinDressing"/> each already keep their own private copy of;
        /// a third copy here follows the same "duplicate a two-line geometry helper rather than share
        /// it" idiom this codebase already uses twice for this exact function.</summary>
        private static Vector3 ExitOutwardDir(Wall wall) => wall switch
        {
            Wall.N => Vector3.forward,
            Wall.S => Vector3.back,
            Wall.E => Vector3.right,
            Wall.W => Vector3.left,
            _ => Vector3.forward,
        };

        /// <summary>
        /// The hand-placed Mower Hutch the slice scene has carried since the first scaffold stands
        /// down. The map owns the factories now, and a scene copy is not a spare — it is a second
        /// factory standing in the wrong room with its own stale serialized numbers.
        ///
        /// Inactive rather than destroyed, and BEFORE anything else runs: deactivating an object whose
        /// Awake has not fired yet means it never fires, so the retired hutch cannot register itself,
        /// emit a signal, or spawn a single robot.
        /// </summary>
        private static void RetireSceneFactories()
        {
            foreach (var hutch in Object.FindObjectsByType<MowerHutch>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (hutch != null) hutch.gameObject.SetActive(false);
            }
        }

        /// <summary>The hand-placed Big Bermuda <see cref="Stage27BossScaffold"/> used to leave in
        /// <c>Backyard_Slice.unity</c> stands down (MV-561), same reasoning and same shape as
        /// <see cref="RetireSceneFactories"/> one level up: the map owns the boss(es) now, and a scene
        /// copy is not a spare boss, it is an extra one standing in the wrong room with no area of its
        /// own. Inactive rather than destroyed, and BEFORE anything else runs, for the same reason —
        /// deactivating an object whose Awake has not fired yet means it never registers with
        /// <see cref="BossCensus"/> or wakes on <see cref="FactoryCensus"/>'s cleared signal.</summary>
        private static void RetireSceneBosses()
        {
            foreach (var boss in Object.FindObjectsByType<BigBermudaBoss>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (boss != null) boss.gameObject.SetActive(false);
            }

            // MV-573: a boss now owns a real rig (BigBermudaRig.CreateFor), built as its own root
            // GameObject alongside it rather than one shared scene singleton — so retiring a boss above
            // must retire its rig too, or a map built a second time in the same scene (a later area, a
            // level reload, or a test) leaks the old boss's whole 30-part articulated body forever. A
            // retired rig has no boss left to follow or read tells off, so destroying it outright (not
            // just deactivating, unlike the boss above) is correct rather than just tidy.
            foreach (var rig in Object.FindObjectsByType<BigBermudaRig>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (rig != null) Object.DestroyImmediate(rig.gameObject);
            }
        }

        private static GameObject Adopt(MapEntity e, MapBuild built, GameObject actor)
        {
            if (actor == null)
            {
                // Normal in a geometry-only test scene; a real problem in the game scene, so say it.
                Debug.LogWarning($"[MapRuntime] the map places '{e.id}' ({e.kind}), but the scene has " +
                                 "no such actor to place.");
                return null;
            }

            // A CharacterController caches its own position and will happily undo a teleport, so it
            // has to be switched off across the move (this is how Max gets to the map's start).
            var cc = actor.GetComponent<CharacterController>();
            bool was = cc != null && cc.enabled;
            if (cc != null) cc.enabled = false;

            Vector3 at = actor.transform.position;
            Vector3 target = new Vector3(e.x, at.y, e.z);
            actor.transform.position = target;

            // MV-1021: this is how Max gets placed at the map's authored start (e.x/e.z) — re-enabling
            // unconditionally here would hand PhysX whatever that position resolves to with no check.
            // `was` still governs WHETHER to re-enable (MV-503's own diagnostic below depends on that);
            // this only adds a check on TOP of it, before actually flipping enabled back on.
            if (cc != null && was)
            {
                if (CharacterControllerSafety.CanCreate(actor.transform, cc, out string adoptReason))
                {
                    cc.enabled = true;
                }
                else
                {
                    actor.transform.position = at;
                    cc.enabled = true;
                    CharacterControllerSafety.LogRefusal("MapRuntime.Adopt", actor.name, adoptReason,
                        target, actor.transform.lossyScale);
                }
            }
            else if (cc != null)
            {
                cc.enabled = was; // false — MV-503's own "restore right back to disabled" path, unchanged
            }

            // MV-503: `was` false means the controller arrived here already disabled, and this restores
            // it right back to disabled rather than to true — one of the two candidate mechanisms for
            // "Max rotates but never translates" on a fresh run. Was silent; now on the record. Not a
            // fix (this ticket is diagnostic-only) — just says when it happens.
            if (cc != null && !was)
            {
                Debug.LogWarning($"[MV-503] MapRuntime.Adopt restored '{e.id}' ({e.kind}) " +
                                  "CharacterController to disabled — it arrived already disabled.");
            }

            built.Actors[e.id] = actor;
            return actor;
        }

        /// <summary>Hand every gate the factories that open it. "Kill the sources and the way opens" is
        /// a property of the level data (<c>opensOn</c>) rather than a slot a human dragged an object
        /// into — a slot that silently comes undone the next time the object is rebuilt.
        ///
        /// A gate may name more than one factory (YT-92), and it opens on the LAST of them. Each key
        /// is announced to the gate as it is bound, so the gate knows how many it is waiting on before
        /// the player has broken any of them.</summary>
        private static void WireGates(MapData map, MapBuild built)
        {
            foreach (MapEntity gate in MapValidation.Kind(map, EntityKind.Gate))
            {
                if (!built.Actors.TryGetValue(gate.id, out GameObject gateGo) || gateGo == null) continue;

                var door = gateGo.GetComponent<SubZoneGate>();
                if (door == null) continue;

                foreach (string key in gate.Keys)
                {
                    if (!built.Actors.TryGetValue(key, out GameObject factoryGo) || factoryGo == null) continue;

                    var hutch = factoryGo.GetComponent<MowerHutch>();
                    if (hutch != null) hutch.Bind(door);   // Bind tells the gate it has another key
                }
            }
        }

        /// <summary>Width a gate needs to seal its doorway: the opening, plus the wall thickness each
        /// side, so there is no sliver to squeeze through.</summary>
        public static float SealWidth(MapData map, MapEntity gate)
        {
            if (map.links != null)
            {
                foreach (MapLink link in map.links)
                {
                    if (link == null || link.gate != gate.id) continue;
                    if (MapGeometry.Doorway(map, link, out _, out _, out Span hole))
                        return hole.Length + map.wallThickness * 2f;
                }
            }
            return gate.width;   // an unlinked gate falls back to its authored width
        }

        /// <summary>Which way the wall this gate seals actually runs — true for an N/S-wall doorway
        /// (wall at a constant Z, spanning X), false for an E/W-wall one (constant X, spanning Z). Same
        /// link lookup as <see cref="SealWidth"/>; an unlinked gate defaults true, matching the box
        /// <see cref="BuildAreaGate"/> spawns before any rotation is applied.</summary>
        private static bool GateRunsAlongX(MapData map, MapEntity gate)
        {
            if (map.links != null)
            {
                foreach (MapLink link in map.links)
                {
                    if (link == null || link.gate != gate.id) continue;
                    if (MapGeometry.Doorway(map, link, out bool runsAlongX, out _, out _))
                        return runsAlongX;
                }
            }
            return true;
        }

        /// <summary>World-space direction from this gate's "from" zone centre to its "to" zone centre
        /// (MV-320) — the room Max is standing in when he reaches the gate, to the room beyond it. Same
        /// link lookup as <see cref="SealWidth"/> and <see cref="GateRunsAlongX"/>; an unlinked gate (or
        /// one whose zones can't be resolved) falls back to <see cref="Vector3.zero"/>, which
        /// <see cref="AreaGate.SwingSign"/> reads as "no map context, keep the old swing". Public, like
        /// <see cref="SealWidth"/>, so a test can check it against a fixture map without instantiating
        /// the GameObjects <see cref="BuildAreaGate"/> would spawn.</summary>
        public static Vector3 AwayFromPlayerDirection(MapData map, MapEntity gate)
        {
            if (map.links != null)
            {
                foreach (MapLink link in map.links)
                {
                    if (link == null || link.gate != gate.id) continue;
                    MapZone from = map.Zone(link.from);
                    MapZone to = map.Zone(link.to);
                    if (from == null || to == null) continue;
                    return new Vector3(to.x - from.x, 0f, to.z - from.z);
                }
            }
            return Vector3.zero;
        }

        /// <summary>World-space direction from the zone entered just before <paramref name="zoneId"/>
        /// to <paramref name="zoneId"/> itself — the same direction as <see cref="AwayFromPlayerDirection"/>,
        /// but looked up by the zone being entered rather than by its gate entity (MV-323: a caller that
        /// only has an area's zone id, like the ambient spawn director, still needs to know which side of
        /// the room the door is on so it can bias placement to the far side). Falls back to
        /// <see cref="Vector3.zero"/> when no link leads into this zone (e.g. area 1, entered from
        /// outside the map, not through any authored gate).</summary>
        public static Vector3 EntryDirection(MapData map, string zoneId)
        {
            if (map.links != null)
            {
                foreach (MapLink link in map.links)
                {
                    if (link == null || link.to != zoneId) continue;
                    MapZone from = map.Zone(link.from);
                    MapZone to = map.Zone(link.to);
                    if (from == null || to == null) continue;
                    return new Vector3(to.x - from.x, 0f, to.z - from.z);
                }
            }
            return Vector3.zero;
        }

        /// <summary>The slice scene still carries a hand-placed 30 m ground plane from the very first
        /// scaffold. The map owns its floor now, and two coplanar floors at y=0 z-fight into a
        /// shimmering mess — so the old one stands down.</summary>
        private static void RetireLegacyGround()
        {
            GameObject ground = GameObject.Find("Ground");
            if (ground != null) ground.SetActive(false);
        }

        private static GameObject Find<T>() where T : Component
        {
            var found = Object.FindFirstObjectByType<T>();
            return found == null ? null : found.gameObject;
        }

        /// <summary>MV-882: registers every renderer under <paramref name="go"/> for the deferred
        /// static-batch combine — itself, if it carries its own renderer, or (for a bare parent wrapper
        /// like <see cref="StormdrainKit.BuildHazardBanding"/>'s own plate-plus-stripes root) each of
        /// its children that does — so a call site never has to know which shape of GameObject whatever
        /// it just built returned.</summary>
        private static void AddStatic(GameObject go, List<GameObject> staticGeometry)
        {
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                staticGeometry.Add(r.gameObject);
        }

        /// <summary>MV-887: same as the two-argument overload, plus tags every one of those renderers by
        /// its own resolved position (<see cref="TagStatic"/>) — every caller below sits comfortably
        /// inside one room, unlike a wall (which sits exactly on a shared boundary and tags itself
        /// separately via <see cref="TagWallZones"/> before calling here with <paramref name="autoTag"/>
        /// false, so its own multi-probe result is never overwritten by a single ambiguous point).</summary>
        private static void AddStatic(MapData map, GameObject go, List<GameObject> staticGeometry,
            Dictionary<Renderer, List<string>> rendererZones, bool autoTag = true)
        {
            AddStatic(go, staticGeometry);
            if (autoTag) TagStatic(map, go, rendererZones);
        }

        private static GameObject Box(Transform root, string name, Vector3 center, Vector3 size,
                                      bool blocksSight, bool isStatic)
        {
            GameObject go = Spawn(root, name, PrimitiveType.Cube, center, size);
            go.isStatic = isStatic;
            if (blocksSight) CoverLayer.Assign(go);
            return go;
        }

        private static GameObject Spawn(Transform root, string name, PrimitiveType type,
                                        Vector3 center, Vector3 scale)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(root, false);
            go.transform.localPosition = center;
            go.transform.localScale = scale;
            return go;
        }

        private static readonly Color WedgeChevronYellow = new Color32(255, 204, 0, 255);

        /// <summary>The wedge's three footprint vertices in body-local XZ: the solid right-angle
        /// corner, then the two ends of the slanted face (MV-1412). E = +X, N = +Z.</summary>
        internal static void WedgeFootprint(Vector2 half, CoverCorner corner,
            out Vector2 solid, out Vector2 endA, out Vector2 endB)
        {
            float sx = (corner == CoverCorner.SE || corner == CoverCorner.NE) ? 1f : -1f;
            float sz = (corner == CoverCorner.NE || corner == CoverCorner.NW) ? 1f : -1f;
            solid = new Vector2(sx * half.x, sz * half.y);
            endA = new Vector2(-sx * half.x, sz * half.y);  // along X from the solid corner
            endB = new Vector2(sx * half.x, -sz * half.y);  // along Z from the solid corner
        }

        /// <summary>MV-1412: a right-angled triangular prism — flat-shaded mesh on the body, a convex
        /// MeshCollider matching it exactly (replacing the primitive's box), and a yellow chevron
        /// stripe child hugging the slanted face only. Footprint rules still read the full square
        /// (<see cref="ArenaCover.Footprint"/>), unchanged.</summary>
        private static void ApplyWedge(GameObject go, ArenaCover cover)
        {
            go.transform.localScale = Vector3.one;
            float h = cover.Size.y;
            Vector2 half = new Vector2(cover.Size.x * 0.5f, cover.Size.z * 0.5f);
            WedgeFootprint(half, cover.Corner, out Vector2 c, out Vector2 a, out Vector2 b);
            float y0 = -h * 0.5f, y1 = h * 0.5f;

            // The square's own centre lies ON the slanted face, so "outward" is judged from the prism's centroid.
            Vector3 centroid = new Vector3((c.x + a.x + b.x) / 3f, 0f, (c.y + a.y + b.y) / 3f);
            var verts = new List<Vector3>();
            var tris = new List<int>();
            var normals = new List<Vector3>();
            void Face(Vector3 p0, Vector3 p1, Vector3 p2, Vector3? p3)
            {
                Vector3 n = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                // Outward test against the prism's own centre, so winding never has to be hand-derived.
                Vector3 mid = (p0 + p1 + p2) / 3f;
                bool flip = Vector3.Dot(n, mid - centroid) < 0f;
                if (flip) n = -n;
                int i = verts.Count;
                verts.Add(p0); verts.Add(p1); verts.Add(p2);
                if (p3.HasValue) verts.Add(p3.Value);
                for (int k = 0; k < (p3.HasValue ? 4 : 3); k++) normals.Add(n);
                if (!flip) { tris.Add(i); tris.Add(i + 1); tris.Add(i + 2); }
                else { tris.Add(i); tris.Add(i + 2); tris.Add(i + 1); }
                if (p3.HasValue)
                {
                    if (!flip) { tris.Add(i); tris.Add(i + 2); tris.Add(i + 3); }
                    else { tris.Add(i); tris.Add(i + 3); tris.Add(i + 2); }
                }
            }
            Vector3 V(Vector2 p, float y) => new Vector3(p.x, y, p.y);
            Face(V(c, y1), V(a, y1), V(b, y1), null);                 // top
            Face(V(c, y0), V(a, y0), V(b, y0), null);                 // bottom
            Face(V(c, y0), V(a, y0), V(a, y1), V(c, y1));             // leg along X
            Face(V(c, y0), V(b, y0), V(b, y1), V(c, y1));             // leg along Z
            Face(V(a, y0), V(b, y0), V(b, y1), V(a, y1));             // slanted face

            var mesh = new Mesh { name = "Wedge" };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            go.GetComponent<MeshFilter>().sharedMesh = mesh;

            var box = go.GetComponent<BoxCollider>();
            if (box != null) Object.DestroyImmediate(box);
            var mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh;
            mc.convex = true;

            // MV-1515: hazard look. Art only - the mesh and the convex collider above are untouched.
            var bodyRend = go.GetComponent<Renderer>();
            if (bodyRend != null)
            {
                Material charcoal = FlatColorMaterial.Get(WedgeCharcoal);
                if (charcoal != null) bodyRend.sharedMaterial = charcoal;
            }
            if (go.GetComponent<KeepsOwnMaterial>() == null) go.AddComponent<KeepsOwnMaterial>();

            Vector3 faceN = Vector3.Cross(V(b, 0f) - V(a, 0f), Vector3.up).normalized;
            if (Vector3.Dot(faceN, V((a + b) * 0.5f, 0f) - V(c, 0f)) < 0f) faceN = -faceN;
            Vector3 along = V(b, 0f) - V(a, 0f);
            float length = along.magnitude;

            // Bounce face: a yellow skin 1 cm proud, with black diagonal stripes 2 cm proud (about 7 per
            // metre, half yellow / half black, skewed, clipped to the face so they cover all of it).
            Vector3 faceBase = V(a, y0);
            Vector3 FacePoint(float t, float v, float proud) => faceBase + along * t + Vector3.up * (h * v) + faceN * proud;
            {
                var fv = new List<Vector3>(); var ft = new List<int>(); var fn = new List<Vector3>();
                HazardMesh.AddPoly(fv, ft, fn, new[] { FacePoint(0f, 0f, 0.01f), FacePoint(1f, 0f, 0.01f), FacePoint(1f, 1f, 0.01f), FacePoint(0f, 1f, 0.01f) }, faceN);
                HazardMesh.MakeChild(go.transform, "Chevrons", "WedgeChevrons", fv, ft, fn, WedgeChevronYellow);
            }
            {
                int stripes = Mathf.Max(3, Mathf.RoundToInt(length * 7f));
                float pitch = 1f / stripes, width = pitch * 0.5f, skew = pitch * 0.6f;
                var sv = new List<Vector3>(); var st = new List<int>(); var sn = new List<Vector3>();
                for (int s = -2; s < stripes; s++)
                {
                    float t0 = s * pitch + pitch * 0.25f, t1 = t0 + width;
                    var poly = new List<Vector2> { new Vector2(t0, 0f), new Vector2(t1, 0f), new Vector2(t1 + skew, 1f), new Vector2(t0 + skew, 1f) };
                    poly = HazardMesh.ClipX(poly, 0f, 1f);
                    if (poly.Count < 3) continue;
                    var pts = new Vector3[poly.Count];
                    for (int k = 0; k < pts.Length; k++) pts[k] = FacePoint(poly[k].x, poly[k].y, 0.02f);
                    HazardMesh.AddPoly(sv, st, sn, pts, faceN);
                }
                var chev = go.transform.Find("Chevrons");
                HazardMesh.MakeChild(chev, "Chevron Stripes", "WedgeChevronStripes", sv, st, sn, WedgeBlack);
            }

            // Top plate: the triangle inset 0.07 m from every edge, 2 mm above the top face.
            float la = (b - c).magnitude, lb = (c - a).magnitude, lc = (a - b).magnitude;
            Vector2 incentre = (a * la + b * lb + c * lc) / (la + lb + lc);
            float area2 = Mathf.Abs((a.x - c.x) * (b.y - c.y) - (b.x - c.x) * (a.y - c.y));
            float inradius = area2 / (la + lb + lc);
            float k0 = inradius > 0.0001f ? Mathf.Clamp01(1f - 0.07f / inradius) : 0f;
            Vector2 Inset(Vector2 p) => incentre + (p - incentre) * k0;
            float plateY = y1 + 0.002f;
            {
                var pv = new List<Vector3>(); var pt = new List<int>(); var pn = new List<Vector3>();
                HazardMesh.AddPoly(pv, pt, pn, new[] { V(Inset(c), plateY), V(Inset(a), plateY), V(Inset(b), plateY) }, Vector3.up);
                HazardMesh.MakeChild(go.transform, "Top Plate", "WedgeTopPlate", pv, pt, pn, WedgeChevronYellow);
            }
            {
                // Arrow along the bounce face's outward normal, centred on the plate.
                Vector3 d = faceN; d.y = 0f; d.Normalize();
                Vector3 p = Vector3.Cross(Vector3.up, d);
                Vector3 mid = V(incentre, y1 + 0.004f);
                Vector3 P(float al, float pe) => mid + d * al + p * pe;
                var av = new List<Vector3>(); var at = new List<int>(); var an = new List<Vector3>();
                HazardMesh.AddPoly(av, at, an, new[] { P(-0.175f, -0.035f), P(0.05f, -0.035f), P(0.05f, 0.035f), P(-0.175f, 0.035f) }, Vector3.up);
                HazardMesh.AddPoly(av, at, an, new[] { P(0.05f, -0.09f), P(0.175f, 0f), P(0.05f, 0.09f) }, Vector3.up);
                HazardMesh.MakeChild(go.transform, "Bounce Arrow", "WedgeBounceArrow", av, at, an, WedgeBlack);
            }

            // Amber stud at the right-angle corner, on top.
            {
                Vector2 toward = (incentre - c).normalized;
                Vector2 sp = c + toward * 0.13f;
                var stud = GameObject.CreatePrimitive(PrimitiveType.Cube);
                stud.name = "Corner Stud";
                Object.DestroyImmediate(stud.GetComponent<Collider>());
                stud.transform.SetParent(go.transform, false);
                stud.transform.localPosition = V(sp, y1 + 0.004f + 0.04f);
                stud.transform.localScale = new Vector3(0.1f, 0.08f, 0.1f);
                Material amber = FlatColorMaterial.Get(WedgeAmber);
                if (amber != null) stud.GetComponent<Renderer>().sharedMaterial = amber;
                stud.AddComponent<KeepsOwnMaterial>();
            }
        }

        private static readonly Color WedgeCharcoal = new Color32(48, 48, 56, 255);
        private static readonly Color WedgeBlack = new Color32(24, 24, 26, 255);
        private static readonly Color WedgeAmber = new Color32(255, 150, 30, 255);

        /// <summary>Swaps a freshly spawned primitive cube's flat mesh for a chamfered one (MV-778) —
        /// walls, cover blocks, deck slabs and ramp slabs, never the floor or a Prop entity, which keep
        /// their flat sides. The box's true size now lives in the mesh rather than the transform's
        /// scale (reset to one here), so the collider's own size is set explicitly to match; the
        /// position, rotation, material, name and parent are all untouched.</summary>
        private static void ApplyBevelledBoxMesh(GameObject go, Vector3 size)
        {
            go.transform.localScale = Vector3.one;
            go.GetComponent<MeshFilter>().sharedMesh = CharacterMeshes.Bevelled(size, CharacterMeshes.DefaultBevel(size));

            var collider = go.GetComponent<BoxCollider>();
            if (collider != null) collider.size = size;
        }
    }
}
