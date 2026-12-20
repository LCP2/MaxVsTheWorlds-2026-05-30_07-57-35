using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Enemies;
using MaxWorlds.VFX;

namespace MaxWorlds.Pickups
{
    /// <summary>
    /// MV-1511: the EMP PULSE booster. Collecting it fires a shock ring from Max (0 -> <see cref="Radius"/> m over
    /// <see cref="RingSeconds"/>) that stuns every live <see cref="RobotEnemy"/> inside it for
    /// <see cref="StunSeconds"/> as the ring reaches it. Bosses are never <see cref="RobotEnemy"/>s, so they are
    /// immune by construction. Robots that spawn after the trigger are not in the snapshot and are unaffected.
    /// </summary>
    public static class EmpPulse
    {
        /// <summary>Stun reach, metres (horizontal, through walls). Tunable.</summary>
        public const float Radius = 15f;

        /// <summary>Seconds the ring takes to expand to <see cref="Radius"/>.</summary>
        public const float RingSeconds = 0.5f;

        /// <summary>MV-1664: how long the whole world is silenced - every robot and every shed gun, at any
        /// distance. Decoupled from <see cref="BoosterState.Duration"/>, which other boosters keep. Tunable.</summary>
        public const float SilenceSeconds = 10f;

        /// <summary>Kept for callers that read the old name; now the same window.</summary>
        public const float StunSeconds = SilenceSeconds;

        private static VfxBurst s_sparks;
        private static float s_silenceRemaining;
        private static float s_sparkTimer;

        /// <summary>MV-1664: seconds left in the world-wide silence window (0 when none).</summary>
        public static float SilenceRemaining => s_silenceRemaining;

        /// <summary>MV-1664: true while the world-wide EMP window is open.</summary>
        public static bool IsSilenced => s_silenceRemaining > 0f;

        /// <summary>MV-1664: advance the silence window (driven by BoosterDirector; tests call it directly).</summary>
        public static void Tick(float dt)
        {
            if (s_silenceRemaining <= 0f) return;
            s_silenceRemaining = Mathf.Max(0f, s_silenceRemaining - dt);
        }

        /// <summary>MV-1664: close the window (scene change / test teardown).</summary>
        public static void ResetSilence() { s_silenceRemaining = 0f; s_sparkTimer = 0f; }

        /// <summary>MV-1664: a fitting's periodic spark while silenced; true when it is time to emit one.</summary>
        public static bool SparkDue(float dt, ref float timer)
        {
            timer -= dt;
            if (timer > 0f) return false;
            timer = Random.Range(0.5f, 1f);
            return true;
        }

        /// <summary>Fire the pulse from <paramref name="origin"/>. Returns the ring so a caller can advance it.</summary>
        public static EmpPulseRing Trigger(Vector3 origin, bool withScreenFlash = true)
        {
            s_silenceRemaining = SilenceSeconds;
            // MV-1664: every live enemy robot, any distance, is stunned at once; the ring is visual only.
            foreach (var r in RobotEnemy.All)
                if (r != null && r.IsAlive && r.Team == MaxWorlds.Core.Team.Enemy) r.StunEmp(SilenceSeconds);
            ClearHostileProjectiles();
            var go = new GameObject("EmpPulseRing");
            var ring = go.AddComponent<EmpPulseRing>();
            ring.Begin(origin, withScreenFlash);
            return ring;
        }

        /// <summary>MV-1664: clear hostile projectiles in flight (Bolter/Spiker bolts, homing missiles, corrosive globs) with a spark.</summary>
        private static void ClearHostileProjectiles()
        {
            foreach (var b in Object.FindObjectsByType<BolterBolt>(FindObjectsSortMode.None)) KillProjectile(b != null ? b.gameObject : null);
            foreach (var m in Object.FindObjectsByType<HomingMissile>(FindObjectsSortMode.None)) KillProjectile(m != null ? m.gameObject : null);
            foreach (var g in Object.FindObjectsByType<CorrosiveGlob>(FindObjectsSortMode.None)) KillProjectile(g != null ? g.gameObject : null);
        }

        private static void KillProjectile(GameObject go)
        {
            if (go == null) return;
            if (Application.isPlaying) { Spark(go.transform.position); Object.Destroy(go); }
            else Object.DestroyImmediate(go);
        }

        /// <summary>One blue electric spark burst on a stunned robot's body.</summary>
        public static void Spark(Vector3 pos)
        {
            if (s_sparks == null)
                s_sparks = new VfxBurst("EmpSparks", VfxMaterials.Additive(VfxMaterials.Glow()), 120, 0f, perFrameCap: 12, stretched: true);
            Color blue = BoosterState.ColorOf(BoosterKind.EmpPulse);
            s_sparks.Emit(pos, 4, Vector3.up, 180f, 2f, 4f, 0.12f, 0.12f, 0.2f, 0.2f, blue, Color.white);
        }
    }

    /// <summary>The expanding shock ring - visual only since MV-1664 (the stun is world-wide, applied at trigger).</summary>
    [MaxWorlds.Core.PerfSection("vfx")]
    public sealed class EmpPulseRing : MonoBehaviour
    {
        private const int Segments = 72;
        private const float RingWidth = 0.3f;
        private const float EdgeWidth = 0.16f;
        private const float FlashAlpha = 0.25f;
        private const float FlashSeconds = 0.15f;

        private Vector3 _origin;
        private float _age;
        private LineRenderer _blue;
        private LineRenderer _edge;
        private Image _flash;
        private GameObject _flashCanvas;

        /// <summary>The current ring radius, metres.</summary>
        public float CurrentRadius => Mathf.Clamp01(_age / EmpPulse.RingSeconds) * EmpPulse.Radius;

        public bool Finished => _age >= EmpPulse.RingSeconds;

        internal void Begin(Vector3 origin, bool screenFlash)
        {
            _origin = origin;
            Color blue = BoosterState.ColorOf(BoosterKind.EmpPulse);
            _blue = MakeLine("Ring", blue, RingWidth);
            _edge = MakeLine("Edge", Color.white, EdgeWidth);
            if (screenFlash && Application.isPlaying) BuildFlash(blue);
            Redraw();
        }

        private LineRenderer MakeLine(string name, Color c, float width)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.loop = true;
            lr.useWorldSpace = true;
            lr.positionCount = Segments;
            lr.widthMultiplier = width;
            lr.alignment = LineAlignment.TransformZ;
            lr.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.sharedMaterial = VfxMaterials.Additive(VfxMaterials.Glow());
            lr.startColor = c;
            lr.endColor = c;
            return lr;
        }

        private void BuildFlash(Color blue)
        {
            _flashCanvas = new GameObject("EmpFlash", typeof(Canvas));
            _flashCanvas.transform.SetParent(transform, false);
            var canvas = _flashCanvas.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            var img = new GameObject("Tint", typeof(RectTransform), typeof(Image));
            img.transform.SetParent(_flashCanvas.transform, false);
            var rt = (RectTransform)img.transform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            _flash = img.GetComponent<Image>();
            _flash.raycastTarget = false;
            _flash.color = new Color(blue.r, blue.g, blue.b, FlashAlpha);
        }

        /// <summary>Advance the ring by <paramref name="dt"/> seconds.</summary>
        public void Advance(float dt)
        {
            _age += dt;
            Redraw();
            if (_flash != null)
            {
                float a = FlashAlpha * Mathf.Clamp01(1f - _age / FlashSeconds);
                var c = _flash.color; c.a = a; _flash.color = c;
                if (_age >= FlashSeconds) { Destroy(_flashCanvas); _flash = null; }
            }
            if (_age >= EmpPulse.RingSeconds + 0.15f) DestroySelf();
        }

        private void DestroySelf()
        {
            if (Application.isPlaying) Destroy(gameObject); else DestroyImmediate(gameObject);
        }

        private void Redraw()
        {
            float r = Mathf.Max(0.01f, CurrentRadius);
            float fade = _age <= EmpPulse.RingSeconds ? 1f : Mathf.Clamp01(1f - (_age - EmpPulse.RingSeconds) / 0.15f);
            Color blue = BoosterState.ColorOf(BoosterKind.EmpPulse) * (fade * 2.2f);   // additive: boosted so it reads over bright ground
            Color white = Color.white * (fade * 2f);
            _blue.startColor = blue; _blue.endColor = blue;
            _edge.startColor = white; _edge.endColor = white;
            float y = _origin.y + 0.08f;
            for (int i = 0; i < Segments; i++)
            {
                float ang = i / (float)Segments * Mathf.PI * 2f;
                var p = new Vector3(_origin.x + Mathf.Cos(ang) * r, y, _origin.z + Mathf.Sin(ang) * r);
                _blue.SetPosition(i, p);
                _edge.SetPosition(i, new Vector3(p.x, y + 0.01f, p.z));
            }
        }

        private void Update() => Advance(Time.deltaTime);
    }
}
