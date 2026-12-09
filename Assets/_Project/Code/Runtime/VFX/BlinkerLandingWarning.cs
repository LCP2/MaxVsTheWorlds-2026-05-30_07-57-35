using System.Collections.Generic;
using UnityEngine;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// MV-1542: the Blinker's landing warning. While a Blinker winds up a teleport, a violet ring (the
    /// Blinker teleport hue, <c>CombatVfx.SurgeDeep</c>) sits flat on the ground at the exact landing
    /// point, 1.0 m radius with four white ticks. It tightens 1.15 R -> 1.0 R and brightens over the
    /// wind-up, and its centre fills in the last ~0.1 s. Cosmetic only: it carries no gameplay state.
    ///
    /// Pooled: instances are parked in a static stack and reused, so after the first teleport there is
    /// no allocation per teleport. One instance per winding-up Blinker (<see cref="Acquire"/> /
    /// <see cref="Release"/>), owned by <c>RobotEnemy</c>.
    /// </summary>
    public sealed class BlinkerLandingWarning : MonoBehaviour
    {
        public const float Radius = 1.0f;
        public const float StartRadiusScale = 1.15f;
        public const float FillSeconds = 0.1f;
        private const int TickCount = 4;
        private const float TickLength = 0.28f;   // metres (radial)
        private const float TickWidth = 0.07f;

        private static readonly Color RingColor = new Color(0.45f, 0.15f, 0.85f, 1f);   // CombatVfx.SurgeDeep
        private static readonly Color FillColor = new Color(0.65f, 0.4f, 0.95f, 1f);

        private static readonly Stack<BlinkerLandingWarning> Pool = new Stack<BlinkerLandingWarning>();

        private GroundRing _ring;
        private GroundRing _fill;
        private readonly GroundRing[] _ticks = new GroundRing[TickCount];

        /// <summary>Take a warning from the pool (building one only the first time).</summary>
        public static BlinkerLandingWarning Acquire()
        {
            while (Pool.Count > 0)
            {
                var pooled = Pool.Pop();
                if (pooled == null) continue;
                if (!pooled.IsIntact)
                {
                    // MV-1570: a child ring was destroyed under the pooled parent (teardown sweep) - discard it.
                    if (Application.isPlaying) Destroy(pooled.gameObject);
                    else DestroyImmediate(pooled.gameObject);
                    continue;
                }
                return pooled;
            }
            var go = new GameObject("BlinkerLandingWarning");
            var w = go.AddComponent<BlinkerLandingWarning>();
            w.Build();
            go.SetActive(false);
            return w;
        }

        /// <summary>Hide a warning and return it to the pool.</summary>
        public static void Release(BlinkerLandingWarning w)
        {
            if (w == null) return;
            w.Hide();
            Pool.Push(w);
        }

        /// <summary>Clears the static pool (test isolation / scene teardown).</summary>
        public static void ResetPool()
        {
            while (Pool.Count > 0)
            {
                var w = Pool.Pop();
                if (w == null) continue;
                if (Application.isPlaying) Destroy(w.gameObject);
                else DestroyImmediate(w.gameObject);
            }
        }

        /// <summary>MV-1570: true while every child ring still exists (Unity == null, never ?.).</summary>
        private bool IsIntact
        {
            get
            {
                if (_ring == null || _fill == null) return false;
                for (int i = 0; i < TickCount; i++) if (_ticks[i] == null) return false;
                return true;
            }
        }

        public bool Visible => gameObject.activeSelf;

        /// <summary>The ground point the warning is centred on (its root position).</summary>
        public Vector3 Point => transform.position;

        private void Rebuild()
        {
            if (_ring != null) { if (Application.isPlaying) Destroy(_ring.gameObject); else DestroyImmediate(_ring.gameObject); }
            if (_fill != null) { if (Application.isPlaying) Destroy(_fill.gameObject); else DestroyImmediate(_fill.gameObject); }
            for (int i = 0; i < TickCount; i++)
                if (_ticks[i] != null) { if (Application.isPlaying) Destroy(_ticks[i].gameObject); else DestroyImmediate(_ticks[i].gameObject); }
            Build();
        }

        private void Build()
        {
            _ring = GroundRing.Create("LandingRing");
            _ring.transform.SetParent(transform, worldPositionStays: true);
            _fill = GroundRing.Create("LandingFill");
            _fill.transform.SetParent(transform, worldPositionStays: true);
            _fill.Lift = GroundRing.GroundLift * 0.9f;
            for (int i = 0; i < TickCount; i++)
            {
                _ticks[i] = GroundRing.Create("LandingTick" + i);
                _ticks[i].transform.SetParent(transform, worldPositionStays: true);
                _ticks[i].Lift = GroundRing.GroundLift * 1.1f;
            }
        }

        /// <summary>Show/update the warning at <paramref name="point"/> for wind-up progress
        /// <paramref name="windupSeconds"/> of <paramref name="totalSeconds"/>.</summary>
        public void Show(Vector3 point, float windupSeconds, float totalSeconds)
        {
            if (!gameObject.activeSelf) gameObject.SetActive(true);
            transform.position = point;
            if (!IsIntact) Rebuild();   // MV-1570: children destroyed while we were held by an enemy

            float p = totalSeconds > 0f ? Mathf.Clamp01(windupSeconds / totalSeconds) : 1f;
            float r = Radius * Mathf.Lerp(StartRadiusScale, 1f, p);
            float bright = Mathf.Lerp(0.45f, 1f, p);

            var rc = RingColor; rc.a = bright;
            _ring.Show(point, r, rc);

            // Ticks sit just outside the ring, rotating a little as it tightens.
            float spin = (1f - p) * 25f * Mathf.Deg2Rad;
            for (int i = 0; i < TickCount; i++)
            {
                float a = spin + i * Mathf.PI * 0.5f;
                Vector3 dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                var t = _ticks[i];
                t.Show(point + dir * (r + TickLength * 0.5f), TickWidth * 0.5f, new Color(1f, 1f, 1f, bright));
                // a short radial dash: stretch the (flat, Euler 90,0,0) quad along its local Y = world Z before turning.
                t.transform.rotation = Quaternion.Euler(90f, 0f, 0f) * Quaternion.Euler(0f, 0f, -a * Mathf.Rad2Deg);
                t.transform.localScale = new Vector3(TickWidth, TickLength, 1f);
            }

            float fillT = totalSeconds - windupSeconds;
            if (fillT <= FillSeconds)
            {
                var fc = FillColor; fc.a = Mathf.Lerp(0.2f, 0.9f, 1f - Mathf.Clamp01(fillT / FillSeconds));
                _fill.Show(point, 0.3f, fc);
            }
            else _fill.Hide();
        }

        public void Hide()
        {
            if (gameObject.activeSelf) gameObject.SetActive(false);
        }
    }
}
