using UnityEngine;
using MaxWorlds.Combat;
using MaxWorlds.Core;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// All firing VFX for the Water Blaster (YT-47): the stream/jet leaving the muzzle,
    /// the muzzle spray, and the impact splash where the stream lands on a body.
    ///
    /// Owned entirely by the art stream — it carries no gameplay state and makes no
    /// gameplay decisions. <see cref="MaxWorlds.Combat.WaterBlaster"/> drives it with
    /// three cosmetic calls (<see cref="Init"/>, <see cref="SetStreaming"/>,
    /// <see cref="Splash"/>); turning it off changes nothing but the picture.
    ///
    /// Built in code (no committed prefab/asset), attached by the blaster itself, so the
    /// scene file is untouched and a fresh clone builds this identically in CI.
    ///
    /// Perf shape: four ParticleSystems total, created once. Splashes are emitted into one
    /// shared world-space system via Emit() rather than spawning a GameObject per impact,
    /// and are capped per frame (<see cref="WaterVfxTuning.MaxSplashesPerFrame"/>), so a
    /// stream raking across 20–30 enemies costs no allocations and no spawn churn.
    /// </summary>
    [DisallowMultipleComponent]
    [MaxWorlds.Core.PerfSection("vfx")]
    public sealed class WaterVfx : MonoBehaviour
    {
        /// <summary>
        /// Height the ground trail (MV-555) draws at. Above <see cref="AimReticle.GroundLift"/>
        /// so the wet fill draws OVER the whisper-level idle wedge, but below
        /// <see cref="GroundAnchorTuning.ShadowLift"/> so it can never cover a contact shadow, an
        /// anchor ring, or a danger telegraph — one step further down the same stacking rule
        /// <see cref="AimReticle"/> already documents. Keeps its original 0.002 offset above the
        /// reticle after MV-866 moved the whole gameplay ladder clear of World 2's floor dressing.
        /// </summary>
        public const float GroundTrailLift = GroundMarkHeights.AimReticleLift + 0.002f;

        /// <summary>Alpha the ground trail is drawn at. Read against <see cref="waterColor"/> rather
        /// than authored as its own colour, so a future palette tweak to the jet can't leave the
        /// ground trail describing a different weapon than the one firing.</summary>
        private const float GroundTrailAlpha = 0.5f;

        /// <summary>The hose water's body colour (MV-1541: the Water Bomb must never reuse it).</summary>
        public static readonly Color DefaultWaterColor = new Color(0.31f, 0.76f, 0.97f, 1f);

        [Header("Palette")]
        [Tooltip("Core of the jet — near-white, reads as pressurised water.")]
        [SerializeField] private Color coreColor = new Color(0.85f, 0.97f, 1f, 1f);
        [Tooltip("Body of the stream and the droplets.")]
        [SerializeField] private Color waterColor = DefaultWaterColor;
        [Tooltip("Tail of the stream as it thins out and falls away.")]
        [SerializeField] private Color deepColor = new Color(0.01f, 0.53f, 0.82f, 0.35f);

        [Header("Stream")]
        [Tooltip("Seconds a droplet takes to cross the full stream length. Lower = faster, harder jet.")]
        [SerializeField] private float travelTime = 0.32f;
        [Tooltip("Droplets per second in the stream body. This has to be high: the stream is only " +
                 "on screen for travelTime, so the live particle count is roughly rate x travelTime. " +
                 "Too low and it reads as a scatter of dots instead of a jet.")]
        [SerializeField] private float streamRate = 320f;
        // The stream's spread is NOT authored here any more (YT-110). It is derived from the
        // blaster's own cone in Init, so the water you can see and the arc the reticle draws cannot
        // drift apart the way they had: this was a 6 degree jet drawn under a 35 degree indicator,
        // and the reticle got the blame for being "far wider than the spray" when it was the one
        // telling the truth about the weapon.
        private float streamAngle = SprayHalfAngleFor(35f);

        /// <summary>
        /// How much of the blaster's cone the visible water fills.
        ///
        /// YT-187 shipped this at the FULL cone — the water's widest visible edge sitting on the aim
        /// outline's SIDE edge, matching <see cref="WaterVfxTuning.ReachForCone"/>'s own placement on
        /// the outline's far arc — because at half the cone (YT-110's original value) the base/wide
        /// hose read as the outline lying about width. MV-617 narrows it again: Lee wants the WATER
        /// itself visually tight regardless of angle ("I don't want it spreading out as it gets
        /// further away"), while the FUNCTIONAL cone (<see cref="MaxWorlds.Weapons.WeaponCatalog.EffectiveConeHalfAngle"/>,
        /// and therefore what SPREAD buys) stays exactly what it was — this dial only narrows the
        /// PARTICLES, never the hit test. The ground outline still draws the true functional cone (see
        /// <see cref="BuildGroundTrail"/>/<see cref="Refit"/>), so the player can still see the width
        /// the water no longer visually fills.
        /// </summary>
        public const float SprayFillsFractionOfCone = 0.35f;

        /// <summary>The visible stream's cone half-angle for a weapon with this spread.</summary>
        public static float SprayHalfAngleFor(float coneHalfAngle) =>
            Mathf.Max(1f, coneHalfAngle * SprayFillsFractionOfCone);

        /// <summary>The stream's actual cone half-angle, in degrees. Exposed so a test can hold it
        /// against the reticle's without reading particles off the screen.</summary>
        public float StreamHalfAngle => streamAngle;

        /// <summary>The cone half-angle the LIVE stream EMITTER is shaped to, read off the particle
        /// system itself (not a cached field). A nozzle upgrade must move THIS, not just the reticle —
        /// the emitter reading a stale value is the YT-141 bug. 0 before the stream is built.</summary>
        public float EmitterHalfAngle => _stream != null ? _stream.shape.angle : 0f;

        /// <summary>The stream emitter's current top launch speed. It scales with reach (the droplet
        /// lifetime is fixed), so a longer beam is a faster jet — this is how a test proves the
        /// emitter's REACH grew, not only the aim outline's. 0 before the stream is built.</summary>
        public float EmitterSpeed => _stream != null ? _stream.main.startSpeed.constantMax : 0f;

        /// <summary>Where the stream's widest visible edge actually lands, measured from the weapon's
        /// ORIGIN (not the muzzle) — read off the emitter's live transform, not a cached field, so a
        /// stale post-<see cref="Refit"/> position (MV-617) shows up here exactly like it would on
        /// screen. Reconstructs the same triangle <see cref="WaterVfxTuning.ReachForCone"/> solves:
        /// the edge particle leaves the muzzle's ACTUAL world offset at <see cref="streamAngle"/> and
        /// travels <see cref="Reach"/> in a straight line. Must land within a few percent of the
        /// reticle's own range, or the water is visibly lying about how far the weapon reaches. 0
        /// before the stream is built.</summary>
        public float ComputedLandingDistance
        {
            get
            {
                if (_stream == null) return 0f;
                float offset = _stream.transform.localPosition.z;
                float rad = streamAngle * Mathf.Deg2Rad;
                var muzzle = new Vector3(0f, 0f, offset);
                var dir = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
                return (muzzle + dir * Reach).magnitude;
            }
        }
        [Tooltip("How far in front of the blaster's origin the water leaves the nozzle, in " +
                 "multiples of the stream radius. Stretched particles trail a tail behind " +
                 "themselves, so emitting at the origin makes the jet appear to pass through " +
                 "and out the back of the gun. This pushes the nozzle clear of the body.")]
        [SerializeField] private float muzzleOffset = 1.9f;

        [Header("Splash")]
        [SerializeField] private float splashSpeed = 4.5f;
        [SerializeField] private float splashLifetime = 0.45f;
        [Tooltip("Cone half-angle the splash droplets scatter through, degrees.")]
        [SerializeField] private float splashSpread = 42f;

        /// <summary>The stream's own gravity pull — "a touch of droop, water not a laser" (see
        /// BuildStream). Named so <see cref="Reach"/> can compensate for exactly the droop this value
        /// causes (MV-617) rather than a copy that could drift out of sync with it.</summary>
        private const float StreamGravityModifier = 0.4f;

        [Header("Visual-only level scaling (MV-379)")]
        [Tooltip("Stream/core/muzzle-burst size at the weapon's weakest visual strength (0), as a " +
                 "fraction of their full size at strength 1. Deliberately independent of the cone " +
                 "angle — see Init's doc.")]
        [SerializeField] private float minVisualSizeScale = 0.5f;
        [Tooltip("Stream rate and muzzle-burst rate at the weapon's weakest visual strength (0), as a " +
                 "fraction of their full rate at strength 1 — this is what reads as 'thin/sparse'.")]
        [SerializeField] private float minVisualRateScale = 0.35f;

        private ParticleSystem _stream;     // the water body — alpha-blended droplets
        private ParticleSystem _core;       // bright additive centre of the jet
        private ParticleSystem _muzzle;     // spray + bloom at the nozzle
        private ParticleSystem _splash;     // shared, world-space; Emit()-driven per impact
        private ParticleSystem _flash;      // shared, additive pop at each impact

        // Ground trail (MV-555): a water-tinted fill in the SAME wedge shape AimReticle draws,
        // shown only while the stream is actually emitting. Unparented and driven manually here —
        // same reason as AimReticle: CharacterSkinDirector repaints every MeshRenderer under an
        // IDamageable, and Max is one, so a mesh childed to him would have its material silently
        // overwritten with his skin.
        private GameObject _groundTrailGo;
        private MeshRenderer _groundTrailRenderer;
        private MaterialPropertyBlock _groundTrailMpb;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private float _range = 6f;
        private float _radius = 0.6f;
        private float _visualStrength = 1f;
        private float _coneHalfAngle = 8f;
        private bool _built;
        private bool _streaming;
        private int _splashesThisFrame;

        /// <summary>0..1 how far this weapon's visual-only size dials (stream/core/muzzle-burst size,
        /// the emission disc, particle size range) sit between <see cref="minVisualSizeScale"/> and
        /// their full authored size. Folded straight into <see cref="_radius"/> at every Init/Refit, so
        /// every size formula below that already reads <c>_radius</c> scales for free.</summary>
        private float SizeScale => Mathf.Lerp(minVisualSizeScale, 1f, Mathf.Clamp01(_visualStrength));

        /// <summary>0..1 how far the stream's and muzzle-burst's particle RATE (density) sits between
        /// <see cref="minVisualRateScale"/> and full — this is what reads as "sparse" vs "thick"
        /// independently of size.</summary>
        private float RateScale => Mathf.Lerp(minVisualRateScale, 1f, Mathf.Clamp01(_visualStrength));

        /// <summary>How far the stream's own emission rate must scale to keep its droplet density
        /// steady at the weapon's current reach (MV-403) — see
        /// <see cref="WaterVfxTuning.DensityScaleForReach"/>. Applied only to the water body, not the
        /// muzzle burst, which never travels far enough for reach to thin it out.</summary>
        private float DensityScale => WaterVfxTuning.DensityScaleForReach(_range, WaterBlaster.DefaultRange);

        /// <summary>Build the systems to match the blaster's actual reach. Safe to call twice.</summary>
        /// <summary>
        /// Build the water for a weapon of this reach and spread.
        ///
        /// <paramref name="coneHalfAngle"/> is the blaster's REAL cone — the same number the hit
        /// test and the aim reticle use — so the stream's ANGLE is sized from the weapon rather than
        /// authored next to it and left to rot (YT-110). <paramref name="visualStrength"/> is
        /// deliberately NOT derived from the cone (MV-379): it scales only the cosmetic size/density
        /// dials (<see cref="SizeScale"/>/<see cref="RateScale"/>), so an un-upgraded weapon can read
        /// as thinner/sparser near the muzzle without narrowing the cone the hit test and reticle both
        /// still use. This intentionally breaks YT-110/YT-187's old "water and hit-cone must always
        /// agree" rule for THICKNESS — width/reach agreement (<see cref="SprayHalfAngleFor"/>) is
        /// unchanged and still enforced.
        /// </summary>
        public void Init(float range, float radius, float coneHalfAngle, float visualStrength = 1f)
        {
            _range = Mathf.Max(0.1f, range);
            _visualStrength = visualStrength;
            _radius = Mathf.Max(0.05f, radius) * SizeScale;
            _coneHalfAngle = coneHalfAngle;
            streamAngle = SprayHalfAngleFor(coneHalfAngle);
            if (_built) { Refit(); return; }   // a nozzle upgrade re-shapes the live stream (YT-141)
            _built = true;

            _stream = BuildStream();
            _core = BuildCore();
            _muzzle = BuildMuzzle();
            _splash = BuildSplash();
            _flash = BuildFlash();
            _groundTrailGo = BuildGroundTrail();

            SetStreaming(false, force: true);
        }

        /// <summary>
        /// Re-apply reach, spread and visual strength to the already-built stream (YT-141, MV-379), so
        /// a nozzle/track upgrade re-shapes the visible water to match the reticle and the hit test
        /// (angle) and the weapon's current level (size/density) — cheaper than rebuilding the particle
        /// systems.
        /// </summary>
        private void Refit()
        {
            // MV-617: the nozzle sits at `_radius * muzzleOffset` out along local Z (see NewSystem) —
            // Reach's own geometry assumes the emitter is AT that offset, so a _radius change (a
            // SizeScale swing, MV-379) has to move the emitter itself, not just rescale what it fires.
            // Without this the nozzle kept firing from its OLD position while Reach was solved for the
            // NEW one, and the stream's tip fell short of the outline.
            RepositionMuzzle(_stream);
            RepositionMuzzle(_core);
            RepositionMuzzle(_muzzle);

            if (_stream != null)
            {
                float speed = Reach / Mathf.Max(0.05f, travelTime);   // mirrors BuildStream
                var m = _stream.main;
                m.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.82f, speed * 1.15f);
                m.startLifetime = Reach / speed;
                m.startSize = new ParticleSystem.MinMaxCurve(_radius * 0.22f, _radius * 0.55f);
                var s = _stream.shape; s.angle = streamAngle; s.radius = _radius * 0.18f;
                var e = _stream.emission; e.rateOverTime = streamRate * RateScale * DensityScale;
            }
            if (_core != null)
            {
                float speed = Reach / Mathf.Max(0.05f, travelTime * 0.9f);   // mirrors BuildCore
                var m = _core.main;
                m.startSpeed = speed;
                m.startLifetime = (Reach * 0.8f) / speed;
                m.startSize = new ParticleSystem.MinMaxCurve(_radius * 0.75f, _radius * 1.15f);
                var s = _core.shape; s.angle = streamAngle * 0.4f; s.radius = _radius * 0.1f;
            }
            if (_muzzle != null)
            {
                var m = _muzzle.main;
                m.startSize = _radius * 1.1f;
                var s = _muzzle.shape; s.radius = _radius * 0.16f;
                var e = _muzzle.emission; e.rateOverTime = 40f * RateScale;
            }
            // A nozzle upgrade changes range/spread (YT-133), so the ground trail's shape has to
            // be rebuilt from the same numbers or it would keep describing the OLD weapon.
            if (_groundTrailGo != null)
                _groundTrailGo.GetComponent<MeshFilter>().sharedMesh = AimReticleMesh.Build(_range, _coneHalfAngle);
        }

        /// <summary>Start/stop the jet. Only acts on change, so it is free to call every frame.</summary>
        public void SetStreaming(bool on) => SetStreaming(on, force: false);

        private void SetStreaming(bool on, bool force)
        {
            if (!_built) return;
            if (!force && on == _streaming) return;
            _streaming = on;

            Toggle(_stream, on);
            Toggle(_core, on);
            Toggle(_muzzle, on);
            // No fade here (unlike AimReticle's idle/aiming wash) — it snaps on/off exactly like
            // the particle jet itself already does, because it IS that jet's ground contact.
            if (_groundTrailGo != null) _groundTrailGo.SetActive(on);
        }

        private static void Toggle(ParticleSystem ps, bool on)
        {
            if (ps == null) return;
            var emission = ps.emission;
            emission.enabled = on;
            if (on) ps.Play();
            else ps.Stop(true, ParticleSystemStopBehavior.StopEmitting); // in-flight droplets finish
        }

        /// <summary>
        /// Splash at a contact point. Called once per damaged body per fire tick.
        /// <paramref name="fireDir"/> is the stream's travel direction. Returns false when
        /// the impact was dropped because the frame's splash budget is spent — a wide hit
        /// across a crowd must not spike the particle count.
        /// </summary>
        public bool Splash(Vector3 point, Vector3 fireDir, float damage = 4f)
        {
            if (!_built || _splash == null) return false;
            if (_splashesThisFrame >= WaterVfxTuning.MaxSplashesPerFrame) return false;
            _splashesThisFrame++;

            int n = WaterVfxTuning.SplashDroplets(damage);
            Vector3 axis = WaterVfxTuning.SplashAxis(fireDir);
            float cos = Mathf.Cos(splashSpread * Mathf.Deg2Rad);

            var ep = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            for (int i = 0; i < n; i++)
            {
                // Random direction inside a cone around `axis` — cheap, uniform enough.
                Vector3 dir = Vector3.Slerp(axis, Random.onUnitSphere, 1f - cos).normalized;
                if (Vector3.Dot(dir, axis) < 0f) dir = -dir;

                ep.position = point;
                ep.velocity = dir * splashSpeed * Random.Range(0.55f, 1.25f);
                ep.startSize = _radius * Random.Range(0.3f, 0.62f);
                ep.startLifetime = splashLifetime * Random.Range(0.7f, 1.2f);
                ep.startColor = Color.Lerp(coreColor, waterColor, Random.value);
                _splash.Emit(ep, 1);
            }

            if (_flash != null)
            {
                var fp = new ParticleSystem.EmitParams
                {
                    applyShapeToPosition = false,
                    position = point,
                    velocity = Vector3.zero,
                    startSize = _radius * 2.6f,
                    startLifetime = 0.14f,
                    startColor = coreColor,
                };
                _flash.Emit(fp, 1);
            }

            return true;
        }

        private void LateUpdate()
        {
            _splashesThisFrame = 0;

            // Track Max's current position/facing while the trail is showing — the blaster's own
            // transform is what WaterBlaster.Update just rotated to the player's aim this frame.
            if (_groundTrailGo != null && _groundTrailGo.activeSelf)
            {
                WaterGroundTrailTuning.Placement(transform.position, transform.forward, GroundTrailLift,
                    out Vector3 pos, out Quaternion rot);
                _groundTrailGo.transform.SetPositionAndRotation(pos, rot);
            }
        }

        // --- construction ---

        /// <summary>Distance the water still has to cover once it has left the nozzle — solved so
        /// the widest visible edge of the spray (not just the centre line) still lands on the aim
        /// outline (YT-177), plus a droop compensation (MV-617) so <see cref="StreamGravityModifier"/>
        /// pulling the droplets down over their flight doesn't leave the visible tip short of it. See
        /// <see cref="WaterVfxTuning.ReachForCone"/> for the geometry.</summary>
        private float Reach => WaterVfxTuning.ReachForCone(_range, _radius * muzzleOffset, streamAngle,
            WaterVfxTuning.DroopCompensation(travelTime, StreamGravityModifier));

        private ParticleSystem BuildStream()
        {
            var ps = NewSystem("WaterStream", VfxMaterials.AlphaBlend(VfxMaterials.Droplet()), parented: true);
            float speed = Reach / Mathf.Max(0.05f, travelTime);

            var main = ps.main;
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.82f, speed * 1.15f);
            // Dies at the end of the blaster's actual reach — the water must not visibly
            // outrun the volume that deals the damage, or the stream lies about its range.
            main.startLifetime = Reach / speed;
            // Mixed droplet sizes: a uniform size reads as machine-made dots, a spread reads as water.
            main.startSize = new ParticleSystem.MinMaxCurve(_radius * 0.22f, _radius * 0.55f);
            main.startColor = waterColor;
            main.maxParticles = 700;
            main.gravityModifier = StreamGravityModifier;   // a touch of droop — water, not a laser

            var emission = ps.emission;
            emission.rateOverTime = streamRate * RateScale * DensityScale;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = streamAngle;
            shape.radius = _radius * 0.18f;

            // Stretch each droplet along its own velocity. This is what turns a cloud of
            // billboards into a jet: the particles elongate into streaks in the direction of
            // travel, so the eye joins them into a continuous stream.
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.lengthScale = 2.6f;
            r.velocityScale = 0.06f;

            // Fat and bright at the nozzle, thinning and deepening as it flies out — this is
            // what makes it read as a directional jet rather than a cloud of dots.
            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(Ramp(coreColor, waterColor, deepColor));

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, Curve(0.65f, 1f, 0.75f));

            return ps;
        }

        private ParticleSystem BuildCore()
        {
            var ps = NewSystem("WaterStreamCore", VfxMaterials.Additive(VfxMaterials.Glow()), parented: true);
            float speed = Reach / Mathf.Max(0.05f, travelTime * 0.9f);

            var main = ps.main;
            main.startSpeed = speed;
            main.startLifetime = (Reach * 0.8f) / speed;   // the glow doesn't carry as far as the water
            main.startSize = new ParticleSystem.MinMaxCurve(_radius * 0.75f, _radius * 1.15f);
            main.startColor = coreColor;
            main.maxParticles = 260;

            var emission = ps.emission;
            emission.rateOverTime = 130f;   // dense enough to fuse into one bright spine

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = streamAngle * 0.4f;
            shape.radius = _radius * 0.1f;

            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.lengthScale = 2.4f;
            r.velocityScale = 0.04f;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(Fade(coreColor, 0.55f));

            return ps;
        }

        private ParticleSystem BuildMuzzle()
        {
            var ps = NewSystem("WaterMuzzle", VfxMaterials.Additive(VfxMaterials.Glow()), parented: true);

            var main = ps.main;
            main.startSpeed = 1.2f;
            main.startLifetime = 0.14f;
            main.startSize = _radius * 1.1f;
            main.startColor = coreColor;
            main.maxParticles = 60;

            var emission = ps.emission;
            emission.rateOverTime = 40f * RateScale;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = _radius * 0.16f;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(Fade(coreColor, 1f));

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, Curve(1f, 0.8f, 0.2f));

            return ps;
        }

        private ParticleSystem BuildSplash()
        {
            // Unparented + world space: splashes stay where they landed while Max keeps moving.
            var ps = NewSystem("WaterSplash", VfxMaterials.AlphaBlend(VfxMaterials.Droplet()), parented: false);

            var main = ps.main;
            main.startSpeed = 0f;              // velocity comes from EmitParams per droplet
            main.startLifetime = splashLifetime;
            main.startSize = _radius * 0.3f;
            main.startColor = waterColor;
            main.maxParticles = 300;
            main.gravityModifier = 1.6f;       // droplets arc and fall — sells the weight of water
            main.playOnAwake = false;

            var emission = ps.emission;
            emission.rateOverTime = 0f;        // Emit()-driven only
            emission.enabled = false;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(Fade(Color.white, 1f));

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, Curve(1f, 0.9f, 0.35f));

            ps.Play();                          // running but emitting nothing until Emit() is called
            return ps;
        }

        private ParticleSystem BuildFlash()
        {
            var ps = NewSystem("WaterImpactFlash", VfxMaterials.Additive(VfxMaterials.Glow()), parented: false);

            var main = ps.main;
            main.startSpeed = 0f;
            main.startLifetime = 0.12f;
            main.startSize = _radius * 1.6f;
            main.startColor = coreColor;
            main.maxParticles = 60;
            main.playOnAwake = false;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.enabled = false;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(Fade(coreColor, 1f));

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, Curve(0.4f, 1f, 1.25f));  // quick expanding pop

            ps.Play();
            return ps;
        }

        /// <summary>
        /// The ground trail (MV-555): reuses <see cref="AimReticleMesh"/>'s wedge builder — the same
        /// shape as the aim reticle itself, at the same range and cone — so every point on it is
        /// already inside the wedge's own footprint by construction, tinted like water and shown
        /// only while the stream is actually emitting. Unparented, with <see cref="KeepsOwnMaterial"/>
        /// so <see cref="RuntimeSurfaceDirector"/>'s "dress every surface" sweep leaves its material
        /// alone (the exact trap <see cref="AimReticle"/>'s own doc comment explains).
        /// </summary>
        private GameObject BuildGroundTrail()
        {
            var go = new GameObject("WaterGroundTrail");
            go.AddComponent<KeepsOwnMaterial>();
            go.AddComponent<MeshFilter>().sharedMesh = AimReticleMesh.Build(_range, _coneHalfAngle);

            _groundTrailRenderer = go.AddComponent<MeshRenderer>();
            _groundTrailRenderer.sharedMaterial = VfxMaterials.AlphaBlend(VfxMaterials.Solid());
            _groundTrailRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _groundTrailRenderer.receiveShadows = false;

            _groundTrailMpb = new MaterialPropertyBlock();
            var tint = waterColor;
            tint.a = GroundTrailAlpha;
            _groundTrailMpb.SetColor(BaseColorId, tint);
            _groundTrailRenderer.SetPropertyBlock(_groundTrailMpb);

            go.SetActive(false);
            return go;
        }

        /// <summary>Move a parented emitter back onto the nozzle at the CURRENT <see cref="_radius"/>
        /// (MV-617) — mirrors the local position <see cref="NewSystem"/> gives it at build time. A
        /// no-op for the unparented splash/flash systems (world-positioned, no muzzle to sit on).</summary>
        private void RepositionMuzzle(ParticleSystem ps)
        {
            if (ps == null || ps.transform.parent != transform) return;
            ps.transform.localPosition = new Vector3(0f, 0f, _radius * muzzleOffset);
        }

        /// <summary>A stopped, world-simulated, material-assigned ParticleSystem. Assigning the
        /// material is not optional: AddComponent leaves the renderer with none, and a particle
        /// system with no material draws nothing.</summary>
        private ParticleSystem NewSystem(string name, Material material, bool parented)
        {
            var go = new GameObject(name);
            if (parented)
            {
                go.transform.SetParent(transform, worldPositionStays: false);
                go.transform.localPosition = new Vector3(0f, 0f, _radius * muzzleOffset);
                go.transform.localRotation = Quaternion.identity;
            }
            else
            {
                go.transform.position = transform.position;
            }

            var ps = go.AddComponent<ParticleSystem>();

            var main = ps.main;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;

            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.alignment = ParticleSystemRenderSpace.View;
            r.sortMode = ParticleSystemSortMode.Distance;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (material != null) r.sharedMaterial = material;

            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            return ps;
        }

        private void OnDestroy()
        {
            // The splash systems are unparented (so splashes stay put in the world while Max
            // moves), which means they would otherwise outlive the blaster and leak.
            Dispose(_splash);
            Dispose(_flash);
            // The ground trail is unparented too (dodging CharacterSkinDirector — see BuildGroundTrail),
            // so it needs the same manual teardown or it outlives the blaster just like the splashes would.
            if (_groundTrailGo != null)
            {
                if (Application.isPlaying) Destroy(_groundTrailGo);
                else DestroyImmediate(_groundTrailGo);
            }
        }

        private static void Dispose(ParticleSystem ps)
        {
            if (ps == null) return;
            // Destroy() is a play-mode-only call; EditMode tests tear these down too.
            if (Application.isPlaying) Destroy(ps.gameObject);
            else DestroyImmediate(ps.gameObject);
        }

        // --- curve/gradient helpers ---

        private static Gradient Ramp(Color a, Color b, Color c)
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(a, 0f),
                    new GradientColorKey(b, 0.35f),
                    new GradientColorKey(c, 1f),
                },
                new[]
                {
                    new GradientAlphaKey(a.a, 0f),
                    new GradientAlphaKey(b.a, 0.6f),
                    new GradientAlphaKey(0f, 1f),
                });
            return g;
        }

        /// <summary>Constant colour, alpha falling from <paramref name="peak"/> to zero.</summary>
        private static Gradient Fade(Color c, float peak)
        {
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(c, 0f), new GradientColorKey(c, 1f) },
                new[] { new GradientAlphaKey(peak, 0f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        private static AnimationCurve Curve(float start, float mid, float end)
        {
            return new AnimationCurve(
                new Keyframe(0f, start),
                new Keyframe(0.4f, mid),
                new Keyframe(1f, end));
        }
    }
}
