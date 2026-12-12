using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Weapons;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// The Water Balloon's landing splash (v0.5 recut spec §6a, WV-241): flat water laid on the ground
    /// (MV-1576: crown, spreading translucent sheet with a foam rim and ripples, settle, glossy wet patch)
    /// plus arcing droplets, all sized to the ability's real splash radius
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
        [SerializeField] private Color waterColor = new Color(0.31f, 0.76f, 0.97f, 1f);

        // MV-1576 timeline (seconds). Crown 0-0.10, sheet spreads to exactly R by 0.45, settle to 1.0.
        // The wet patch outlives all of it: it marks the stop zone for the whole halt duration, then
        // fades over PatchFadeSeconds.
        private const float CrownEnd = 0.10f;
        private const float SheetEnd = 0.45f;
        private const float SettleEnd = 1.0f;
        private const float PatchFadeSeconds = 0.2f;
        private const float CrownRadiusFractionOfR = 0.35f;
        private const float SheetAlpha = 0.45f;
        private const float DropletMaxSize = 0.15f;
        private const float DropletMinSize = 0.08f;
        private const float DropletGravity = 9.81f;

        // Layers sit just above the grass, all well under GroundRing.GroundLift (the danger telegraph).
        private const float PatchLift = 0.030f;
        private const float ShineLift = 0.032f;
        private const float SheetLift = 0.034f;
        private const float RippleLift = 0.036f;
        private const float FoamLift = 0.040f;
        private const float SpokeLift = 0.042f;

        private static readonly Color Foam = new Color(1f, 1f, 1f, 0.95f);
        private static readonly Color WetPatchColor = new Color(40f / 255f, 85f / 255f, 70f / 255f, 0.6f);

        private ParticleSystem _burst;   // droplets only - stretched along velocity, real gravity
        private GroundRing _sheet;       // translucent hose-blue disc (also the crown pool)
        private GroundRing _foam;        // bright foam rim on the sheet's edge
        private GroundRing _spokes;      // short crown spokes
        private GroundRing _ripple1, _ripple2;
        private GroundRing _patch;       // wet patch: the stop zone, lasting the halt duration
        private GroundRing _shine;       // one soft highlight on the wet patch

        private float _radius = 1f;
        private bool _built;
        private float _age = -1f;        // seconds since Play; < 0 = idle
        private float _stopSeconds = 1.5f;
        private Vector3 _origin;

        /// <summary>Build the splash for a radius, world metres. Safe to call again - later calls just resize.</summary>
        public void Init(float radius)
        {
            _radius = Mathf.Max(0.05f, radius);
            if (_built) return;
            _built = true;

            _burst = BuildBurst();
            _patch = MakeLayer("SplashWetPatch", VfxMaterials.Splat(), PatchLift);
            _shine = MakeLayer("SplashShine", VfxMaterials.Disc(), ShineLift);
            _sheet = MakeLayer("SplashSheet", VfxMaterials.Disc(), SheetLift);
            _ripple1 = MakeLayer("SplashRipple1", VfxMaterials.FoamRing(), RippleLift);
            _ripple2 = MakeLayer("SplashRipple2", VfxMaterials.FoamRing(), RippleLift);
            _foam = MakeLayer("SplashFoam", VfxMaterials.FoamRing(), FoamLift);
            _spokes = MakeLayer("SplashSpokes", VfxMaterials.Spokes(), SpokeLift);
        }

        private GroundRing MakeLayer(string name, Texture2D tex, float lift)
        {
            var g = GroundRing.Create(name, tex);
            g.Lift = lift;
            g.transform.SetParent(transform, worldPositionStays: true);
            return g;
        }

        /// <summary>Play the splash at a world point. Cosmetic only - call it once per landing.</summary>
        public void Play(Vector3 point)
        {
            if (!_built) Init(_radius);

            // Droplets: real gravity, ground-to-ground arcs. Flight time t = 2 vy / g, so the horizontal
            // speed that lands a droplet at distance D is D / t.
            var ep = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            int outward = Random.Range(12, 21);
            for (int i = 0; i < outward; i++)
            {
                float vy = Random.Range(2.4f, 3.2f);
                float t = 2f * vy / DropletGravity;
                Vector3 dir = RadialDirection(i, outward);
                ep.position = point + Vector3.up * 0.03f;
                ep.velocity = dir * (Random.Range(0.9f, 1.3f) * _radius / t) + Vector3.up * vy;
                ep.startLifetime = t;
                EmitDroplet(ref ep);
            }
            int rising = Random.Range(4, 7);
            for (int i = 0; i < rising; i++)
            {
                float vy = Random.Range(3f, 4f);
                float t = 2f * vy / DropletGravity;
                Vector3 dir = RadialDirection(i, rising);
                ep.position = point + Vector3.up * 0.03f;
                ep.velocity = dir * (Random.Range(0f, 0.15f) * _radius / t) + Vector3.up * vy;
                ep.startLifetime = t;
                EmitDroplet(ref ep);
            }

            _stopSeconds = Mathf.Max(0f, DevTuning.Or(DevTuning.WaterBalloonStopDurationSeconds,
                AbilityTuning.DefaultWaterBalloonStopDurationSeconds));
            _origin = point;
            _age = 0f;
            ApplyGround();
        }

        private void EmitDroplet(ref ParticleSystem.EmitParams ep)
        {
            ep.startSize = Random.Range(DropletMinSize, DropletMaxSize);
            ep.startColor = Color.Lerp(waterColor, Color.white, Random.value);
            _burst.Emit(ep, 1);
        }

        /// <summary>Radius of the spreading water sheet - 0 when idle. Reaches exactly R at 0.45 s.</summary>
        public float CurrentRingRadius => _sheet != null && _sheet.Visible && _age >= 0f
            ? SheetRadiusAt(_age) : 0f;

        /// <summary>MV-1541: true while the wet patch (the stop zone) is drawn.</summary>
        public bool WetPatchVisible => _patch != null && _patch.Visible;

        private float SheetRadiusAt(float age)
        {
            if (age < CrownEnd) return _radius * CrownRadiusFractionOfR;
            float t = Mathf.Clamp01((age - CrownEnd) / (SheetEnd - CrownEnd));
            return Mathf.Lerp(_radius * CrownRadiusFractionOfR, _radius, t * t * (3f - 2f * t));
        }

        private void Update() => Tick(Time.deltaTime);

        /// <summary>Advance the ground layers by <paramref name="dt"/> - split out of
        /// <see cref="Update"/> so an EditMode test can drive time (Unity never ticks Update there).</summary>
        public void Tick(float dt)
        {
            if (_age < 0f || _sheet == null) return;
            _age += dt;
            ApplyGround();
        }

        private static Color WithAlpha(Color c, float a) { c.a *= a; return c; }

        private void ApplyGround()
        {
            float age = _age;
            if (age < SettleEnd)
            {
                float sheetR = SheetRadiusAt(age);
                float settle = Mathf.Clamp01((age - SheetEnd) / (SettleEnd - SheetEnd));   // 0 until 0.45 s
                float sheetA = (age < CrownEnd ? 0.6f : SheetAlpha) * (1f - settle);
                _sheet.Show(_origin, sheetR, WithAlpha(waterColor, sheetA));

                float foamA = 1f - Mathf.Clamp01((age - SheetEnd) / 0.25f);
                if (foamA > 0f) _foam.Show(_origin, sheetR, WithAlpha(Foam, foamA)); else _foam.Hide();

                float spokeA = age < CrownEnd ? 1f : 1f - Mathf.Clamp01((age - CrownEnd) / (SheetEnd - CrownEnd));
                if (spokeA > 0f) _spokes.Show(_origin, sheetR * 1.35f, WithAlpha(Foam, spokeA)); else _spokes.Hide();

                if (age >= CrownEnd)
                {
                    float rippleA = 0.55f * (1f - settle);
                    _ripple1.Show(_origin, RippleRadius(1, sheetR, settle), WithAlpha(Foam, rippleA));
                    _ripple2.Show(_origin, RippleRadius(2, sheetR, settle), WithAlpha(Foam, rippleA));
                }
                else { _ripple1.Hide(); _ripple2.Hide(); }
            }
            else
            {
                _sheet.Hide(); _foam.Hide(); _spokes.Hide(); _ripple1.Hide(); _ripple2.Hide();
            }

            float patchEnd = _stopSeconds + PatchFadeSeconds;
            if (age < patchEnd)
            {
                float a = age <= _stopSeconds ? 1f : 1f - (age - _stopSeconds) / PatchFadeSeconds;
                _patch.Show(_origin, _radius, WithAlpha(WetPatchColor, a));
                _shine.Show(_origin + new Vector3(-0.35f, 0f, 0.4f) * _radius, _radius * 0.16f,
                    WithAlpha(new Color(1f, 1f, 1f, 0.22f), a));
            }
            else
            {
                _patch.Hide();
                _shine.Hide();
                if (age >= SettleEnd) _age = -1f;
            }
        }

        // Ripple k travels outward with the sheet (1/3 R and 2/3 R at full spread), then expands slightly past R.
        private float RippleRadius(int k, float sheetR, float settle)
        {
            float inner = sheetR * (k / 3f);
            return Mathf.Lerp(inner, _radius * (1.03f + 0.05f * k), settle);
        }

        /// <summary>Even coverage around the full circle, not a directional cone.</summary>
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

            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;   // streaks along velocity, never a disc
            r.velocityScale = 0.05f;
            r.lengthScale = 1.5f;
            r.cameraVelocityScale = 0f;

            var main = ps.main;
            main.startSpeed = 0f;              // velocity comes from EmitParams per droplet
            main.startLifetime = 0.5f;
            main.startSize = 0.12f;
            main.startColor = waterColor;
            main.maxParticles = 120;
            main.gravityModifier = 1f;         // real gravity (g = 9.81 m/s^2, matches DropletGravity)
            main.playOnAwake = false;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.enabled = false;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.8f), new GradientAlphaKey(0f, 1f) });
            col.color = new ParticleSystem.MinMaxGradient(g);

            ps.Play();
            return ps;
        }

        /// <summary>A stopped, world-simulated, unparented, material-assigned ParticleSystem - unparented
        /// so a splash stays exactly where it landed while Max keeps moving.</summary>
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
            if (_burst == null) return;
            if (Application.isPlaying) Destroy(_burst.gameObject);
            else DestroyImmediate(_burst.gameObject);
        }
    }
}
