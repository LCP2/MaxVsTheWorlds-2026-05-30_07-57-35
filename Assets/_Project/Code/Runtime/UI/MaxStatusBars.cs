using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Player;

namespace MaxWorlds.UI
{
    /// <summary>MV-1509: how worried Max's own status HUD is. Drives the pulse, shake and vignette.</summary>
    public enum MaxStatusState { Normal, Low, Critical }

    /// <summary>
    /// MV-1509: Max's own status, as two long fixed bars side by side across the top of the HUD —
    /// HEALTH left, WEAPON right (mirrored), with a booster icon in the gap between them — replacing the
    /// floating <c>WorldHealthBar</c> over his head (robots, gates and bosses keep theirs). Owned and
    /// ticked by <see cref="HudController"/>; plain class, no MonoBehaviour, so it adds no per-frame
    /// component of its own.
    ///
    /// Layout is computed from the safe-area root's real width (<see cref="ApplyLayout"/>): HEALTH starts
    /// right of HOME, WEAPON ends left of the RIG hex, the two are equal width (max 760 ref px) and
    /// centred on the span between those limits with a 74 px gap that the booster icon sits in. On a
    /// 1920 canvas the RIG hex (x 1733-1906) leaves room for 736 px bars rather than 760; narrower
    /// aspects shrink both equally and the gap never falls under 40 px.
    /// </summary>
    public sealed class MaxStatusBars
    {
        public const float BarHeight = 24f;
        public const float CornerRadius = 6f;       // MV-1517: slight lozenge ends
        public const float TrackAlpha = 0.45f;
        public const float FillAlpha = 0.75f;
        public const float BarMaxWidth = 760f;
        public const float TopEdge = 30f;
        public const float LeftLimit = 170f;       // HOME ends at 154, +16
        public const float RightReserve = 203f;    // RIG hex: 14 inset + 173 wide, +16
        public const float CentreGap = 74f;
        public const float BoosterSize = 60f;
        public const float DamageChipSeconds = 0.4f;
        public const float LowGaugeFraction = 0.20f;

        private static readonly Color PanelColor = new Color(0.05f, 0.06f, 0.09f, TrackAlpha);
        private static readonly Color BoneWhite = new Color(0.96f, 0.94f, 0.86f);
        private static readonly Color VignetteRed = new Color(0.85f, 0.08f, 0.06f, 1f);

        private readonly RectTransform _root;
        private RectTransform _healthRoot, _weaponRoot, _boosterRoot;
        private Image _healthTrack, _weaponTrack;
        private Image _healthFill, _healthChip, _healthPlating, _weaponFill;
        private Text _hpText, _weaponLabel, _lowLabel;
        private Image _weaponShimmer;
        private Text _weaponInf;
        private bool _bottomless, _bottomlessDim;
        private Image _boosterRing, _boosterDisc;
        private Text _boosterGlyph;
        private Image _vignette;

        private float _layoutWidth = -1f;
        private float _barWidth = 600f;
        private float _platingFraction;
        private float _healthBaseX;
        private float _chipFraction = 1f, _chipStart = 1f, _chipTarget = 1f, _chipT = DamageChipSeconds;
        private float _lastFraction = 1f;

        /// <summary>The state the view is drawing from — what the pulse/shake/vignette key off.</summary>
        public MaxStatusState State { get; private set; } = MaxStatusState.Normal;
        public bool VignetteEnabled => _vignette != null && _vignette.enabled;
        public bool LowGaugeShown => _lowLabel != null && _lowLabel.gameObject.activeSelf;
        public RectTransform HealthRect => _healthRoot;
        public Image HealthTrack => _healthTrack;
        public Image WeaponTrack => _weaponTrack;
        public Image HealthFill => _healthFill;
        public Image WeaponFill => _weaponFill;
        public RectTransform WeaponRect => _weaponRoot;
        public RectTransform BoosterRect => _boosterRoot;
        public bool BoosterVisible => _boosterRoot != null && _boosterRoot.gameObject.activeSelf;
        public float DamageChipFraction => _chipFraction;

        /// <summary>Pure: Normal above <see cref="HealthBarColor.Hurt"/>, Low from there down, Critical
        /// from <see cref="HealthBarColor.Critical"/> down.</summary>
        public static MaxStatusState StateFor(float fraction)
        {
            if (fraction <= HealthBarColor.Critical) return MaxStatusState.Critical;
            if (fraction <= HealthBarColor.Hurt) return MaxStatusState.Low;
            return MaxStatusState.Normal;
        }

        public MaxStatusBars(RectTransform safeRoot, RectTransform fullRoot, Sprite box, Sprite disc, Sprite ring)
        {
            _root = safeRoot;

            // Screen-edge vignette — on the full-screen root, never a raycast target.
            var vg = NewRect("Critical Vignette", fullRoot);
            Stretch(vg);
            _vignette = vg.gameObject.AddComponent<Image>();
            _vignette.sprite = VignetteSprite();
            _vignette.color = new Color(VignetteRed.r, VignetteRed.g, VignetteRed.b, 0f);
            _vignette.raycastTarget = false;
            _vignette.enabled = false;

            // HEALTH — pivot centre so the 1.00 -> 1.04 pulse grows evenly.
            _healthRoot = NewBar("Health Bar", safeRoot, box, out _healthTrack);
            _healthChip = NewFill(_healthRoot, box, Color.white, "Damage Chip", Image.OriginHorizontal.Left);
            _healthFill = NewFill(_healthRoot, box, Color.gray, "Health Fill", Image.OriginHorizontal.Left);
            _healthPlating = NewFill(_healthRoot, box, Color.clear, "Health Plating", Image.OriginHorizontal.Left);
            _healthPlating.enabled = false;
            NewLabel(_healthRoot, "HEALTH", TextAnchor.MiddleLeft);
            _hpText = NewLabel(_healthRoot, "", TextAnchor.MiddleRight);

            // WEAPON — MV-1517: fills from the LEFT like health; the fill's right edge moves left as it drains.
            _weaponRoot = NewBar("Weapon Bar", safeRoot, box, out _weaponTrack);
            _weaponFill = NewFill(_weaponRoot, box, Color.cyan, "Weapon Fill", Image.OriginHorizontal.Left);
            _weaponLabel = NewLabel(_weaponRoot, "WEAPON", TextAnchor.MiddleRight);
            _lowLabel = NewLabel(_weaponRoot, "LOW", TextAnchor.MiddleLeft);
            _lowLabel.gameObject.SetActive(false);
            // MV-1513 BOTTOMLESS: shimmer band sweeping along the locked-full gauge + an infinity sign at its right end.
            _weaponShimmer = NewImage(_weaponRoot, box, new Color(1f, 1f, 1f, 0.7f), "Bottomless Shimmer");
            _weaponShimmer.type = Image.Type.Sliced;
            _weaponShimmer.enabled = false;
            _weaponInf = NewLabel(_weaponRoot, "\u221E", TextAnchor.MiddleRight);
            _weaponInf.fontSize = 26;
            _weaponInf.color = Color.black;
            _weaponInf.gameObject.SetActive(false);

            // BOOSTER ICON — dark disc, glyph, clockwise-draining ring; hidden until a booster is active.
            _boosterRoot = NewRect("Booster Icon", safeRoot);
            Anchor(_boosterRoot, new Vector2(0.5f, 0.5f));
            _boosterRoot.sizeDelta = new Vector2(BoosterSize, BoosterSize);
            _boosterDisc = NewImage(_boosterRoot, disc, new Color(0.04f, 0.05f, 0.08f, FillAlpha), "Disc");
            Stretch(_boosterDisc.rectTransform);
            _boosterRing = NewImage(_boosterRoot, ring, BoneWhite, "Ring");
            Stretch(_boosterRing.rectTransform);
            _boosterRing.type = Image.Type.Filled;
            _boosterRing.fillMethod = Image.FillMethod.Radial360;
            _boosterRing.fillOrigin = (int)Image.Origin360.Top;
            _boosterRing.fillClockwise = true;
            _boosterGlyph = NewLabel(_boosterRoot, "", TextAnchor.MiddleCenter);
            Stretch(_boosterGlyph.rectTransform);
            _boosterGlyph.fontSize = 30;
            _boosterGlyph.fontStyle = FontStyle.Bold;
            _boosterRoot.gameObject.SetActive(false);

            ApplyLayout();
        }

        // ---------- layout ----------

        /// <summary>Re-solves both bars and the booster icon against the safe-area root's current width.
        /// Cheap no-op when the width has not changed; pass <paramref name="force"/> after resizing a
        /// canvas outside the normal frame loop (tests).</summary>
        public void ApplyLayout(bool force = false)
        {
            float w = _root.rect.width;
            if (!force && Mathf.Approximately(w, _layoutWidth)) return;
            _layoutWidth = w;

            float right = w - RightReserve;
            float barWidth = Mathf.Clamp((right - LeftLimit - CentreGap) * 0.5f, 120f, BarMaxWidth);
            float centre = (LeftLimit + right) * 0.5f;
            float healthLeft = centre - CentreGap * 0.5f - barWidth;
            float weaponLeft = centre + CentreGap * 0.5f;
            float cy = -(TopEdge + BarHeight * 0.5f);
            _barWidth = barWidth;

            _healthBaseX = healthLeft + barWidth * 0.5f;
            _healthRoot.sizeDelta = new Vector2(barWidth, BarHeight);
            _healthRoot.anchoredPosition = new Vector2(_healthBaseX, cy);

            _weaponRoot.sizeDelta = new Vector2(barWidth, BarHeight);
            _weaponRoot.anchoredPosition = new Vector2(weaponLeft + barWidth * 0.5f, cy);

            _boosterRoot.anchoredPosition = new Vector2(centre, cy);
        }

        // ---------- booster / plating API (used by the booster ticket) ----------

        public void SetBoosterIcon(bool visible, float fraction, Color color, string glyph)
        {
            _boosterRoot.gameObject.SetActive(visible);
            if (!visible) return;
            _boosterRing.fillAmount = Mathf.Clamp01(fraction);
            _boosterRing.color = color;
            _boosterGlyph.color = color;
            _boosterGlyph.text = glyph ?? "";
        }

        /// <summary>MV-1513: BOTTOMLESS look on the weapon gauge - locked full, cyan-white, shimmer + infinity sign.
        /// <paramref name="dim"/> is the flicker half in the last 5 s.</summary>
        public void SetWeaponBottomless(bool active, bool dim)
        {
            _bottomless = active;
            _bottomlessDim = dim;
            if (_weaponShimmer != null) _weaponShimmer.enabled = active && !dim;
            if (_weaponInf != null) _weaponInf.gameObject.SetActive(active);
            if (active) _weaponLabel.text = "";
            else _weaponLabel.text = "WEAPON";
        }

        /// <summary>Overlays a coloured plating on the health bar's fill, 0 = none.</summary>
        public void SetHealthPlating(float fraction, Color color)
        {
            _platingFraction = Mathf.Clamp01(fraction);
            SetFill(_healthPlating, _platingFraction);
            _healthPlating.color = WithAlpha(color, FillAlpha);
        }

        // ---------- per-frame ----------

        public void Tick(float dt, float time, PlayerHealth health, float gauge, Color gaugeColor)
        {
            ApplyLayout();

            float f = health != null ? Mathf.Clamp01(health.Normalized) : 1f;
            State = StateFor(f);

            // Health fill + colour (HealthBarColor thresholds/flash unchanged).
            SetFill(_healthFill, f);
            _healthFill.color = WithAlpha(HealthBarColor.At(f, time, desaturateWhenHealthy: true), FillAlpha);
            _hpText.text = health != null ? Mathf.CeilToInt(health.Current).ToString() : "";

            // Damage chip: white segment of the lost portion, draining to the new value over 0.4 s.
            if (f < _lastFraction - 0.0001f)
            {
                _chipStart = _chipFraction;
                _chipTarget = f;
                _chipT = 0f;
            }
            _lastFraction = f;
            if (f > _chipFraction) { _chipFraction = f; _chipStart = f; _chipTarget = f; _chipT = DamageChipSeconds; }
            else if (_chipT < DamageChipSeconds)
            {
                _chipT = Mathf.Min(DamageChipSeconds, _chipT + dt);
                _chipFraction = Mathf.Lerp(_chipStart, _chipTarget, _chipT / DamageChipSeconds);
            }
            SetFill(_healthChip, Mathf.Max(f, _chipFraction));
            SetFill(_healthPlating, _platingFraction);

            // MV-1518: no size pulse / shake. The fill gently blinks its brightness instead:
            // Low 1.2 Hz between 100% and 55%; Critical 2.5 Hz between 100% and 40%.
            if (State != MaxStatusState.Normal)
            {
                bool c2 = State == MaxStatusState.Critical;
                float hz = c2 ? 2.5f : 1.2f;
                float min = c2 ? 0.40f : 0.55f;
                float k = Mathf.Lerp(min, 1f, 0.5f + 0.5f * Mathf.Sin(time * 2f * Mathf.PI * hz));
                var hc = _healthFill.color;
                _healthFill.color = new Color(hc.r * k, hc.g * k, hc.b * k, hc.a);
            }
            _healthRoot.localScale = Vector3.one;
            var p = _healthRoot.anchoredPosition;
            p.x = _healthBaseX;
            _healthRoot.anchoredPosition = p;

            // Vignette: enabled only while Critical; alpha 0 -> 0.35 -> 0 sine at 1.5 Hz.
            bool crit = State == MaxStatusState.Critical;
            _vignette.enabled = crit;
            if (crit)
            {
                float a = 0.35f * (0.5f - 0.5f * Mathf.Cos(time * 2f * Mathf.PI * 1.5f));
                _vignette.color = new Color(VignetteRed.r, VignetteRed.g, VignetteRed.b, a);
            }

            // Weapon gauge: colour from the equipped primary; <= 20% flashes toward white at 3 Hz + LOW.
            float g = Mathf.Clamp01(gauge);
            if (_bottomless) g = 1f;
            bool low = g <= LowGaugeFraction;
            SetFill(_weaponFill, g);
            _weaponFill.color = WithAlpha(low
                ? Color.Lerp(gaugeColor, Color.white, 0.5f + 0.5f * Mathf.Sin(time * 2f * Mathf.PI * 3f))
                : gaugeColor, FillAlpha);
            if (_bottomless)
            {
                Color c = new Color(0.624f, 0.965f, 1f);   // #9FF6FF
                _weaponFill.color = _bottomlessDim ? new Color(c.r, c.g, c.b, 0.5f) : WithAlpha(c, FillAlpha);
                float x = Mathf.Repeat(time * 0.7f, 1f) * 1.2f - 0.1f;
                var r = _weaponShimmer.rectTransform;
                r.anchorMin = new Vector2(Mathf.Clamp01(x - 0.06f), 0f);
                r.anchorMax = new Vector2(Mathf.Clamp01(x + 0.06f), 1f);
                r.offsetMin = new Vector2(0f, 2f); r.offsetMax = new Vector2(0f, -2f);
                low = false;
            }
            if (_lowLabel.gameObject.activeSelf != low) _lowLabel.gameObject.SetActive(low);
            if (low)
            {
                // LOW sits just right of the fill's end, or at the left end when the bar is empty.
                float fw = g > 0f ? Mathf.Max(2f * CornerRadius, g * _barWidth) : 0f;
                _lowLabel.rectTransform.offsetMin = new Vector2(fw > 0f ? fw + 8f : 10f, 0f);
            }
        }

        // ---------- helpers ----------

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var r = (RectTransform)go.transform;
            r.SetParent(parent, false);
            return r;
        }

        private static void Anchor(RectTransform r, Vector2 pivot)
        {
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = pivot;
        }

        private static void Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.pivot = new Vector2(0.5f, 0.5f);
            r.offsetMin = Vector2.zero; r.offsetMax = Vector2.zero;
        }

        private static Image NewImage(Transform parent, Sprite sprite, Color color, string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite; img.color = color; img.raycastTarget = false;
            return img;
        }

        private static RectTransform NewBar(string name, Transform parent, Sprite box, out Image bg)
        {
            var r = NewRect(name, parent);
            Anchor(r, new Vector2(0.5f, 0.5f));
            bg = NewImage(r, box, PanelColor, "BG");
            Stretch(bg.rectTransform);
            bg.type = Image.Type.Sliced;
            return r;
        }

        private static Color WithAlpha(Color c, float a) { c.a = a; return c; }

        /// <summary>MV-1517: fill = a left-anchored sliced rounded rect, width = fraction x track width
        /// (min 2 x radius so the ends stay round), hidden at 0. Never a square-cut Image.Type.Filled.</summary>
        private void SetFill(Image img, float fraction)
        {
            fraction = Mathf.Clamp01(fraction);
            bool show = fraction > 0.0001f;
            if (img.enabled != show) img.enabled = show;
            if (!show) return;
            float w = Mathf.Max(2f * CornerRadius, fraction * _barWidth);
            img.rectTransform.sizeDelta = new Vector2(w, 0f);
        }

        private static Image NewFill(RectTransform parent, Sprite box, Color color, string name, Image.OriginHorizontal origin)
        {
            var img = NewImage(parent, box, color, name);
            var r = img.rectTransform;
            r.anchorMin = new Vector2(0f, 0f); r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = Vector2.zero;
            r.sizeDelta = new Vector2(2f * CornerRadius, 0f);
            img.type = Image.Type.Sliced;
            return img;
        }

        private static Text NewLabel(Transform parent, string text, TextAnchor align)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = HudFont.Get();
            t.fontSize = 20;
            t.fontStyle = FontStyle.Bold;
            t.color = BoneWhite;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            t.text = text;
            var r = t.rectTransform;
            Stretch(r);
            r.offsetMin = new Vector2(10f, 0f);
            r.offsetMax = new Vector2(-10f, 0f);
            // Dark outline keeps the label readable over any fill colour.
            var o = go.AddComponent<Outline>();
            o.effectColor = new Color(0f, 0f, 0f, 0.8f);
            o.effectDistance = new Vector2(1.5f, -1.5f);
            return t;
        }

        private static Sprite s_vignette;

        /// <summary>Edges-only red falloff: alpha 0 across the centre, rising toward every edge.</summary>
        private static Sprite VignetteSprite()
        {
            if (s_vignette != null) return s_vignette;
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float nx = (x + 0.5f) / n * 2f - 1f, ny = (y + 0.5f) / n * 2f - 1f;
                float d = Mathf.Max(Mathf.Abs(nx), Mathf.Abs(ny));       // 0 centre, 1 edge
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 1f, d));
                px[y * n + x] = new Color(1f, 1f, 1f, a);
            }
            tex.SetPixels32(px); tex.Apply();
            s_vignette = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            s_vignette.hideFlags = HideFlags.HideAndDontSave;
            return s_vignette;
        }
    }
}
