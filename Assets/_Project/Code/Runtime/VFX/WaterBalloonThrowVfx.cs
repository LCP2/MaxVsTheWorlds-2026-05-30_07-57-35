using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Rendering;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// The Water Balloon's thrown body (MV-334). The aim arc (<see cref="WaterBalloonAimMesh"/>,
    /// WV-241) only PREVIEWS a throw before release — nothing was ever visible during the actual
    /// flight, so a throw read as a silent pause before the splash showed up. This is the missing
    /// middle: a body that flies the exact same parabola the preview arc drew
    /// (<see cref="WaterBalloonAimMesh.LocalPositionOnArc"/>), so what you aimed is what you watch fly.
    ///
    /// Free-flying, not pooled — the same "short-lived, never seen twice, not worth a pool" lifetime
    /// <see cref="MaxWorlds.Enemies.HomingMissile"/> already uses for the Launcher's own projectile.
    /// Owned entirely by the art stream: it carries no gameplay state and makes no gameplay decision —
    /// <see cref="MaxWorlds.Weapons.PlayerAbilities.TryThrowWaterBalloon"/> computes the landing point
    /// and flight time and hands both to <see cref="Fire"/>; this only answers "what does the throw
    /// look like".
    /// </summary>
    [MaxWorlds.Core.PerfSection("vfx")]
    public sealed class WaterBalloonThrowVfx : MonoBehaviour
    {
        private const float BodyDiameter = 0.55f;   // MV-1541: ~26 px at the play camera
        private const float WobbleCyclesPerFlight = 4f;
        private const float WobbleAmount = 0.12f;
        private const float TrailParticleLifetime = 0.25f;

        /// <summary>MV-508: short motion smear, not a ribbon — see <see cref="BuildMotionTrail"/>.</summary>
        private const float MotionTrailTime = 0.12f;
        private const float MotionTrailWidth = 0.14f;

        // MV-1541: deep navy bomb (RGB 22,44,96), nothing in the projectile uses the hose water colour.
        private static readonly Color BodyColor = new Color(22f / 255f, 44f / 255f, 96f / 255f, 1f);
        private static readonly Color TrailColor = new Color(0.88f, 0.92f, 1f, 1f);
        private static readonly Color FuseColor = new Color(0.12f, 0.1f, 0.08f);
        private static readonly Color SparkColor = new Color(1f, 0.85f, 0.15f);
        private static readonly Color HighlightColor = new Color(1f, 1f, 1f);
        private const float ShadowRadius = 0.3f;
        private const float TargetRadius = 0.55f;

        private Vector3 _origin;
        private Vector3 _direction = Vector3.forward;
        private float _distance = 1f;
        private float _duration = 1f;
        private float _age;
        private Transform _body;
        private ParticleSystem _trail;
        private TrailRenderer _motionTrail;
        private Transform _spark;
        private GroundRing _shadow;
        private GroundRing _target;

        /// <summary>Launch a visible balloon from <paramref name="origin"/> toward
        /// <paramref name="landing"/>, arriving after <paramref name="durationSeconds"/> — the same
        /// point and timing the caller already computed for the splash it will land into, so the
        /// picture and the mechanic never drift apart.</summary>
        public static WaterBalloonThrowVfx Fire(Vector3 origin, Vector3 landing, float durationSeconds)
        {
            var go = new GameObject("WaterBalloonThrow (stand-in)");

            Vector3 toLanding = landing - origin;
            toLanding.y = 0f;
            Vector3 dir = toLanding.sqrMagnitude > 1e-4f ? toLanding.normalized : Vector3.forward;

            var vfx = go.AddComponent<WaterBalloonThrowVfx>();
            vfx.Init(origin, dir, toLanding.magnitude, Mathf.Max(0.01f, durationSeconds));
            return vfx;
        }

        private void Init(Vector3 origin, Vector3 direction, float distance, float durationSeconds)
        {
            _origin = origin;
            _direction = direction;
            _distance = Mathf.Max(0.01f, distance);
            _duration = durationSeconds;

            _body = BuildBody(transform, out _spark);
            BuildGroundMarks(origin);
            _motionTrail = BuildMotionTrail(transform);
            _trail = BuildTrail();
            ApplyProgress(0f);
        }

        /// <summary>MV-508 AC2 — same defensive reset as <see cref="MaxWorlds.Enemies.HomingMissile.ClearTrailForRespawn"/>:
        /// this throw is free-flying and always freshly Instantiated by <see cref="Fire"/> today, but
        /// if a future pool ever reuses the instance instead, calling this clears whatever trail
        /// history it still holds so a respawn at a new origin doesn't streak across the arena.</summary>
        public void ClearTrailForRespawn()
        {
            if (_motionTrail != null) _motionTrail.Clear();
        }

        /// <summary>World position at fraction <paramref name="t"/> of the flight — the same curve
        /// <see cref="WaterBalloonAimMesh.LocalPositionOnArc"/> draws for the preview arc, carried into
        /// world space by this throw's own origin and direction.</summary>
        public Vector3 PositionAt(float t)
        {
            Vector3 local = WaterBalloonAimMesh.LocalPositionOnArc(_distance, t);
            return _origin + _direction * local.z + Vector3.up * local.y;
        }

        /// <summary>Moves the balloon to fraction <paramref name="t"/> of its flight and re-shapes its
        /// squash/stretch. Public and separate from <see cref="Update"/> so a test can drive the flight
        /// directly — Unity never ticks <c>Update</c> outside Play mode.</summary>
        public void ApplyProgress(float t)
        {
            t = Mathf.Clamp01(t);
            transform.position = PositionAt(t);

            if (_shadow != null)
            {
                // dark ground shadow under the bomb for the whole flight; shrinks and fades with height
                Vector3 p = transform.position;
                float h = Mathf.Clamp01(p.y / 2f);
                _shadow.Show(new Vector3(p.x, _origin.y, p.z), ShadowRadius * (1f - 0.35f * h),
                    new Color(0f, 0f, 0f, 0.6f * (1f - 0.4f * h)));
            }

            if (_body == null) return;

            if (_spark != null)
            {
                // fizzing spark: deterministic flicker from flight progress
                float f = Mathf.Repeat(t * _duration * 18f, 1f);
                _spark.localScale = Vector3.one * Mathf.Lerp(0.16f, 0.34f, f);
            }

            // A rubber balloon flexes as it flies — a rigid sphere reads as a thrown ball, not water.
            // Squash along the flight axis, stretch across it.
            float wobble = Mathf.Sin(t * Mathf.PI * WobbleCyclesPerFlight) * WobbleAmount;
            _body.localScale = new Vector3(
                BodyDiameter * (1f - wobble),
                BodyDiameter * (1f - wobble),
                BodyDiameter * (1f + wobble));
        }

        private void Update()
        {
            _age += Time.deltaTime;
            float t = _duration > 0f ? _age / _duration : 1f;
            if (t >= 1f)
            {
                Destroy(gameObject);
                return;
            }

            ApplyProgress(t);
            EmitTrail();
        }

        private void EmitTrail()
        {
            if (_trail == null) return;
            var ep = new ParticleSystem.EmitParams
            {
                applyShapeToPosition = false,
                position = transform.position,
                velocity = Vector3.zero,
                startSize = BodyDiameter * Random.Range(0.35f, 0.6f),
                startLifetime = TrailParticleLifetime,
                startColor = TrailColor,
            };
            _trail.Emit(ep, 1);
        }

        /// <summary>The visible bomb: a deep-navy sphere with a white specular highlight, a short fuse
        /// and a flickering yellow spark at its tip. (The ticket's thin white rim is not built: a rim
        /// needs a view-dependent shader, and Lee judges the look on Staging.)</summary>
        private static Transform BuildBody(Transform parent, out Transform spark)
        {
            // MV-350 audit: none of these parts is IDamageable, so with nothing marking them
            // RuntimeSurfaceDirector would claim them and overwrite the tints.
            parent.gameObject.AddComponent<KeepsOwnMaterial>();

            var body = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            body.name = "Body";
            StripCollider(body);
            body.transform.SetParent(parent, false);
            body.transform.localScale = Vector3.one * BodyDiameter;
            var mat = MaterialLibrary.Tinted(SurfaceKind.Metal, BodyColor);
            if (mat != null) body.GetComponent<MeshRenderer>().sharedMaterial = mat;

            Part(body.transform, "Highlight", PrimitiveType.Sphere, HighlightColor,
                new Vector3(-0.22f, 0.38f, -0.2f), new Vector3(0.22f, 0.16f, 0.22f));

            // Fuse sticks up from the top; the spark sits on its tip.
            Part(body.transform, "Fuse", PrimitiveType.Cylinder, FuseColor,
                new Vector3(0f, 0.58f, 0f), new Vector3(0.12f, 0.12f, 0.12f));
            spark = Part(body.transform, "Spark", PrimitiveType.Sphere, SparkColor,
                new Vector3(0f, 0.78f, 0f), Vector3.one * 0.25f);

            return body.transform;
        }

        private static Transform Part(Transform parent, string name, PrimitiveType type, Color tone,
            Vector3 localPos, Vector3 localScale)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            StripCollider(go);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            var m = MaterialLibrary.Tinted(SurfaceKind.Metal, tone);
            if (m != null) go.GetComponent<MeshRenderer>().sharedMaterial = m;
            return go.transform;
        }

        /// <summary>Soft ground shadow under the flight, plus a white ring-and-cross target marker at
        /// the landing point from throw to impact (the landing is origin + direction * distance).</summary>
        private void BuildGroundMarks(Vector3 origin)
        {
            _shadow = GroundRing.Create("WaterBombShadow", VfxMaterials.Glow());
            _shadow.Lift = GroundRing.GroundLift * 0.5f;

            _target = GroundRing.Create("WaterBombTarget");
            Vector3 landing = origin + _direction * _distance;
            _target.Show(new Vector3(landing.x, origin.y, landing.z), TargetRadius, new Color(1f, 1f, 1f, 0.95f));
            var crossMat = VfxMaterials.AlphaBlendTinted(VfxMaterials.Solid(), Color.white);
            foreach (var scale in new[] { new Vector3(0.5f, 0.06f, 1f), new Vector3(0.06f, 0.5f, 1f) })
            {
                var arm = GameObject.CreatePrimitive(PrimitiveType.Quad);
                arm.name = "TargetCross";
                StripCollider(arm);
                arm.transform.SetParent(_target.transform, false);
                arm.transform.localPosition = new Vector3(0f, 0f, -0.002f);
                arm.transform.localScale = scale;
                var r = arm.GetComponent<MeshRenderer>();
                if (crossMat != null) r.sharedMaterial = crossMat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                arm.AddComponent<KeepsOwnMaterial>();
            }
        }

        /// <summary>MV-508: same "connect one frame's position to the next" fix as
        /// <see cref="MaxWorlds.Enemies.HomingMissile"/>'s own trail — a fast body with no smear reads
        /// as strobing rather than a throw. Sourced from <see cref="MaterialLibrary"/> like the body's
        /// own material, so it participates in the same tint/caching rules; the root already carries
        /// <see cref="KeepsOwnMaterial"/>, which covers this too. Distinct from <see cref="_trail"/>,
        /// the existing droplet particle trail — this is the geometric motion smear, that is water
        /// droplets shedding off the balloon.</summary>
        private static TrailRenderer BuildMotionTrail(Transform parent)
        {
            var trail = parent.gameObject.AddComponent<TrailRenderer>();
            trail.time = MotionTrailTime;
            trail.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f));
            trail.widthMultiplier = MotionTrailWidth;
            trail.minVertexDistance = 0.03f;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.receiveShadows = false;
            trail.sharedMaterial = MaterialLibrary.Tinted(SurfaceKind.Metal, TrailColor);

            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(TrailColor, 0f), new GradientColorKey(TrailColor, 1f) },
                new[] { new GradientAlphaKey(0.8f, 0f), new GradientAlphaKey(0f, 1f) });
            trail.colorGradient = gradient;

            trail.Clear();
            return trail;
        }

        private ParticleSystem BuildTrail()
        {
            var go = new GameObject("WaterBalloonTrail");
            var ps = go.AddComponent<ParticleSystem>();

            var main = ps.main;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startSpeed = 0f;
            main.startLifetime = TrailParticleLifetime;
            main.startSize = BodyDiameter * 0.5f;
            main.startColor = TrailColor;
            main.maxParticles = 60;
            main.gravityModifier = 0.8f;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.enabled = false;

            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.alignment = ParticleSystemRenderSpace.View;
            r.sortMode = ParticleSystemSortMode.Distance;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.sharedMaterial = VfxMaterials.AlphaBlend(VfxMaterials.Droplet());

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(TrailColor, 0f), new GradientColorKey(TrailColor, 1f) },
                new[] { new GradientAlphaKey(0.7f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = new ParticleSystem.MinMaxGradient(gradient);

            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ps.Play();
            return ps;
        }

        private static void StripCollider(GameObject go)
        {
            var c = go.GetComponent<Collider>();
            if (c == null) return;
            if (Application.isPlaying) Destroy(c);
            else DestroyImmediate(c);
        }

        private void OnDestroy()
        {
            Dispose(_trail != null ? _trail.gameObject : null);
            Dispose(_shadow != null ? _shadow.gameObject : null);
            Dispose(_target != null ? _target.gameObject : null);
        }

        private static void Dispose(GameObject go)
        {
            if (go == null) return;
            if (Application.isPlaying) Destroy(go);
            else DestroyImmediate(go);
        }
    }
}
