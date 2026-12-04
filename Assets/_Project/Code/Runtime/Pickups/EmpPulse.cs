using System.Collections.Generic;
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

        /// <summary>Stun length - the standard booster duration. Tunable.</summary>
        public const float StunSeconds = BoosterState.Duration;

        private static VfxBurst s_sparks;

        /// <summary>Fire the pulse from <paramref name="origin"/>. Returns the ring so a caller can advance it.</summary>
        public static EmpPulseRing Trigger(Vector3 origin, bool withScreenFlash = true)
        {
            var go = new GameObject("EmpPulseRing");
            var ring = go.AddComponent<EmpPulseRing>();
            ring.Begin(origin, withScreenFlash);
            return ring;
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

    /// <summary>The expanding shock ring: the visual AND the thing that stuns robots as it reaches them.</summary>
    [MaxWorlds.Core.PerfSection("vfx")]
    public sealed class EmpPulseRing : MonoBehaviour
    {
        private const int Segments = 72;
        private const float RingWidth = 0.3f;
        private const float EdgeWidth = 0.16f;
        private const float FlashAlpha = 0.25f;
        private const float FlashSeconds = 0.15f;

        private readonly List<RobotEnemy> _pending = new List<RobotEnemy>();
        private Vector3 _origin;
        private float _age;
        private LineRenderer _blue;
        private LineRenderer _edge;
        private Image _flash;
        private GameObject _flashCanvas;

        /// <summary>The current ring radius, metres.</summary>
        public float CurrentRadius => Mathf.Clamp01(_age / EmpPulse.RingSeconds) * EmpPulse.Radius;

        public bool Finished => _age >= EmpPulse.RingSeconds && _pending.Count == 0;

        internal void Begin(Vector3 origin, bool screenFlash)
        {
            _origin = origin;
            foreach (var r in RobotEnemy.All)
                if (r != null && r.IsAlive) _pending.Add(r);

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

        /// <summary>Advance the ring by <paramref name="dt"/> seconds and stun everything it now covers.</summary>
        public void Advance(float dt)
        {
            _age += dt;
            float radius = CurrentRadius;
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                RobotEnemy r = _pending[i];
                if (r == null || !r.IsAlive) { _pending.RemoveAt(i); continue; }
                Vector3 d = r.transform.position - _origin;
                d.y = 0f;
                if (d.magnitude <= radius)
                {
                    r.StunEmp(EmpPulse.StunSeconds);
                    _pending.RemoveAt(i);
                }
            }
            // anything still outside once the ring has finished is out of reach for good
            if (_age >= EmpPulse.RingSeconds) _pending.Clear();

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
