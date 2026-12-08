using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Weapons;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// The Water Balloon's landing splash (v0.5 recut spec §6a, WV-241): a satisfying water burst plus
    /// an expanding ground ring, both sized to the ability's real splash radius
    /// (<see cref="MaxWorlds.Weapons.AbilityTuning.WaterBalloonSplashRadius"/>) — spec: "an area ≈ 2×
    /// the large robot's footprint".
    ///
    /// Owned entirely by the art stream, same rule as <see cref="WaterVfx"/>: it carries no gameplay
    /// state and makes no gameplay decision. Splash damage and the robot-stopping effect are WV-231's;
    /// this only answers "what does the impact look like". Whoever wires the actual throw (WV-240) calls
    /// <see cref="Play"/> with the landing point once the balloon lands.
    /// </summary>
    [DisallowMultipleComponent]
    [MaxWorlds.Core.PerfSection("vfx")]
    public sealed class WaterBalloonSplashVfx : MonoBehaviour
    {
        [Header("Palette")]
        [SerializeField] private Color coreColor = new Color(0.85f, 0.97f, 1f, 1f);
        [SerializeField] private Color waterColor = new Color(0.31f, 0.76f, 0.97f, 1f);

        [Header("Burst")]
        [Tooltip("Droplets thrown per landing. A splash reads as a burst, not a puff, only once " +
                 "there are enough droplets to fill the whole ring.")]
        [SerializeField] private int dropletCount = 36;
        [SerializeField] private float dropletLifetime = 0.55f;

        // MV-1541: the ring grows to EXACTLY the live splash radius R, holds there, then fades —
        // all inside RingTotalSeconds. The wet patch outlives it: it marks the stop zone for the
        // whole halt duration and then fades over PatchFadeSeconds.
        private const float RingGrowSeconds = 0.25f;
        private const float RingHoldUntilSeconds = 0.45f;
        private const float RingTotalSeconds = 0.6f;
        private const float PatchFadeSeconds = 0.2f;
        private const float FlashRadiusFractionOfR = 0.8f;
        private const float ColumnHeightMetres = 1.5f;

        private static readonly Color RingColorWhite = new Color(1f, 1f, 1f, 0.95f);
        private static readonly Color WetPatchColor = new Color(0.05f, 0.17f, 0.27f, 0.7f);

        private ParticleSystem _burst;   // scattering droplets — alpha-blended, arcs and falls
        private ParticleSystem _flash;   // white flash disc at the impact centre
        private ParticleSystem _column;  // the vertical water column
        private GroundRing _ring;        // the splash's true extent, growing out from the impact point
        private GroundRing _patch;       // wet patch: the stop zone, lasting the halt duration

        private float _radius = 1f;
        private bool _built;
        private float _age = -1f;        // seconds since Play; < 0 = idle
        private float _stopSeconds = 1.5f;
        private Vector3 _origin;

        /// <summary>Build the burst for a splash of this radius, world metres. Safe to call again —
        /// later calls just resize, matching a level-up (WV-241's own art has no distance-driven size,
        /// but the splash radius is itself a tunable, so a live edit should be able to re-fit).</summary>
        public void Init(float radius)
        {
            _radius = Mathf.Max(0.05f, radius);
            if (_built) return;
            _built = true;

            _burst = BuildBurst();
            _flash = BuildFlash();
            _column = BuildColumn();
            _ring = GroundRing.Create("SplashRing");
            _ring.transform.SetParent(transform, worldPositionStays: true);
            _patch = GroundRing.Create("SplashWetPatch", VfxMaterials.Splat());
            _patch.Lift = GroundRing.GroundLift * 0.5f;   // under the ring, over the grass
            _patch.transform.SetParent(transform, worldPositionStays: true);
        }

        /// <summary>Play the burst at a world point. Cosmetic only — call it once per landing.</summary>
        public void Play(Vector3 point)
        {
            if (!_built) Init(_radius);

            var ep = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            for (int i = 0; i < dropletCount; i++)
            {
                Vector3 dir = RadialDirection(i, dropletCount);
                ep.position = point;
                ep.velocity = dir * Random.Range(_radius * 1.4f, _radius * 2.2f) + Vector3.up * Random.Range(1.5f, 3f);
                ep.startSize = Random.Range(_radius * 0.08f, _radius * 0.18f);
                ep.startLifetime = dropletLifetime * Random.Range(0.7f, 1.2f);
                ep.startColor = Color.Lerp(coreColor, waterColor, Random.value);
                _burst.Emit(ep, 1);
            }

            if (_flash != null)
            {
                var fp = new ParticleSystem.EmitParams
                {
                    applyShapeToPosition = false,
                    position = point,
                    velocity = Vector3.zero,
                    startSize = _radius * FlashRadiusFractionOfR * 2f,
                    startLifetime = 0.18f,
                    startColor = coreColor,
                };
                _flash.Emit(fp, 1);
            }

            if (_column != null)
            {
                // ~1.5 m tall: speeds spread so the particles stack into a column over 0.05-0.25 s.
                var cp = new ParticleSystem.EmitParams { applyShapeToPosition = false, position = point };
                const int n = 9;
                for (int i = 0; i < n; i++)
                {
                    float up = Mathf.Lerp(2f, ColumnHeightMetres / 0.25f, (float)i / (n - 1));
                    cp.velocity = Vector3.up * up;
                    cp.startSize = Mathf.Clamp(_radius * 0.3f, 0.2f, 0.6f);
                    cp.startLifetime = 0.25f;
                    cp.startColor = Color.Lerp(coreColor, waterColor, (float)i / n);
                    _column.Emit(cp, 1);
                }
            }

            _stopSeconds = Mathf.Max(0f, DevTuning.Or(DevTuning.WaterBalloonStopDurationSeconds,
                AbilityTuning.DefaultWaterBalloonStopDurationSeconds));
            _origin = point;
            _age = 0f;
            ApplyGround();
        }

        /// <summary>Radius the splash's ground ring is currently drawn at — 0 when idle.</summary>
        public float CurrentRingRadius => _ring != null && _ring.Visible && _age >= 0f
            ? RingRadiusAt(_age) : 0f;

        /// <summary>MV-1541: true while the wet patch (the stop zone) is drawn.</summary>
        public bool WetPatchVisible => _patch != null && _patch.Visible;

        private float RingRadiusAt(float age) =>
            Mathf.Lerp(0.05f, _radius, Mathf.Clamp01(age / RingGrowSeconds));

        private void Update() => Tick(Time.deltaTime);

        /// <summary>Advance the ground telegraphs by <paramref name="dt"/> — split out of
        /// <see cref="Update"/> so an EditMode test can drive time (Unity never ticks Update there).</summary>
        public void Tick(float dt)
        {
            if (_age < 0f || _ring == null) return;
            _age += dt;
            ApplyGround();
        }

        private void ApplyGround()
        {
            if (_age < RingTotalSeconds)
            {
                float fade = _age <= RingHoldUntilSeconds ? 1f
                    : 1f - Mathf.Clamp01((_age - RingHoldUntilSeconds) / (RingTotalSeconds - RingHoldUntilSeconds));
                var c = RingColorWhite; c.a *= fade;
                _ring.Show(_origin, RingRadiusAt(_age), c);
            }
            else _ring.Hide();

            float patchEnd = _stopSeconds + PatchFadeSeconds;
            if (_age < patchEnd)
            {
                float a = _age <= _stopSeconds ? 1f : 1f - (_age - _stopSeconds) / PatchFadeSeconds;
                var pc = WetPatchColor; pc.a *= a;
                _patch.Show(_origin, _radius, pc);
            }
            else
            {
                _patch.Hide();
                if (_age >= RingTotalSeconds) _age = -1f;
            }
        }


        /// <summary>Even coverage around the full circle, not a directional cone — a splash lands in
        /// every direction from the impact point, unlike the blaster's stream splash (<see cref="WaterVfx.Splash"/>),
        /// which scatters around the fire direction.</summary>
        private Vector3 RadialDirection(int i, int count)
        {
            float angle = (float)i / count * 360f + Random.Range(-10f, 10f);
            float rad = angle * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        }

        // --- construction ---

        private ParticleSystem BuildBurst()
        {
            var ps = NewSystem("WaterBalloonBurst", VfxMaterials.AlphaBlend(VfxMaterials.Droplet()));

            var main = ps.main;
            main.startSpeed = 0f;              // velocity comes from EmitParams per droplet
            main.startLifetime = dropletLifetime;
            main.startSize = _radius * 0.12f;
            main.startColor = waterColor;
            main.maxParticles = 220;
            main.gravityModifier = 2.2f;       // a heavier arc than the blaster's fine spray — these are chunks of a burst balloon, not a mist
            main.playOnAwake = false;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.enabled = false;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(Fade(Color.white, 1f));

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, Curve(1f, 0.85f, 0.3f));

            ps.Play();
            return ps;
        }

        private ParticleSystem BuildFlash()
        {
            var ps = NewSystem("WaterBalloonFlash", VfxMaterials.Additive(VfxMaterials.Glow()));

            var main = ps.main;
            main.startSpeed = 0f;
            main.startLifetime = 0.18f;
            main.startSize = _radius * FlashRadiusFractionOfR * 2f;
            main.startColor = Color.white;
            main.maxParticles = 20;
            main.playOnAwake = false;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.enabled = false;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(Fade(coreColor, 1f));

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, Curve(1f, 1f, 0.9f));   // a flat disc of radius 0.8 R

            ps.Play();
            return ps;
        }

        private ParticleSystem BuildColumn()
        {
            var ps = NewSystem("WaterBalloonColumn", VfxMaterials.AlphaBlend(VfxMaterials.Droplet()));
            var main = ps.main;
            main.startSpeed = 0f;
            main.startLifetime = 0.25f;
            main.startSize = 0.4f;
            main.startColor = coreColor;
            main.maxParticles = 40;
            main.gravityModifier = 0f;
            main.playOnAwake = false;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.enabled = false;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(Fade(Color.white, 1f));

            ps.Play();
            return ps;
        }

        /// <summary>A stopped, world-simulated, unparented, material-assigned ParticleSystem — unparented
        /// so a splash stays exactly where it landed while Max keeps moving, same reasoning as
        /// <see cref="WaterVfx"/>'s own splash system.</summary>
        private ParticleSystem NewSystem(string name, Material material)
        {
            var go = new GameObject(name);
            go.transform.position = transform.position;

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
            Dispose(_burst);
            Dispose(_flash);
            Dispose(_column);
        }

        private static void Dispose(ParticleSystem ps)
        {
            if (ps == null) return;
            if (Application.isPlaying) Destroy(ps.gameObject);
            else DestroyImmediate(ps.gameObject);
        }

        // --- curve/gradient helpers (same shapes WaterVfx uses) ---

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
