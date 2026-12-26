using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Rendering;
using MaxWorlds.UI;
using MaxWorlds.VFX;
using MaxWorlds.Weapons;

namespace MaxWorlds.Factories
{
    /// <summary>
    /// Mower Hutch — the destructible robot factory (YT-37), the teaching loop the whole
    /// game is built on: <em>clear pressure by killing the source, not the symptoms.</em>
    /// While alive it drives an <see cref="EnemySpawner"/> that emits domestic robots on a
    /// tunable cadence; it takes Water-Blaster damage (<see cref="IDamageable"/>, Team.Enemy)
    /// and carries its own world-space health bar. Destroying it opens the <see cref="SubZoneGate"/>
    /// and pops a clear "source is gone" feedback — but the spawner doesn't go quiet (MV-456): the
    /// area stays a renewable cell faucet, trickling reinforcements at a slow steady cadence for a
    /// player who stays to grind. Greybox — the primitive body is a stand-in until Phase C art.
    /// </summary>
    [RequireComponent(typeof(EnemySpawner))]
    [MaxWorlds.Core.PerfSection("factories")]
    public sealed class MowerHutch : MonoBehaviour, IDamageable, IFactoryBody, IFittingHost
    {
        // ~4 s of focused fire to kill, so destroying it lands as a decisive beat (YT-65). Tunable.
        // Renamed from maxHealth so the lower value takes effect on the existing scene instance.
        // YT-200: Lee's on-device number from the Settings panel's Factory-health slider (was 350,
        // set by YT-126's first pass). MV-315: re-baked to 61% of that, 915.915 (was 1501.5).
        [SerializeField] private float factoryHealth = 474.75f;   // MV-658: baked from Lee's 2026-09-02 tuning pass (was 915.915)
        [Tooltip("Gate opened when the factory dies. Optional — the path/gate is placed by YT-38.")]
        [SerializeField] private SubZoneGate gate;
        // Industrial hazard-orange so the factory reads as the objective, not another grey fence
        // in the greybox path (YT-38 QA: players couldn't tell the Mower Hutch from the scenery).
        [SerializeField] private Color bodyColor = new Color(0.72f, 0.34f, 0.10f);
        [SerializeField] private Color barColor = new Color(0.85f, 0.55f, 0.15f);
        [Tooltip("The pulsing 'vulnerable core' — the thing to shoot (spec §7 Robot Factory).")]
        [SerializeField] private Color coreColor = new Color(0.35f, 0.9f, 1f);

        // --- World bar (YT-71): sizes in metres, so the bar reads as a label on the factory rather
        // than a banner across the sky. The bar is deliberately narrower than the 3 m body: it's a
        // readout of the damage you're doing, not a piece of architecture. ---
        private const float BarWorldWidth = 1.8f;        // metres, vs a 3 m body
        private const float BarHeightAboveCentre = 1.7f; // metres above the body's centre (top is 1 m up)
        private const float BarPixelWidth = 180f;
        private const float BarPixelHeight = 22f;
        private const float LabelPixelWidth = 260f;
        private const float LabelPixelHeight = 28f;
        private const int LabelFontSize = 22;

        private DestructibleHealth _health;
        private EnemySpawner _spawner;
        private Camera _camera;
        private Transform _barPivot;
        private RectTransform _barCanvas;
        private Image _barFill;
        private Text _label;
        private Renderer _core;
        private MaterialPropertyBlock _coreMpb;

        // --- Hatchery Clam (MV-1295): the Reef's own open/shut cycle, wrapped around this SAME hutch
        // body rather than a new class — it reuses the shed's spawner, FactoryCensus reporting, gate
        // and husk wholesale (ticket: "no new census or gate kind"), the same "cosmetic/behaviour layer
        // over the one shared body" shape ApplyReefSkin already established. Open
        // ClamOpenSeconds (8s): damage lands normally, the spawner emits. Shut ClamShutSeconds (4s):
        // every hit is refused entirely (x0 — same "deflected instead of DamageDealt" shape as
        // HudSignals.ShieldDeflected/DomeBlocked, MV-1281/MV-1284) and the spawner's mouth stays shut. ---
        private const float ClamOpenSeconds = 8f;
        private const float ClamShutSeconds = 4f;
        private const float ClamLidOpenAngle = 50f;        // ticket: "top shell lifted ~50 deg"
        private const float ClamBandPixelHeight = 10f;
        private const float ClamBandGapWorld = 0.08f;      // gap below the health bar, metres

        private bool _isHatcheryClam;
        private float _clamPhaseElapsed;
        private bool _clamOpen = true;
        private Transform _clamLidHinge;
        private Renderer _clamGlow;   // MV-1363: teal glow strip, lit only while open
        private Image _clamBandFill;
        // MV-1378: the clam's bar always draws over robot (0) and Max (10) nameplates, and steps aside
        // (screen-horizontally, away from Max) while Max is inside ClamBarYieldRadius so the two never overlap.
        private const int ClamBarSortingOrder = 20;
        private const float ClamBarYieldRadius = 4f;
        private const float ClamBarSideShift = 2.4f;   // metres; > clam half-bar 0.9 + Max's half-bar 1.05
        private Vector3 _barBaseLocalPos;
        private Transform _maxTransform;
        private FactoryDoorway _clamDoor;
        private bool _clamRampDressed;
        private Renderer _wreckPlate; // MV-1363: the one renderer left on after a clam dies

        // --- Mobile shed (MV-548, shed roadmap stage 3) — levitate, then pursue Max while still
        // spawning. Only ever engages for a shed MapRuntime built with WorldShed.mobile true
        // (ConfigureMobility(true)); a static shed never leaves ShedMobility.Grounded. ---

        /// <summary>Where a mobile shed's own state machine sits — see the state table on MV-548.</summary>
        public enum ShedMobility { Grounded, LiftOff, Pursuit }

        private const float MobilityTriggerRadius = 10f;  // Max within this range wakes a grounded mobile shed
        private const float LiftHeight = 0.75f;            // metres hovered once fully risen
        private const float LiftDuration = 2.5f;           // seconds to rise from grounded to full hover

        // --- MV-1022: the old PursuitStandoff (2f) was measured CENTRE to CENTRE, so a shed with the
        // authored 2.25 m footprint (worldRadius 1.125 m) and Max's own 0.5 m EnemyArchetype.PlayerRadius
        // left only 0.375 m of real daylight between the two capsule surfaces — under the 0.4 m floor
        // TestFlight's fall/bounce loop at a20/a23 was measured against. Resolved per-shed in
        // ResolvePursuitStandoff (from THIS shed's own world capsule radius) so the ring it holds is a
        // fixed surface-to-surface clearance regardless of an area's authored footprint, not a flat
        // number that only happened to work for one size. ---
        private const float PursuitSurfaceClearance = 0.5f;   // real gap kept between the two capsule surfaces

        // --- MV-618: Lee's playtest read — "much too fast, do no damage, stack on each other".
        // Fixed to Brute pace/contact damage rather than derived from PlayerController.moveSpeed, so a
        // Speed upgrade on Max can never make the sheds faster too (EnemyArchetype.Brute: moveSpeed
        // 0.75, contactDamage 38). ---
        private const float PursuitSpeed = 0.75f;          // m/s, absolute — Brute's own pace
        private const float ContactDamage = 38f;           // per tick, Brute's own contactDamage

        // --- MV-618: several hutches converging on the same standoff ring used to merge into one
        // stack. Same nearest-neighbour repulsion Sentinel.SeparateFromOtherSentinels already gives
        // deployed sentinels (MV-615, AbilityTuning.SentinelSeparationStep) — reused rather than a
        // second copy of the maths. 3 m clears two ~2.25 m-wide hutch bodies with daylight between
        // them, comfortably past the "at least 2 m apart" ask. Faster than the 0.75 m/s pursuit crawl
        // so the spread-out reads as a deliberate step, not a slow drift. ---
        private const float MinHutchSeparation = 3f;
        private const float PursuitSeparationSpeed = 2f;

        private bool _mobile;
        private CharacterController _cc;
        private ShedMobility _mobilityState = ShedMobility.Grounded;
        private float _groundY;

        /// <summary>MV-1043: this shed's own last-known-finite position, refreshed at the end of every
        /// <see cref="TickMobility"/> tick that leaves it finite. The backstop <see cref="TickMobility"/>
        /// restores to if the shed's own transform is ever found non-finite at the start of a tick — the
        /// same "keep a last-finite position and restore it" contract the ticket asks for.</summary>
        private Vector3 _lastFinitePosition;

        /// <summary>MV-1022: THIS shed's own resolved centre-to-centre pursuit distance — see
        /// <see cref="ResolvePursuitStandoff"/>. Defaults to the old flat 2 m so a hutch this is never
        /// called on (Grounded is a permanent no-op without <see cref="ConfigureMobility"/>) never reads
        /// an unresolved zero.</summary>
        private float _pursuitStandoff = 2f;
        private float _liftTimer;
        private bool _tookDamage;
        private Transform _pursuitTarget;
        private IDamageable _pursuitDamageable;
        private MaterialPropertyBlock _bodyMpb;

        // --- MV-683: nothing bounded a pursuing hutch to the area it was authored inside, so it could
        // walk straight through an open gate and out of its own room chasing Max — reading as "the shed
        // vanished" (it hadn't died, it just relocated somewhere off-screen/behind a wall the flat
        // LineOfSight raycast can't see around, even though the angled camera still can) and, once
        // there, going unhittable the same way any robot behind real cover is: LineOfSight.Clear blocked
        // by a wall standing between Max and it. SprayHit.InCone is explicitly planar (height ignored),
        // so the hover height itself was never the cause of "no damage" — ruled out by inspection rather
        // than assumed away. TakeDamage itself has no dependency on _mobilityState/_liftTimer/_pursuitTarget
        // (its only gates are IsAlive and DamageRules.Applies), so AreaAccumulationDirector.RestoreArea
        // never resetting those across a death+continue was never itself a damage-blocking bug — it only
        // mattered because a hutch that had already wandered out of its area stayed wandered after the
        // respawn too. Leashed here, it can no longer wander out in the first place, so there is nothing
        // left for a death+continue to fail to reset. ---
        private bool _hasAreaFootprint;
        private Rect _areaFootprint;

        /// <summary>Counts down to this hutch's next contact-damage tick while pursuing (MV-618) —
        /// same "no free first hit" seeding as <see cref="RobotEnemy"/>'s own
        /// <c>_contactCooldownTimer</c>, on the same <see cref="RobotCompositionTuning.DefaultContactCooldown"/>
        /// cadence the robots use.</summary>
        private float _contactCooldownTimer;

        /// <summary>Scratch buffer for <see cref="SeparateFromOtherPursuingHutches"/> — cleared and
        /// refilled every Pursuit tick rather than allocated fresh, same idiom as <see cref="Sentinel"/>'s
        /// own separation buffer.</summary>
        private static readonly List<Vector3> s_otherPursuerPositions = new List<Vector3>(4);

        /// <summary>Where a mobile shed's own state machine currently sits. Always
        /// <see cref="ShedMobility.Grounded"/> for a static shed.</summary>
        public ShedMobility MobilityState => _mobilityState;

        public bool IsAlive => _health != null && _health.IsAlive;
        public Team Team => Team.Enemy; // Water Blaster (Team.Player) can damage it; robots can't
        public float Normalized => _health?.Normalized ?? 0f;

        /// <summary>MV-922: this shed's stable id — the same <c>WorldShed</c> id (<c>area.ShedId</c>)
        /// <see cref="MaxWorlds.Arena.WorldRunner"/> already computes to look itself up in the built
        /// scene, now also stamped onto the component so a checkpoint can persist and restore "which
        /// sheds are destroyed" by id rather than by a C# reference that dies with the scene — the
        /// same shape MV-776 gave <see cref="Replicator.Id"/>. Empty until <see cref="SetId"/> is
        /// called.</summary>
        public string Id { get; private set; } = string.Empty;

        /// <summary>Public so an EditMode test can drive identity directly, same reasoning as every
        /// other post-build configure call in this file.</summary>
        public void SetId(string id) => Id = id ?? string.Empty;

        /// <summary>Wire the gate this factory's destruction helps open. The map engine (YT-89) calls
        /// this at load time from the map's <c>opensOn</c>, so "kill the source and the way opens" is
        /// a property of the level data rather than a slot a human drags — a slot that silently comes
        /// undone the next time the object is rebuilt.
        ///
        /// The factory does not know, and does not need to know, whether it is the only key: it says
        /// "I am gone" and the gate counts (YT-92). Safe to call at any point before the factory
        /// dies — <c>gate</c> is only read on death.</summary>
        public void Bind(SubZoneGate door)
        {
            gate = door;
            if (door != null) door.AddKey();
        }

        /// <summary>The authored factory HP, for the Settings panel's 100% reference (YT-126).</summary>
        public float AuthoredMax => factoryHealth;

        private float _threatHp;   // MV-1671: 0 = none (authored health)

        private float BaseHealth => _threatHp > 0f ? _threatHp : DevTuning.Or(DevTuning.FactoryHealth, factoryHealth);

        /// <summary>MV-1671: this shed's max health as an absolute (<c>AreaThreat.TargetHealth</c> for its own area); 0 keeps the
        /// authored / <see cref="DevTuning.FactoryHealth"/> value. Safe before or after <see cref="Build"/>.</summary>
        public void SetThreatHealth(float hp)
        {
            _threatHp = hp > 0f ? hp : 0f;
            if (_health != null) _health.ResetMax(BaseHealth);
        }

        /// <summary>MV-1662: this shed's resolved max health.</summary>
        public float MaxHealth => _health != null ? _health.Max : BaseHealth;

        /// <summary>MV-713: re-skins this hutch for World 3's Reef biome ("hydroponic reactor") — body,
        /// bar and core tint only, re-applied through the exact same <see cref="TintBody"/>/<see cref="_barFill"/>
        /// paths <see cref="Build"/> already uses. Never touches <c>factoryHealth</c>, the gate, the
        /// spawner cadence, or the collider <see cref="MaxWorlds.Arena.Map.MapRuntime"/> sized this body
        /// to — the "collider and tuning unchanged" guarantee AC2 asks for holds by construction, since
        /// this method has no path that could reach any of those.</summary>
        public void ApplyReefSkin()
        {
            bodyColor = WorldMaterials.ReefMetalDark;
            barColor = WorldMaterials.ReefHazard;
            coreColor = WorldMaterials.ReefBioGlow;
            TintBody();
            if (_barFill != null) _barFill.color = barColor;
        }

        /// <summary>Whether this hutch is wearing the Hatchery Clam behaviour (MV-1295) — true only
        /// after <see cref="ApplyHatcheryClamBehavior"/> has run, which <see cref="MaxWorlds.Arena.BackyardPath"/>
        /// calls for every hutch it builds while loading the Reef. A World 1 shed never calls it, so
        /// this reads false there and <see cref="TakeDamage"/>'s shut-phase refusal never applies.</summary>
        public bool IsHatcheryClam => _isHatcheryClam;

        /// <summary>Whether THIS INSTANT sits in the open half of the cycle (MV-1295). Meaningless
        /// (and never read) unless <see cref="IsHatcheryClam"/> — a plain hutch is always vacuously
        /// "open" in the sense that nothing ever checks this for it.</summary>
        public bool ClamOpen => _clamOpen;

        /// <summary>MV-1295: wraps the open/shut cycle around this same hutch body — called once, right
        /// after <see cref="ApplyReefSkin"/>, for every hutch <see cref="MaxWorlds.Arena.BackyardPath"/>
        /// built while loading the Reef. Every Reef shed IS one of the ticket's 13 named areas, so no
        /// per-area filter is needed here — "replaces each shed IN PLACE" falls out of this running for
        /// every hutch the Reef's own build produced. Idempotent (guards on <see cref="_isHatcheryClam"/>)
        /// so a stray second call can never double up the lid/band visuals.</summary>
        public void ApplyHatcheryClamBehavior()
        {
            if (_isHatcheryClam) return;
            _isHatcheryClam = true;
            _clamPhaseElapsed = 0f;
            _clamOpen = true;

            if (_label != null) _label.text = "HATCHERY CLAM";
            if (_spawner != null) _spawner.SetEmissionGateOpen(true);

            ReskinClamBody();
            BuildClamLid();
            BuildClamPhaseBand();
            // MV-1378: the bar (built earlier, in Build) and the phase band both draw over every nameplate.
            if (_barPivot != null)
                foreach (var c in _barPivot.GetComponentsInChildren<Canvas>(true))
                {
                    c.overrideSorting = true;
                    c.sortingOrder = ClamBarSortingOrder;
                }
            ApplyClamPhaseLook();
        }

        /// <summary>MV-1378: the doorway is installed by the map build, not by this class, so it is looked up
        /// lazily on the first tick and dressed once (amber ramp, hazard stripes, magenta glow strip).</summary>
        private void DressClamRampOnce()
        {
            if (_clamRampDressed) return;
            _clamDoor = FactoryDoorway.DoorFor(this);
            if (_clamDoor == null) return;
            _clamRampDressed = true;
            _clamDoor.DressAsClamRamp();
            _clamDoor.SetClamRampOpen(_clamOpen);
        }

        /// <summary>MV-1378: the sorting order the clam's bar canvases draw at (test seam).</summary>
        public int ClamBarSortOrder => _barCanvas != null ? _barCanvas.GetComponent<Canvas>().sortingOrder : 0;

        /// <summary>MV-1378: the bar's own RectTransform, for resolved-screen-rect assertions.</summary>
        public RectTransform ClamBarRect => _barCanvas;

        /// <summary>MV-1378: whichever side of the clam (screen-horizontal) the bar should sit on given where
        /// Max is — 0 while Max is further than <see cref="ClamBarYieldRadius"/>, else the sign pointing AWAY
        /// from Max along the camera's right axis (+1 if Max is dead-centre).</summary>
        private float ClamBarSide()
        {
            if (_camera == null) return 0f;
            if (_maxTransform == null)
            {
                var p = GameObject.FindGameObjectWithTag("Player");
                if (p == null) return 0f;
                _maxTransform = p.transform;
            }
            Vector3 d = _maxTransform.position - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude > ClamBarYieldRadius * ClamBarYieldRadius) return 0f;
            float along = Vector3.Dot(d, _camera.transform.right);
            return along > 0.01f ? -1f : 1f;
        }

        /// <summary>Advances the open/shut cycle (MV-1295) — public and dt-parameterized, same
        /// "no bare Update()" shape as <see cref="TickMobility"/>/<see cref="Pylon.TickCable"/>, so an
        /// EditMode test can drive many simulated seconds with no live Unity frame loop. A no-op unless
        /// <see cref="ApplyHatcheryClamBehavior"/> has run, or once this clam is dead — a destroyed
        /// clam's phase freezes rather than still flipping tells on a body <see cref="ApplyDestructionEffects"/>
        /// has already hidden.</summary>
        public void TickClamPhase(float dt)
        {
            if (!_isHatcheryClam || !IsAlive) return;
            DressClamRampOnce();

            _clamPhaseElapsed += dt;
            float cycle = ClamOpenSeconds + ClamShutSeconds;
            float t = Mathf.Repeat(_clamPhaseElapsed, cycle);
            bool open = t < ClamOpenSeconds;
            float phaseProgress = open ? t / ClamOpenSeconds : (t - ClamOpenSeconds) / ClamShutSeconds;

            if (open != _clamOpen)
            {
                _clamOpen = open;
                if (_spawner != null) _spawner.SetEmissionGateOpen(open);
                ApplyClamPhaseLook();
            }

            if (_clamBandFill != null) _clamBandFill.fillAmount = Mathf.Clamp01(phaseProgress);
        }

        /// <summary>The lid pose and glow tint for whichever phase <see cref="_clamOpen"/> currently
        /// names — called once on <see cref="ApplyHatcheryClamBehavior"/> (starting open) and again every
        /// time <see cref="TickClamPhase"/> flips the phase, never on every frame (nothing here needs to
        /// animate continuously; the ticket's own image shows two static poses, not a tween).</summary>
        private void ApplyClamPhaseLook()
        {
            if (_clamLidHinge != null)
                _clamLidHinge.localRotation = Quaternion.Euler(_clamOpen ? -ClamLidOpenAngle : 0f, 0f, 0f);

            if (_clamGlow != null) _clamGlow.enabled = _clamOpen;
            if (_clamDoor != null) _clamDoor.SetClamRampOpen(_clamOpen);
            coreColor = _clamOpen ? WorldMaterials.ReefCircuitPurple : WorldMaterials.ReefMetalDark;
            if (_clamBandFill != null)
                _clamBandFill.color = _clamOpen ? WorldMaterials.ReefCircuitCyan : WorldMaterials.ReefHazard;
        }

        /// <summary>The top shell, hinged at the back (ticket: "hinge at the back... lifted ~50 deg").
        /// A thin slab child of a pivot sitting at the body's own top-back edge, so rotating the PIVOT
        /// (not the slab) around local X lifts the slab's front edge — same "a hinge is a pivot, not a
        /// property on the thing it swings" shape every other rotated greybox part in this codebase
        /// uses. Cosmetic only, no collider — the body's own primitive still carries the real one.</summary>
        private void BuildClamLid()
        {
            if (_clamLidHinge != null) return;

            var hinge = new GameObject("ClamLidHinge").transform;
            hinge.SetParent(transform, false);
            hinge.localPosition = new Vector3(0f, 0.5f, -0.5f); // top-back edge, body's own unit-cube space

            // MV-1363: generated bevelled meshes only (no Unity Cube) in the Reef kit - dark hull-metal shell,
            // a brass rim proud of it, and a teal glow strip under the lip that shows while the clam is open.
            var lid = NewClamPart("ClamLid", hinge, CharacterMeshes.Bevelled(Vector3.one, 0.08f),
                WorldMaterials.M_HullPlate, new Vector3(0f, 0f, 0.5f), new Vector3(1f, 0.16f, 1f));
            NewClamPart("ClamRim", hinge, CharacterMeshes.Bevelled(Vector3.one, 0.03f),
                WorldMaterials.M_BrassRim, new Vector3(0f, -0.07f, 0.5f), new Vector3(1.03f, 0.04f, 1.03f));
            _clamGlow = NewClamPart("ClamGlow", hinge, CharacterMeshes.Bevelled(Vector3.one, 0.03f),
                WorldMaterials.M_Circuit_Cyan, new Vector3(0f, -0.1f, 0.5f), new Vector3(0.9f, 0.03f, 0.9f));
            _clamGlow.enabled = _clamOpen;

            _clamLidHinge = hinge;
        }

        /// <summary>MV-1363: one generated-mesh, collider-free cosmetic piece of the clam.</summary>
        private static Renderer NewClamPart(string partName, Transform parent, Mesh mesh, Material mat,
            Vector3 localPos, Vector3 localScale)
        {
            var go = new GameObject(partName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            if (mat != null) r.sharedMaterial = mat;
            // MV-1381: CharacterSkinDirector's one-shot sweep re-skins EVERY renderer under a MowerHutch as
            // painted-steel grey (Structure) - the real reason the clam read as a pale box. SelfDrivenTint is
            // its documented opt-out ("whoever drives a block owns it").
            go.AddComponent<SelfDrivenTint>();
            return r;
        }

        /// <summary>MV-1363: swaps the body's built-in Cube mesh for a bevelled unit box (same bounds, so the
        /// collider and every scale-derived size are unchanged) and gives it the dark hull-metal material.</summary>
        private void ReskinClamBody()
        {
            var mf = GetComponent<MeshFilter>();
            if (mf != null) mf.sharedMesh = CharacterMeshes.Bevelled(Vector3.one, 0.05f);
            var rend = GetComponent<Renderer>();
            if (rend != null)
            {
                Material mat = WorldMaterials.M_HullPlate;
                if (mat != null) rend.sharedMaterial = mat;
            }
            // MV-1381: dark hull metal (#2A3A44) - the per-renderer tint must agree with the material, so the
            // body never reads pale whichever of the two the platform honours.
            bodyColor = WorldMaterials.ReefHullPlate;
            if (GetComponent<SelfDrivenTint>() == null) gameObject.AddComponent<SelfDrivenTint>();
            TintBody();
            BuildClamBand();
        }

        /// <summary>MV-1381: a brass band round the body's middle with a row of rivets on each face.
        /// Children inherit the body's (w,h,d) scale, so the rivets cancel it to stay round.</summary>
        private void BuildClamBand()
        {
            NewClamPart("ClamBand", transform, CharacterMeshes.Bevelled(Vector3.one, 0.03f),
                WorldMaterials.M_BrassRim, new Vector3(0f, -0.1f, 0f), new Vector3(1.03f, 0.1f, 1.03f));
            Vector3 lossy = transform.lossyScale;
            if (Mathf.Abs(lossy.x) < 1e-4f || Mathf.Abs(lossy.y) < 1e-4f || Mathf.Abs(lossy.z) < 1e-4f) return;
            Mesh rivet = CharacterMeshes.Sphere(8);
            const float rivetDiameter = 0.08f;
            for (int face = 0; face < 4; face++)
            {
                Quaternion q = Quaternion.Euler(0f, face * 90f, 0f);
                for (int i = 0; i < 5; i++)
                {
                    float u = (i - 2) * 0.2f;
                    Vector3 local = q * new Vector3(u, -0.1f, 0.5f + 0.03f);
                    NewClamPart("ClamRivet", transform, rivet, WorldMaterials.M_BrassRim, local,
                        new Vector3(rivetDiameter / Mathf.Abs(lossy.x), rivetDiameter / Mathf.Abs(lossy.y),
                            rivetDiameter / Mathf.Abs(lossy.z)));
                }
            }
        }

        /// <summary>MV-1363: a small dark scorched plate left where a destroyed clam stood. World 2.4 m x 2.4 m,
        /// 0.04 m thick, its underside 0.01 m above the deck; generated mesh, scale cancelled for the body's own scale.</summary>
        private void BuildWreckPlate()
        {
            Vector3 lossy = transform.lossyScale;
            if (Mathf.Abs(lossy.x) < 1e-4f || Mathf.Abs(lossy.y) < 1e-4f || Mathf.Abs(lossy.z) < 1e-4f) return;
            const float thickness = 0.04f;
            float deckY = transform.position.y - lossy.y * 0.5f;
            var go = new GameObject("ClamWreckPlate");
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(transform.position.x, deckY + 0.01f + thickness * 0.5f, transform.position.z);
            go.transform.localScale = new Vector3(2.4f / Mathf.Abs(lossy.x), thickness / Mathf.Abs(lossy.y), 2.4f / Mathf.Abs(lossy.z));
            go.AddComponent<MeshFilter>().sharedMesh = CharacterMeshes.Bevelled(Vector3.one, 0.1f);
            var r = go.AddComponent<MeshRenderer>();
            Material mat = WorldMaterials.M_MetalDark;
            if (mat != null) r.sharedMaterial = mat;
            var mpb = new MaterialPropertyBlock();
            mpb.SetColor("_BaseColor", new Color(0.02f, 0.02f, 0.025f));
            r.SetPropertyBlock(mpb);
            _wreckPlate = r;
        }

        /// <summary>MV-1363: true for a renderer riding in the Robots container the spawner parents under this
        /// body - those robots must keep fighting after the shed dies, so the hide-everything sweep skips them.</summary>
        private bool IsRobotRenderer(Renderer r)
        {
            for (Transform t = r.transform; t != null && t != transform; t = t.parent)
                if (t.name == "Robots" || t.GetComponent<RobotEnemy>() != null) return true;
            return false;
        }

        /// <summary>The rim-light band (ticket: "a light band round the shell's rim that fills as the
        /// phase runs") — the exact same world-space <see cref="Image.Type.Filled"/> idiom
        /// <see cref="BuildHealthBar"/> already uses, parented to the SAME <see cref="_barPivot"/> (so it
        /// billboards and shows/hides together with the health bar for free) and sitting just under it.</summary>
        private void BuildClamPhaseBand()
        {
            if (_clamBandFill != null || _barPivot == null) return;

            var canvasGo = new GameObject("ClamPhaseBand", typeof(Canvas));
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var crt = (RectTransform)canvasGo.transform;
            crt.SetParent(_barPivot, false);
            crt.sizeDelta = new Vector2(BarPixelWidth, ClamBandPixelHeight);
            float canvasScale = WorldBar.CanvasScaleFor(BarWorldWidth, BarPixelWidth);
            crt.localScale = Vector3.one * canvasScale;
            float barWorldHeight = BarPixelHeight * canvasScale;
            float bandWorldHeight = ClamBandPixelHeight * canvasScale;
            crt.localPosition = new Vector3(0f, -(barWorldHeight * 0.5f + ClamBandGapWorld + bandWorldHeight * 0.5f), 0f);

            var bg = NewImage(crt, HudTextures.RoundedBox(24, 0.5f), new Color(0f, 0f, 0f, 0.6f));
            bg.type = Image.Type.Sliced;
            var bgRect = bg.rectTransform;
            bgRect.anchorMin = Vector2.zero; bgRect.anchorMax = Vector2.one;
            bgRect.offsetMin = Vector2.zero; bgRect.offsetMax = Vector2.zero;

            _clamBandFill = NewImage(crt, HudTextures.RoundedBox(24, 0.5f), WorldMaterials.ReefCircuitCyan);
            _clamBandFill.type = Image.Type.Filled;
            _clamBandFill.fillMethod = Image.FillMethod.Horizontal;
            _clamBandFill.fillOrigin = (int)Image.OriginHorizontal.Left;
            _clamBandFill.fillAmount = 0f;
            var fRect = _clamBandFill.rectTransform;
            fRect.anchorMin = Vector2.zero; fRect.anchorMax = Vector2.one;
            fRect.offsetMin = new Vector2(2f, 2f); fRect.offsetMax = new Vector2(-2f, -2f);
        }

        /// <summary>Re-read the Factory-health slider and retune this hutch live (YT-126). Raising it
        /// gives headroom, not a heal; lowering clamps. Same contract as PlayerHealth.RefreshMax.</summary>
        public void RefreshMax()
        {
            if (_health == null) return;
            _health.Retune(BaseHealth);
            if (_barFill != null) _barFill.fillAmount = Normalized;
        }

        /// <summary>Wires this hutch into the mobile-shed capability (MV-548), resolved from
        /// <see cref="MaxWorlds.Arena.Map.WorldShed.mobile"/>. Called by
        /// <see cref="MaxWorlds.Arena.Map.MapRuntime"/> right after <c>AddComponent&lt;MowerHutch&gt;</c>
        /// — <em>after</em> a <see cref="CharacterController"/> has already been added to the body for a
        /// mobile shed, never by the hutch itself, which has no opinion on whether its own body carries
        /// one. Public (same reasoning as <see cref="Build"/>) so an EditMode test can drive it directly.
        /// A static shed (the default — this is never called) stays in <see cref="ShedMobility.Grounded"/>
        /// forever; <see cref="TickMobility"/> is a no-op without it.</summary>
        public void ConfigureMobility(bool mobile)
        {
            _mobile = mobile;
            if (!_mobile) return;
            _cc = GetComponent<CharacterController>();
            _groundY = transform.position.y;
            _lastFinitePosition = transform.position;
            _pursuitStandoff = ResolvePursuitStandoff();
            // MV-618: seeded full so the very first contact ever made isn't an instant free hit —
            // same convention RobotEnemy's own _contactCooldownTimer uses.
            _contactCooldownTimer = RobotCompositionTuning.DefaultContactCooldown;
        }

        /// <summary>MV-1022: this shed's own centre-to-centre pursuit distance, resolved from its
        /// ACTUAL world capsule size rather than a flat authored constant — <see cref="_cc"/>'s radius
        /// scaled by <c>lossyScale</c>'s larger XZ axis, the same formula
        /// <see cref="MaxWorlds.Core.CharacterControllerSafety.CanCreate"/> already uses for PhysX's own
        /// world-scaled radius, so this and the create-guard can never disagree about how big the shed's
        /// capsule actually is. Falls back to the old flat 2 m only if this hutch somehow has no
        /// <see cref="CharacterController"/> (a test fixture that skips the collider, same fallback
        /// <see cref="MoveBody"/> already has) — never true for a shed <see cref="MaxWorlds.Arena.Map.MapRuntime"/>
        /// built.</summary>
        private float ResolvePursuitStandoff()
        {
            if (_cc == null) return 2f;
            Vector3 scale = transform.lossyScale;
            float shedWorldRadius = _cc.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            return shedWorldRadius + EnemyArchetype.PlayerRadius + PursuitSurfaceClearance;
        }

        /// <summary>Bounds a pursuing mobile shed to the area it was authored inside (MV-683), the same
        /// <c>map.ZoneAt(e.x, e.z).Footprint</c> convention <see cref="MaxWorlds.Bosses.BigBermudaBoss.SetWakeArea"/>
        /// already uses for a boss's wake area. Called by <see cref="MaxWorlds.Arena.Map.MapRuntime"/>
        /// right after <see cref="ConfigureMobility"/> for a mobile shed; a hutch this is never called on
        /// (a static shed, or a test fixture driving <see cref="TickMobility"/> directly) is never
        /// clamped. Public so an EditMode test can drive it directly, same reasoning as <see cref="Build"/>.</summary>
        public void SetAreaFootprint(Rect footprint)
        {
            _areaFootprint = footprint;
            _hasAreaFootprint = true;
        }

        private void Awake() => Build();

        /// <summary>
        /// Construct the health model, spawner link, cover layer, body tint, bar, core and label.
        /// Called from Awake; exposed publicly (MV-464) so an EditMode test can invoke it directly —
        /// Awake never runs as a side effect of AddComponent outside Play mode.
        /// </summary>
        public void Build()
        {
            _health = new DestructibleHealth(BaseHealth);
            _health.Destroyed += OnDestroyed;
            _spawner = GetComponent<EnemySpawner>();
            _camera = Camera.main;

            // In Awake, not Start: the map builds its factories inside BackyardPath.Awake, so by the
            // time anything's Start runs (the HUD's, the boss's) the census is complete and can be
            // trusted to say how many sources this run has.
            FactoryCensus.Register(this);

            // The hutch breaks sight-lines (YT-83), and it has to — the shed (YT-75) is 2.4 m of
            // plank wall built AROUND it as pure scenery with no collider of its own. It is the most
            // obviously hideable-behind object in the yard, and without this it would be the one
            // thing that didn't work. Players would call that a bug and they'd be right. Note that
            // LineOfSight lets you see the thing you're aiming AT, so putting the factory on the
            // cover layer doesn't make it immune to the blaster that has to destroy it.
            CoverLayer.Assign(gameObject);

            TintBody();
            BuildHealthBar();
            BuildCore();
            BuildLabel();

            // Straight away, so the badge and the core are never drawn for even one frame on a
            // factory the player hasn't found yet (YT-107).
            ApplyDiscovery();
        }

        /// <summary>
        /// Show the tells only once this factory has been found (YT-107).
        ///
        /// The BODY is not hidden — it is a three-metre orange building, and a building that pops
        /// into existence when you cross a line is worse than one you simply hadn't looked at yet.
        /// What gets hidden is everything that reads THROUGH the level: the name badge and health bar
        /// float 2.7 m up, clear of the 2.4 m shed walls, and the core's pulsing cyan is designed to
        /// pull the eye from across the yard. Those are what told you where the objective was before
        /// you had been anywhere.
        ///
        /// One expression rather than a flag flipped in two places, and it folds in the destroyed
        /// case: a dead factory has no tells either.
        /// </summary>
        private void ApplyDiscovery()
        {
            bool show = Discoverable.FoundOn(this) && IsAlive;

            if (_barPivot != null && _barPivot.gameObject.activeSelf != show)
                _barPivot.gameObject.SetActive(show);
            if (_core != null && _core.gameObject.activeSelf != show)
                _core.gameObject.SetActive(show);
        }

        private void Start()
        {
            // Emit in Start so the HUD (subscribed in OnEnable) reliably catches it, switching
            // its arena tracker off the kill stand-in and onto real factory-destruction signals —
            // and, since YT-92, counting how many factories the run actually has.
            HudSignals.EmitFactoryRegistered();
        }

        /// <summary>The factory's OBJECT is going away — the scene is being torn down. Not the same
        /// thing as the player breaking it (that keeps the GameObject alive so the robots it already
        /// spawned can keep fighting), so this is the one place the census is told to forget rather
        /// than to count a kill.</summary>
        private void OnDestroy() => FactoryCensus.Forget(this);

        /// <summary>MV-1680/MV-1681: a shed is fed by any pylon naming its id; the red lock dome shows while one
        /// stands, and the shed and its guns are completely immune while it does.</summary>
        public bool IsShielded => Pylon.LiveFeedersOf(Id) > 0;
        public void OnShieldBlocked(Vector3 point) => _lockDome?.FlashBlocked();

        private RelayDome _lockDome;
        private readonly DeviceDetonation _detonation = new DeviceDetonation();

        /// <summary>MV-1681: advances the pylon-detonation fuse. Public and dt-parameterised so an EditMode test
        /// can drive it. When the fuse completes the shed dies through its ordinary destroyed path.</summary>
        public void TickDetonation(float dt)
        {
            if (_health == null) return;
            if (_detonation.Tick(dt, Id, IsAlive, transform)) _health.TakeDamage(_health.Current);
        }

        /// <summary>MV-1548: the fittings riding this shed (registered by <see cref="ShedFitting.Bind"/>).</summary>
        public System.Collections.Generic.List<ShedFitting> Fittings { get; } = new System.Collections.Generic.List<ShedFitting>();

        public void TakeDamage(in DamageInfo info)
        {
            if (!IsAlive) return;
            if (!DamageRules.Applies(info.Attacker, Team)) return; // robots can't wreck their own factory

            // MV-1681: completely immune while any feeding pylon stands.
            if (IsShielded)
            {
                HudSignals.EmitDomeBlocked(info.Point);
                OnShieldBlocked(info.Point);
                return;
            }

            // MV-1295: a shut Hatchery Clam refuses the hit entirely (x0) — fired INSTEAD of EmitDamage,
            // never alongside it, same "deflected" shape as ShieldDeflected/DomeBlocked (MV-1281/MV-1284).
            // The "SHUT" callout reuses EmitPickup's own floating-text path, same as Banner()'s "GATE OPEN".
            if (_isHatcheryClam && !_clamOpen)
            {
                HudSignals.EmitDomeBlocked(info.Point);
                HudSignals.EmitPickup(transform.position + Vector3.up * 2f, "SHUT", barColor);
                return;
            }

            // MV-1548: guns first — body is shielded while any fitting lives.
            if (ShedFitting.AbsorbBodyHit(Fittings, info, transform.position)) return;

            HudSignals.EmitDamage(transform.position + Vector3.up * 2f, info.Amount);
            _tookDamage = true; // MV-548: a mobile shed's Grounded->LiftOff trigger, first hit ever
            _health.TakeDamage(info.Amount);
        }

        private void OnDestroyed()
        {
            if (_lockDome != null) { _lockDome.Discard(); _lockDome = null; }

            // Death-throes surge (YT-182): fire BEFORE the post-destruction switch below — the
            // wreck coughs up one last wave (and, on a roll, a tougher "elite") so breaking the
            // source lands as a spike of danger instead of the quietest moment in the fight. Never
            // replayed on a checkpoint restore (see ApplyCheckpointDestroyed) — that would spawn a
            // fresh wave of enemies out of nowhere on RESUME for a kill the player already earned.
            // MV-1681: a detonation fires none - its 4 m blast killed the nearby robots instead.
            if (_spawner != null && !_detonation.Detonated) _spawner.SpawnSurge();

            ApplyDestructionEffects();

            // The destruction VFX hangs off this signal (CombatVfx, YT-48), and the pickup banner is
            // the exact-shed drop — both a live kill only, never replayed on a checkpoint restore
            // (see ApplyCheckpointDestroyed): a resume must not re-grant loot the player already
            // banked on the run that actually destroyed this shed.
            HudSignals.EmitFactoryDestroyed(transform.position, transform);
            HudSignals.EmitPickup(transform.position + Vector3.up * 2.4f, Banner(), barColor);
        }

        /// <summary>MV-922: everything a death does to this shed EXCEPT the death-throes surge and the
        /// pickup drop/HUD signal (<see cref="OnDestroyed"/>'s own remaining lines) — pulled out, same
        /// shape as <see cref="Replicator.ApplyDestructionEffects"/>, so <see cref="ApplyCheckpointDestroyed"/>
        /// can silently re-apply a checkpoint's already-recorded destruction (a resume rebuilding the
        /// level from scratch) without re-surging enemies or re-granting loot the player already banked
        /// on the run that actually earned it.</summary>
        private void ApplyDestructionEffects()
        {
            // MV-456: the shed area is a renewable cell faucet — a destroyed source drops to a slow
            // steady trickle instead of stopping outright (it used to call Stop(), which latches
            // production off for good, YT-100). Not enabled = false either: dev mode re-asserts
            // `enabled` on every spawner every frame, so switching the component off stopped this
            // factory for exactly one frame and it produced robots at the FULL rate for the rest of
            // the run.
            // MV-1681: and no trickle any more - a destroyed device makes nothing more. Stop() is owned state, so
            // dev mode re-asserting `enabled` cannot resurrect it (YT-100).
            if (_spawner != null) _spawner.Stop();
            if (gate != null) gate.Unlock();                      // one key turned; the gate counts
            FactoryCensus.ReportDestroyed(this);                  // ...and the boss listens to that

            // MV-548: a mobile shed's wreck drops to the ground at wherever it currently is — X/Z stay
            // exactly where it died mid-pursuit; only the hover Y is undone. TickMobility never runs
            // again once IsAlive is false, so nothing re-lifts it after this.
            if (_mobile)
            {
                Vector3 grounded = new Vector3(transform.position.x, _groundY, transform.position.z);
                NanMoveLog.GuardedWrite(transform, grounded, name, "MowerHutch.ApplyDestructionEffects", 0f);
            }

            // The source is gone: hide the body, collider, and bar — but keep the GameObject
            // ALIVE, because the robots it already spawned are parented here and must keep
            // fighting until the player clears them (deactivating the GO would freeze them).
            // MV-1363: hide EVERY renderer this shed owns, not just the body - the clam's lid/rim/glow and any
            // other dressing child used to stay behind as a pale box. Robots the shed spawned (parented here)
            // are skipped. Each is marked permanently hidden so the area gate never re-enables it (MV-972).
            if (_isHatcheryClam) BuildWreckPlate();
            foreach (var rend in GetComponentsInChildren<Renderer>(true))
            {
                if (rend == _wreckPlate || IsRobotRenderer(rend)) continue;
                rend.enabled = false;
                MapStaticBatchRoot.Active?.MarkPermanentlyHidden(rend);
            }
            var col = GetComponent<Collider>();
            if (col != null) col.enabled = false;
            if (_barPivot != null) _barPivot.gameObject.SetActive(false);
            if (_core != null)
            {
                // MV-715: a Hydroponic Reactor's bio-glow bloom dies dark, not just hidden — PulseCore
                // never runs again once IsAlive is false, so without this the core's MaterialPropertyBlock
                // would keep whatever emissive value it last pulsed to, and anything that re-showed the
                // core (or read its property block directly, e.g. a test) would see a live bloom on a
                // dead reactor. Same MaterialPropertyBlock path PulseCore/TintBody already use.
                if (_coreMpb == null) _coreMpb = new MaterialPropertyBlock();
                _core.GetPropertyBlock(_coreMpb);
                _coreMpb.SetColor("_EmissionColor", Color.black);
                _core.SetPropertyBlock(_coreMpb);
                _core.gameObject.SetActive(false);
            }
        }

        /// <summary>MV-922: silently applies a checkpoint's already-recorded destruction — called once,
        /// on RESUME, by <see cref="FactoryCensus.ApplyCheckpointDestroyedShedIds"/> against whichever of
        /// the freshly-rebuilt level's sheds carry an id the checkpoint already marked destroyed. Skips
        /// the live-combat <see cref="OnDestroyed"/> path's surge/pickup-drop/HUD signal entirely (via
        /// <see cref="DestructibleHealth.SilentlyDestroy"/> instead of <see cref="TakeDamage"/>) — a
        /// resume is restoring history, not scoring a new kill. Same shape as
        /// <see cref="Replicator.ApplyCheckpointDestroyed"/>.</summary>
        public void ApplyCheckpointDestroyed()
        {
            if (_health == null || !_health.IsAlive) return;
            _health.SilentlyDestroy();
            ApplyDestructionEffects();
        }

        /// <summary>What the kill shouts. With one factory, breaking it opens the gate, and saying so
        /// IS the teaching beat. With two, shouting "GATE OPEN" on the first kill would be a lie — the
        /// way is still shut — and a lie at the exact moment the player is looking for confirmation is
        /// worse than silence. So it reports the objective instead, and only the last one opens a gate.
        /// Read after <see cref="SubZoneGate.Unlock"/>, so the count already includes this death.</summary>
        private string Banner() =>
            gate != null && gate.KeysRemaining > 0
                ? $"{gate.Keys - gate.KeysRemaining} OF {gate.Keys} DOWN"
                : "GATE OPEN";

        private void Update()
        {
            if (IsAlive) RelayDome.Sync(ref _lockDome, transform, Id, Fittings);
            TickDetonation(Time.deltaTime);
            if (_isHatcheryClam) TickClamPhase(Time.deltaTime);

            if (!_mobile || !IsAlive) return;

            if (_pursuitTarget == null)
            {
                var p = GameObject.FindGameObjectWithTag("Player");
                if (p == null) return;
                _pursuitTarget = p.transform;
                _pursuitDamageable = p.GetComponent<IDamageable>();
            }

            TickMobility(Time.deltaTime, _pursuitTarget.position, _pursuitDamageable);
        }

        /// <summary>Advances the mobile-shed state machine one step (MV-548). Public and explicitly
        /// dt/target-parameterized — like <see cref="Build"/>/<see cref="RefreshMax"/> — so an EditMode
        /// test can drive it directly with a synthetic Max and an explicit <paramref name="dt"/> rather
        /// than needing a live scene and <see cref="Time.deltaTime"/>. A no-op for a static shed
        /// (<see cref="ConfigureMobility"/> never called with <c>true</c>) or a dead one.
        /// <paramref name="target"/> is who Pursuit's contact damage lands on — optional, since Grounded
        /// and LiftOff never read it; a test exercising only lift-off/standoff timing can leave it
        /// null.</summary>
        public void TickMobility(float dt, Vector3 targetPosition, IDamageable target = null)
        {
            if (!_mobile || !IsAlive) return;

            // MV-1043: the shed's own transform may have gone non-finite off a prior tick's movement
            // (a CCT depenetration against a coincident capsule, or any other unguarded write) — restore
            // it from the last known-finite position before doing anything else this tick.
            if (!CharacterControllerSafety.IsFinite(transform.position))
            {
                NanMoveLog.Record(name, "MowerHutch.TickMobility", Vector3.zero, transform.position, dt,
                    $"state={_mobilityState}");
                if (_cc != null) CharacterControllerSafety.SafeReposition(_cc, _lastFinitePosition, "MowerHutch.TickMobility");
                else transform.position = _lastFinitePosition;
            }

            // A non-finite targetPosition is refused outright rather than trusted to arithmetic that
            // happens to be safe against it (Vector3.normalized/Mathf.Min both degrade gracefully, but
            // that's incidental — see this ticket's own test doc comment).
            if (!CharacterControllerSafety.IsFinite(targetPosition))
            {
                NanMoveLog.Record(name, "MowerHutch.TickMobility", Vector3.zero, transform.position, dt,
                    $"state={_mobilityState} nonFiniteTarget={targetPosition}");
                return;
            }

            switch (_mobilityState)
            {
                case ShedMobility.Grounded:
                    if (ShouldLiftOff(targetPosition))
                    {
                        _mobilityState = ShedMobility.LiftOff;
                        _liftTimer = 0f;
                        HudSignals.EmitShedLiftOff(transform.position);
                    }
                    break;
                case ShedMobility.LiftOff:
                    TickLiftOff(dt);
                    break;
                case ShedMobility.Pursuit:
                    TickPursuit(dt, targetPosition, target);
                    break;
            }

            // MV-683: applied after every state's own movement (standoff-close AND hutch-to-hutch
            // separation both call MoveBody above) rather than inside MoveBody itself — MoveBody has no
            // opinion on area bounds, only on not tunnelling through solid geometry.
            ClampToArea();

            // MV-1022: last, so it catches whatever the state's own movement AND the area leash just did
            // this tick — the safety net of last resort, not a state the shed is ever meant to reach.
            ClampToGroundY(dt);

            if (CharacterControllerSafety.IsFinite(transform.position))
                _lastFinitePosition = transform.position;
        }

        /// <summary>MV-683's leash: holds this hutch's X/Z inside the area it was authored inside
        /// (<see cref="SetAreaFootprint"/>), the one thing real wall collision (<see cref="MoveBody"/>'s
        /// <see cref="CharacterControllerMotion.SafeMove"/>) does NOT stop it walking through — an open
        /// gate's doorway. A no-op with no footprint set (<see cref="_hasAreaFootprint"/> false).
        ///
        /// MV-1022: routed through <see cref="MoveBody"/> (a real <see cref="CharacterControllerMotion.SafeMove"/>
        /// sweep) rather than a raw <c>transform.position</c> write — the only other raw write on a live
        /// mobile shed was here; every other mover (lift, standoff-close, hutch separation) already went
        /// through <see cref="MoveBody"/>.</summary>
        private void ClampToArea()
        {
            if (!_hasAreaFootprint) return;
            Vector3 p = transform.position;
            float x = Mathf.Clamp(p.x, _areaFootprint.xMin, _areaFootprint.xMax);
            float z = Mathf.Clamp(p.z, _areaFootprint.yMin, _areaFootprint.yMax);
            if (x != p.x || z != p.z) MoveBody(new Vector3(x - p.x, 0f, z - p.z));
        }

        /// <summary>MV-1022: a mobile shed's body must never sink below the ground height it was
        /// authored at (<see cref="_groundY"/>) while alive — none of this state machine's own Y math
        /// (Grounded holds it, TickLiftOff only ever raises it toward <see cref="LiftHeight"/>, Pursuit
        /// never touches Y at all) intends it to drop, but a <see cref="CharacterControllerMotion.SafeMove"/>
        /// sweep can still resolve a step-down or overlap push against real geometry — the exact
        /// TestFlight a20/a23 fall/bounce loop this ticket exists to close off, whatever the actual
        /// mechanism turns out to be. Snapped back to <see cref="_groundY"/> the instant it happens, and
        /// logged once via <see cref="FallEventLog"/> (MV-955's "next live fall names its own cause" ring
        /// buffer) so a device-only recurrence still leaves evidence.</summary>
        private void ClampToGroundY(float dt)
        {
            Vector3 p = transform.position;
            if (p.y >= _groundY) return;

            Vector3 recovered = new Vector3(p.x, _groundY, p.z);
            // MV-1043: p.x/p.z can themselves already be non-finite (the exact case this clamp's own
            // p.y >= _groundY guard can't catch, since a NaN p.y compares false against everything) —
            // guarded so this never becomes a second write path that turns a partial NaN into a full one.
            if (!NanMoveLog.GuardedWrite(transform, recovered, name, "MowerHutch.ClampToGroundY", dt))
                return;
            FallEventLog.Record("shed", EnemyNavigation.Map, p, recovered, dt);
        }

        /// <summary>Grounded's own exit condition (MV-548 state table): the area has to be ACTIVE —
        /// reusing <see cref="Discoverable.FoundOn"/>, the same "has the player actually encountered
        /// this" gate <see cref="ApplyDiscovery"/> already uses, rather than a second area-tracking
        /// concept — AND either this shed has taken its first hit, or Max has closed to within
        /// <see cref="MobilityTriggerRadius"/>.</summary>
        private bool ShouldLiftOff(Vector3 targetPosition)
        {
            if (!Discoverable.FoundOn(this)) return false;
            if (_tookDamage) return true;
            Vector3 to = targetPosition - transform.position; to.y = 0f;
            return to.magnitude <= MobilityTriggerRadius;
        }

        private void TickLiftOff(float dt)
        {
            _liftTimer = Mathf.Min(_liftTimer + dt, LiftDuration);
            float t = _liftTimer / LiftDuration;
            float targetY = _groundY + LiftHeight * t;
            float dy = targetY - transform.position.y;
            if (Mathf.Abs(dy) > 1e-6f) MoveBody(Vector3.up * dy);

            ApplyLiftTell(t);

            if (_liftTimer >= LiftDuration) _mobilityState = ShedMobility.Pursuit;
        }

        private void TickPursuit(float dt, Vector3 targetPosition, IDamageable target)
        {
            // MV-618: every Pursuit tick, not just once at standoff — an approaching hutch still
            // needs to stay clear of one already parked on the ring, same as the follow-then-separate
            // order Sentinel.SeparateFromOtherSentinels uses.
            SeparateFromOtherPursuingHutches(dt);

            Vector3 to = targetPosition - transform.position; to.y = 0f;
            float dist = to.magnitude;

            // Ticked every Pursuit frame regardless of range (MV-618, same as RobotEnemy's
            // TickContactTouch) so the cooldown keeps counting down while it's still closing in.
            _contactCooldownTimer -= dt;

            // MV-912: contact damage lands on anything on the player's side the hutch is actually
            // touching — Max (the pursuit target) AND any deployed Sentinel within the same standoff
            // ring — not only the pursuit target. This never changes WHERE the hutch walks: pursuit
            // still homes on targetPosition (Max) alone, so a Sentinel standing elsewhere is never
            // chased, only hit if the hutch's own path toward Max brings it into range.
            TryDealContactDamageToNearby(to, dist, target);

            if (dist <= _pursuitStandoff) return;

            Vector3 dir = to.normalized;
            float step = Mathf.Min(PursuitSpeed * dt, dist - _pursuitStandoff);
            if (step > 0f) MoveBody(dir * step);
        }

        /// <summary>MV-912: widens MV-618's contact damage from "the pursuit target only" to "the
        /// pursuit target (Max) AND every deployed <see cref="Sentinel"/> within the same
        /// <see cref="_pursuitStandoff"/> contact range" — the shed still only ever pursues Max
        /// (<paramref name="target"/>/<paramref name="to"/>/<paramref name="dist"/> are unchanged from
        /// MV-618), a Sentinel is hit only when the hutch's own movement toward Max happens to bring it
        /// into range. One shared <see cref="_contactCooldownTimer"/> for the whole hutch, exactly as
        /// MV-618 tuned — this widens WHO can be hit on an eligible tick, not how often the hutch gets
        /// to hit at all. No-op while the cooldown hasn't elapsed, same gate MV-618 used.</summary>
        private void TryDealContactDamageToNearby(Vector3 to, float dist, IDamageable target)
        {
            if (_contactCooldownTimer > 0f) return;

            bool hitAny = false;

            if (target != null && target.IsAlive && dist <= _pursuitStandoff)
            {
                DealContactDamage(target, to);
                hitAny = true;
            }

            IReadOnlyList<Sentinel> sentinels = Sentinel.Active;
            for (int i = 0; i < sentinels.Count; i++)
            {
                Sentinel sentinel = sentinels[i];
                if (sentinel == null || !sentinel.IsAlive) continue;
                Vector3 toSentinel = sentinel.transform.position - transform.position; toSentinel.y = 0f;
                if (toSentinel.magnitude > _pursuitStandoff) continue;
                DealContactDamage(sentinel, toSentinel);
                hitAny = true;
            }

            if (hitAny) _contactCooldownTimer = RobotCompositionTuning.DefaultContactCooldown;
        }

        /// <summary>Brute-pace contact damage (MV-618, Lee: "they don't do any damage... as much
        /// damage as a brute") — <see cref="ContactDamage"/> to one damageable already confirmed in
        /// range by <see cref="TryDealContactDamageToNearby"/>.</summary>
        private void DealContactDamage(IDamageable target, Vector3 to)
        {
            Vector3 dir = to.sqrMagnitude > 1e-8f ? to.normalized : Vector3.forward;
            target.TakeDamage(new DamageInfo(ContactDamage, transform.position, dir, Team.Enemy));
        }

        /// <summary>MV-618: keeps this hutch at least <see cref="MinHutchSeparation"/> from every OTHER
        /// pursuing hutch, every Pursuit tick — not just at deploy time. TickPursuit's own standoff-close
        /// step walks every pursuing hutch onto the same ring around Max with no regard for its
        /// neighbours, so several converging at once used to merge into one stack; this pushes them back
        /// apart using <see cref="AbilityTuning.SentinelSeparationStep"/>'s nearest-neighbour repulsion —
        /// the same approach already landed for deployed sentinels (MV-615) — rather than a second copy
        /// of the maths. Grounded/lifting/dead hutches, and hutches other than this one, are excluded so a
        /// shed that hasn't woken yet never shoves a pursuing one off its line.</summary>
        private void SeparateFromOtherPursuingHutches(float dt)
        {
            s_otherPursuerPositions.Clear();
            IReadOnlyList<MowerHutch> all = FactoryCensus.All;
            for (int i = 0; i < all.Count; i++)
            {
                MowerHutch h = all[i];
                if (h == null || h == this || !h.IsAlive) continue;
                if (!h._mobile || h._mobilityState != ShedMobility.Pursuit) continue;
                s_otherPursuerPositions.Add(h.transform.position);
            }
            if (s_otherPursuerPositions.Count == 0) return;

            Vector3 next = AbilityTuning.SentinelSeparationStep(transform.position, s_otherPursuerPositions,
                MinHutchSeparation, PursuitSeparationSpeed, dt);
            if (next != transform.position) MoveBody(next - transform.position);
        }

        /// <summary>MV-386's own hardening, not a raw <c>cc.Move</c> — the shed must never tunnel through
        /// a wall, cover, gate or another shed any more than Big Bermuda does. Falls back to a direct
        /// transform move only if this body somehow has no <see cref="CharacterController"/> (never true
        /// for a shed <see cref="MaxWorlds.Arena.Map.MapRuntime"/> built, but keeps a test fixture that
        /// skips the collider from silently doing nothing).</summary>
        private void MoveBody(Vector3 displacement)
        {
            if (_cc != null) CharacterControllerMotion.SafeMove(_cc, displacement);
            else transform.position += displacement;
        }

        /// <summary>The greybox lift-off tell (MV-548): a bright pulse toward the body's damaged-flash
        /// white as it rises, fading back to its own tint once fully hovering. Real dust/debris and a
        /// rumble are VFX/audio work for a later pass — <see cref="HudSignals.EmitShedLiftOff"/> is the
        /// hook already in place for it, the same decoupling <see cref="OnDestroyed"/>'s
        /// <see cref="HudSignals.EmitFactoryDestroyed"/> uses.</summary>
        private void ApplyLiftTell(float t)
        {
            var rend = GetComponent<Renderer>();
            if (rend == null) return;
            if (_bodyMpb == null) _bodyMpb = new MaterialPropertyBlock();
            rend.GetPropertyBlock(_bodyMpb);
            Color tint = Color.Lerp(bodyColor, Color.white, 0.5f * Mathf.Sin(t * Mathf.PI));
            _bodyMpb.SetColor("_BaseColor", tint);
            rend.SetPropertyBlock(_bodyMpb);
        }

        private void LateUpdate()
        {
            ApplyDiscovery();

            if (_barFill != null) _barFill.fillAmount = Normalized;
            if (_barPivot != null && _camera != null)
            {
                // Billboard the health bar toward the fixed camera.
                _barPivot.rotation = Quaternion.LookRotation(
                    _barPivot.position - _camera.transform.position, Vector3.up);
                if (_isHatcheryClam)
                {
                    // MV-1378: step aside from Max (set absolute each frame, so it can never drift).
                    _barPivot.localPosition = _barBaseLocalPos;
                    float side = ClamBarSide();
                    if (side != 0f) _barPivot.position += _camera.transform.right * (side * ClamBarSideShift);
                }
            }
            PulseCore();
        }

        private void PulseCore()
        {
            if (_core == null) return;
            // Bright, breathing emission so the eye is pulled to "shoot here". Beats faster as the
            // factory nears death to sell that it's about to blow.
            float urgency = Mathf.Lerp(2f, 7f, 1f - Normalized);
            float pulse = 0.5f + 0.5f * Mathf.Abs(Mathf.Sin(Time.time * urgency));
            _core.GetPropertyBlock(_coreMpb);
            _coreMpb.SetColor("_BaseColor", coreColor);
            _coreMpb.SetColor("_EmissionColor", coreColor * (1.5f + 2.5f * pulse));
            _core.SetPropertyBlock(_coreMpb);
        }

        private void TintBody()
        {
            var rend = GetComponent<Renderer>();
            if (rend == null) return;
            var mpb = new MaterialPropertyBlock();
            rend.GetPropertyBlock(mpb);
            mpb.SetColor("_BaseColor", bodyColor);
            rend.SetPropertyBlock(mpb);
        }

        private void BuildHealthBar()
        {
            var pivotGo = new GameObject("FactoryHealthBar");
            _barPivot = pivotGo.transform;
            _barPivot.SetParent(transform, false);

            // The body is a cube scaled (3, 2, 3), and a child inherits that. Cancel it here so
            // everything below is authored in plain metres — otherwise the bar's own scale gets
            // multiplied by the body's and it renders many metres wide (YT-71).
            Vector3 body = transform.lossyScale;
            _barPivot.localScale = WorldBar.Unscale(body);
            _barPivot.localPosition = new Vector3(
                0f, WorldBar.LocalOffsetY(BarHeightAboveCentre, body.y), 0f);
            _barBaseLocalPos = _barPivot.localPosition;

            var canvasGo = new GameObject("Canvas", typeof(Canvas));
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var crt = (RectTransform)canvasGo.transform;
            crt.SetParent(_barPivot, false);
            crt.sizeDelta = new Vector2(BarPixelWidth, BarPixelHeight);
            crt.localScale = Vector3.one * WorldBar.CanvasScaleFor(BarWorldWidth, BarPixelWidth);
            _barCanvas = crt;

            var bg = NewImage(crt, HudTextures.RoundedBox(24, 0.5f), new Color(0f, 0f, 0f, 0.6f));
            bg.type = Image.Type.Sliced;
            var bgRect = bg.rectTransform;
            bgRect.anchorMin = Vector2.zero; bgRect.anchorMax = Vector2.one;
            bgRect.offsetMin = Vector2.zero; bgRect.offsetMax = Vector2.zero;

            _barFill = NewImage(crt, HudTextures.RoundedBox(24, 0.5f), barColor);
            _barFill.type = Image.Type.Filled;
            _barFill.fillMethod = Image.FillMethod.Horizontal;
            _barFill.fillOrigin = (int)Image.OriginHorizontal.Left;
            _barFill.fillAmount = 1f;
            var fRect = _barFill.rectTransform;
            fRect.anchorMin = Vector2.zero; fRect.anchorMax = Vector2.one;
            fRect.offsetMin = new Vector2(3f, 3f); fRect.offsetMax = new Vector2(-3f, -3f);
        }

        private static Image NewImage(Transform parent, Sprite sprite, Color color)
        {
            var go = new GameObject("Bar", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            img.material = WorldHealthBar.OnTopMaterial; // MV-1652: bars draw over Reef geometry
            return img;
        }

        /// <summary>The glowing 'vulnerable core' on the front face — the thing to shoot. It has
        /// NO collider, so the Water Blaster passes through it to the body's collider behind (a
        /// collider here with no IDamageable would silently eat shots without dealing damage).</summary>
        private void BuildCore()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "VulnerableCore";
            // MV-1363: generated bevelled mesh, not the built-in Cube primitive mesh.
            var coreMf = go.GetComponent<MeshFilter>();
            if (coreMf != null) coreMf.sharedMesh = CharacterMeshes.Bevelled(Vector3.one, 0.1f);
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                // MV-464: Destroy() is a no-op outside Play mode (logs a console error and never
                // actually removes the component) — the same collider-strip gap already found and
                // fixed in WeaponPartArt/MaxPortraitStage. EditMode tests build this via Build()
                // directly, so this path now runs outside Play mode too.
                if (Application.isPlaying) Destroy(col); else DestroyImmediate(col);
            }
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 0.05f, -0.52f); // on the player-facing face
            go.transform.localScale = new Vector3(0.55f, 0.6f, 0.1f);

            // The core is driven by PulseCore every frame, so the skin director must leave it alone;
            // without this it gets skinned as a character and its cyan is overwritten with the
            // structure's grey, which is what put a dead grey panel on the build instead of a tell.
            go.AddComponent<SelfDrivenTint>();

            _core = go.GetComponent<Renderer>();

            // ...but telling the director to keep off also means nobody else hands the core a real
            // material, and a primitive's default one is not in the build's shader set — so it
            // rendered MAGENTA on the deploy. Being skinned was, accidentally, the only thing that
            // had been giving it a shader that ships. Take the material from the library directly:
            // it's on the always-included list, and its shader keeps _BaseColor and _EmissionColor,
            // which is exactly what PulseCore drives.
            var mat = MaterialLibrary.Character();
            if (mat != null) _core.sharedMaterial = mat;

            _coreMpb = new MaterialPropertyBlock();
        }

        /// <summary>Floating name so the objective is unmistakable in the greybox path.</summary>
        private void BuildLabel()
        {
            if (_barCanvas == null) return;
            var go = new GameObject("Label", typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(_barCanvas, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.sizeDelta = new Vector2(LabelPixelWidth, LabelPixelHeight);
            rect.anchoredPosition = new Vector2(0f, 5f);
            var t = go.AddComponent<Text>();
            t.font = HudFont.Get();
            t.text = "MOWER HUTCH";
            t.fontSize = LabelFontSize;
            t.fontStyle = FontStyle.Bold;
            t.alignment = TextAnchor.MiddleCenter;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.color = new Color(1f, 0.85f, 0.4f);
            t.raycastTarget = false;
            t.material = WorldHealthBar.OnTopMaterial; // MV-1652
            _label = t;
        }
    }
}
