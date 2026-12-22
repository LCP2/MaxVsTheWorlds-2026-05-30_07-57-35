using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Pickups;
using MaxWorlds.Player;

namespace MaxWorlds.UI
{
    /// <summary>MV-1509: how worried Max's own status HUD is. Drives the pulse, shake and vignette.</summary>
    public enum MaxStatusState { Normal, Low, Critical }

    /// <summary>
    /// MV-1523 (HUD v2): Max's own status as a compact top-centre cluster - a framed HEALTH pill (left),
    /// a framed WEAPON pill (right), a Force Field SHIELD badge between them and, under the badge, the
    /// active-booster capsule. No text on either bar. Replaces the long MV-1509 bars; robots, gates and
    /// bosses keep their own floating bars. Owned and ticked by <see cref="HudController"/>; plain class.
    /// All sizes are 1920x1080 reference px; the cluster is anchored top-centre of the safe-area root.
    /// </summary>
    public sealed class MaxStatusBars
    {
        public const float BarWidth = 260f;
        public const float BarHeight = 48f;                   // MV-1667: 2x (was 24)
        public const float CornerRadius = BarHeight * 0.5f;   // fully rounded ends
        public const float FrameStroke = 3f;
        public const float TrackAlpha = 0.45f;
        public const float FillAlpha = 0.85f;
        public const float GlossAlpha = 0.27f;
        public const float TopEdge = 48f;                     // MV-1667: badge + secondary icon top (was 22) - clears the 2x captions by 10 px
        public const float BarTop = 40f;                      // MV-1667: bar top edge; the 2x caption band sits above it (was 22, bars share TopEdge)
        public const float BarCentreOffset = 60f;             // bar inner edges sit at centre -/+ 60
        public const float BadgeWidth = 80f, BadgeHeight = 84f;
        public const float CapsuleWidth = 100f, CapsuleHeight = 26f, CapsuleGap = 8f, CapsuleAboveTray = 14f;
        public const float DamageChipSeconds = 0.4f;
        public const float LowGaugeFraction = 0.20f;
        public const float BadgeBlinkBelow = 0.25f;
        public const float GrowSeconds = 0.3f;                // MV-1537: a frame grows to a new length over this

        private static readonly Color Silver = new Color(0.843f, 0.855f, 0.882f);          // #D7DAE1
        private static readonly Color Rim = new Color(0.235f, 0.243f, 0.275f, 0.86f);      // #3C3E46
        private static readonly Color HealthRed = new Color(0.863f, 0.196f, 0.176f);       // #DC322D
        private static readonly Color ShieldCyan = new Color(0.314f, 0.863f, 1f);          // #50DCFF
        private static readonly Color PanelColor = new Color(0.05f, 0.06f, 0.09f, TrackAlpha);
        private static readonly Color VignetteRed = new Color(0.85f, 0.08f, 0.06f, 1f);

        private readonly RectTransform _root;
        private RectTransform _healthRoot, _weaponRoot, _badgeRoot, _capsuleRoot;
        private Image _healthTrack, _weaponTrack;
        private Image _healthFill, _healthChip, _healthPlating, _weaponFill;
        private Image _weaponShimmer;
        private bool _bottomless, _bottomlessDim;
        private Image _badgeRim, _badgeFill, _badgeFrame;
        private Text _badgeNumber, _capsuleLabel;
        private Image _capsuleFill, _capsuleOutline;
        private Image _vignette;

        private bool _ffActive;
        private float _ffFraction;
        private float _platingFraction;
        private float _chipFraction = 1f, _chipStart = 1f, _chipTarget = 1f, _chipT = DamageChipSeconds;
        private float _lastFraction = 1f;
        // MV-1537: frame lengths as a share of W - target set by SetBarRatios, drawn grows toward it.
        private float _healthRatioTarget = 1f, _weaponRatioTarget = 1f, _healthRatio = 1f, _weaponRatio = 1f;
        private RectTransform _healthGhost, _weaponGhost;
        // MV-1628: HEALTH / CAPACITY captions above the bars; strings rebuilt only when an integer changes.
        public const int BarCaptionSize = 32;                 // MV-1667: 2x (was 16)
        private Text _healthCaption, _weaponCaption;
        private int _capHealthCur = int.MinValue, _capHealthMax = int.MinValue;
        private int _capWeaponCur = int.MinValue, _capWeaponMax = int.MinValue;
        public Text HealthCaption => _healthCaption;
        public Text WeaponCaption => _weaponCaption;

        /// <summary>The state the view is drawing from - what the blink/vignette key off.</summary>
        public MaxStatusState State { get; private set; } = MaxStatusState.Normal;
        public bool VignetteEnabled => _vignette != null && _vignette.enabled;
        public RectTransform HealthRect => _healthRoot;
        public Image HealthTrack => _healthTrack;
        public Image WeaponTrack => _weaponTrack;
        public Image HealthFill => _healthFill;
        public Image WeaponFill => _weaponFill;
        public RectTransform WeaponRect => _weaponRoot;
        public RectTransform BadgeRect => _badgeRoot;
        public RectTransform CapsuleRect => _capsuleRoot;
        public Image BadgeFill => _badgeFill;
        public Text BadgeNumber => _badgeNumber;
        public RectTransform BoosterRect => _capsuleRoot;
        public bool BoosterVisible => _capsuleRoot != null && _capsuleRoot.gameObject.activeSelf;
        public float DamageChipFraction => _chipFraction;

        // ---------- MV-1575: secondary-weapon countdown icon ----------

        public const float SecondaryIconSize = 56f;           // MV-1615: was 88 (MV-1598) - shrunk in proportion with the text
        public const float SecondaryIconGap = 68f;            // icon CENTRE sits this far right of the weapon bar's right end
        public const float SecondaryRingStroke = 10f;
        public const int SecondaryCountSize = 28;             // MV-1615: was 44; bold, dark outline, right of the ring
        public const int SecondaryCaptionSize = 20;          // MV-1600 raised it to 32; MV-1615 keeps it at 20
        public const float SecondaryCaptionGap = 8f;          // count right edge -> AMMO caption, same line
        public const float SecondaryCountGap = 12f;           // ring right edge -> count left edge
        public const float SecondaryFlashSeconds = 0.15f;

        /// <summary>What the secondary icon draws; <see cref="Owned"/> false hides it. <see cref="Ammo"/> &lt; 0 = no count.</summary>
        public struct SecondaryState
        {
            public bool Owned;
            public float Fraction;
            public Color Color;
            public string Glyph;
            public int Ammo;
        }

        private RectTransform _secRoot;
        private Image _secDisc, _secRing, _secFlash;
        private Text _secGlyph, _secAmmo, _secCaption;
        private SecondaryState _sec;
        private float _secPrevFraction, _secFlashT = SecondaryFlashSeconds;

        public RectTransform SecondaryRect => _secRoot;
        public bool SecondaryVisible => _secRoot != null && _secRoot.gameObject.activeSelf;
        public float SecondaryRingFill => _secRing != null ? _secRing.fillAmount : 0f;
        public Text SecondaryAmmoText => _secAmmo;
        public Text SecondaryCaptionText => _secCaption;
        /// <summary>Right edge of the weapon bar as currently drawn, in the safe root's top-centre ref px.</summary>
        public float WeaponRightEdge => BarCentreOffset + WeaponLen;

        public void SetSecondary(SecondaryState s) { _sec = s; }

        private void BuildSecondaryIcon(RectTransform safeRoot)
        {
            _secRoot = NewRect("Secondary Icon", safeRoot);
            // Ring centre sits 64 ref px below the top edge (ring top 20 px down), clear of the screen edge.
            TopCentre(_secRoot, 0f, -(TopEdge + SecondaryIconSize * 0.5f), SecondaryIconSize, SecondaryIconSize);
            _secDisc = NewImage(_secRoot, HudTextures.Disc(128), new Color(0.05f, 0.06f, 0.09f, 0.6f), "Disc");
            Stretch(_secDisc.rectTransform);
            var outline = NewImage(_secRoot, HudTextures.Ring(128, 2f), new Color(0.6f, 0.6f, 0.62f, 0.6f), "Outline");
            Stretch(outline.rectTransform);
            _secRing = NewImage(_secRoot, HudTextures.Ring(128, SecondaryRingStroke * 128f / SecondaryIconSize), Color.white, "Countdown Ring");
            Stretch(_secRing.rectTransform);
            _secRing.type = Image.Type.Filled;
            _secRing.fillMethod = Image.FillMethod.Radial360;
            _secRing.fillOrigin = (int)Image.Origin360.Top;
            _secRing.fillClockwise = true;
            _secRing.fillAmount = 0f;
            _secFlash = NewImage(_secRoot, HudTextures.Disc(128), new Color(1f, 1f, 1f, 0f), "Fire Flash");
            Stretch(_secFlash.rectTransform);
            _secGlyph = NewLabel(_secRoot, "", TextAnchor.MiddleCenter, 26);
            // MV-1598: count right of the ring, vertically centred on it; "AMMO" caption under the count.
            _secAmmo = NewLabel(_secRoot, "", TextAnchor.MiddleLeft, SecondaryCountSize);
            var ar = _secAmmo.rectTransform;
            ar.anchorMin = ar.anchorMax = new Vector2(1f, 0.5f);
            ar.pivot = new Vector2(0f, 0.5f);
            ar.sizeDelta = new Vector2(120f, 36f);
            ar.anchoredPosition = new Vector2(SecondaryCountGap, 0f);
            _secCaption = NewLabel(_secRoot, "AMMO", TextAnchor.MiddleLeft, SecondaryCaptionSize);
            var cr = _secCaption.rectTransform;
            cr.anchorMin = cr.anchorMax = new Vector2(1f, 0.5f);
            cr.pivot = new Vector2(0f, 0.5f);
            cr.sizeDelta = new Vector2(80f, 28f);
            cr.anchoredPosition = new Vector2(SecondaryCountGap, -1f);   // MV-1615: re-placed after the count each tick
            _secRoot.gameObject.SetActive(false);
        }

        private void TickSecondary(float dt)
        {
            bool on = _sec.Owned;
            if (_secRoot.gameObject.activeSelf != on) _secRoot.gameObject.SetActive(on);
            if (!on) { _secPrevFraction = 0f; return; }

            _secRoot.anchoredPosition = new Vector2(WeaponRightEdge + SecondaryIconGap, _secRoot.anchoredPosition.y);

            float f = Mathf.Clamp01(_sec.Fraction);
            if (_secPrevFraction - f > 0.5f) _secFlashT = 0f;   // the ring snapped empty: a shot just left
            _secPrevFraction = f;
            _secFlashT = Mathf.Min(SecondaryFlashSeconds, _secFlashT + dt);

            _secRing.fillAmount = f;
            // MV-1629: at zero ammo the disc and glyph dim to ~40%; full again as soon as Ammo > 0.
            float dim = _sec.Ammo == 0 ? 0.4f : 1f;
            _secDisc.color = new Color(0.05f, 0.06f, 0.09f, 0.6f * dim);
            _secRing.color = _sec.Color;
            _secGlyph.text = _sec.Glyph ?? "";
            var gc = _sec.Color; gc.a *= dim;
            _secGlyph.color = gc;
            float flash = _secFlashT < SecondaryFlashSeconds ? 1f - _secFlashT / SecondaryFlashSeconds : 0f;
            _secFlash.color = new Color(1f, 1f, 1f, 0.6f * flash);
            bool ammo = _sec.Ammo >= 0;
            if (_secAmmo.enabled != ammo) _secAmmo.enabled = ammo;
            if (_secCaption.enabled != ammo) _secCaption.enabled = ammo;
            _secAmmo.text = ammo ? AmmoText(_sec.Ammo, PickupWallet.RocketCapacity) : "";
            _secAmmo.color = _sec.Color;
            _secCaption.color = _sec.Color;
            // MV-1615: "45 AMMO" on ONE line - the caption follows the count's measured width.
            _secCaption.rectTransform.anchoredPosition = new Vector2(
                SecondaryCountGap + _secAmmo.preferredWidth + SecondaryCaptionGap, -1f);
        }

        /// <summary>MV-1598: the ammo readout text - "EMPTY" at 0, "n" when uncapped, else "n/cap".</summary>
        public static string AmmoText(int ammo, int cap) =>
            ammo <= 0 ? "EMPTY" : cap == int.MaxValue ? ammo.ToString() : ammo + "/" + cap;

        /// <summary>Pure: Normal above <see cref="HealthBarColor.Hurt"/>, Low from there down, Critical
        /// from <see cref="HealthBarColor.Critical"/> down.</summary>
        public static MaxStatusState StateFor(float fraction)
        {
            if (fraction <= HealthBarColor.Critical) return MaxStatusState.Critical;
            if (fraction <= HealthBarColor.Hurt) return MaxStatusState.Low;
            return MaxStatusState.Normal;
        }

        public MaxStatusBars(RectTransform safeRoot, RectTransform fullRoot)
        {
            _root = safeRoot;
            Sprite pill = HudTextures.RoundedBox(24, 0.5f);
            Sprite pillFrame = HudTextures.RoundedBoxOutline(24, 0.5f, FrameStroke);

            // Screen-edge vignette - on the full-screen root, never a raycast target.
            var vg = NewRect("Critical Vignette", fullRoot);
            Stretch(vg);
            _vignette = vg.gameObject.AddComponent<Image>();
            _vignette.sprite = VignetteSprite();
            _vignette.color = new Color(VignetteRed.r, VignetteRed.g, VignetteRed.b, 0f);
            _vignette.raycastTarget = false;
            _vignette.enabled = false;

            // MV-1577: layout-only full-width extents (the faint outlines are gone).
            _healthGhost = NewGhost("Health Capacity Outline", safeRoot, pillFrame, -(BarCentreOffset + BarWidth));
            _weaponGhost = NewGhost("Weapon Capacity Outline", safeRoot, pillFrame, BarCentreOffset);

            // HEALTH - rim, track, chip, fill (+gloss), plating, silver frame on top.
            _healthRoot = NewBar("Health Bar", safeRoot, pill, -(BarCentreOffset + BarWidth), out _healthTrack);
            _healthChip = NewFill(_healthRoot, pill, Color.white, "Damage Chip");
            _healthFill = NewFill(_healthRoot, pill, HealthRed, "Health Fill");
            _healthPlating = NewFill(_healthRoot, pill, Color.clear, "Health Plating");
            _healthPlating.enabled = false;
            NewFrame(_healthRoot, pillFrame);

            // WEAPON - fills from the LEFT like health; the fill's right edge moves left as it drains.
            _weaponRoot = NewBar("Weapon Bar", safeRoot, pill, BarCentreOffset, out _weaponTrack);
            _weaponFill = NewFill(_weaponRoot, pill, Color.cyan, "Weapon Fill");
            // MV-1513 BOTTOMLESS: shimmer band sweeping along the locked-full gauge.
            _weaponShimmer = NewImage(_weaponRoot, pill, new Color(1f, 1f, 1f, 0.7f), "Bottomless Shimmer");
            _weaponShimmer.type = Image.Type.Sliced;
            _weaponShimmer.enabled = false;
            NewFrame(_weaponRoot, pillFrame);

            // SHIELD BADGE - Force Field remaining, between the bars.
            _badgeRoot = NewRect("Shield Badge", safeRoot);
            TopCentre(_badgeRoot, 0f, -(TopEdge + BadgeHeight * 0.5f), BadgeWidth, BadgeHeight);
            _badgeRim = NewImage(_badgeRoot, ShieldSprite(false), Rim, "Rim");
            Stretch(_badgeRim.rectTransform);
            _badgeFill = NewImage(_badgeRoot, ShieldSprite(false), ShieldCyan, "Shield Fill");
            Stretch(_badgeFill.rectTransform);
            _badgeFill.type = Image.Type.Filled;
            _badgeFill.fillMethod = Image.FillMethod.Vertical;
            _badgeFill.fillOrigin = (int)Image.OriginVertical.Bottom;
            _badgeFill.fillAmount = 0f;
            _badgeFrame = NewImage(_badgeRoot, ShieldSprite(true), Silver, "Frame");
            Stretch(_badgeFrame.rectTransform);
            _badgeNumber = NewLabel(_badgeRoot, "", TextAnchor.MiddleCenter, 34);
            Stretch(_badgeNumber.rectTransform);

            // ACTIVE-BOOSTER CAPSULE - 8 px under the badge; kind name + m:ss hang below the pill.
            _capsuleRoot = NewRect("Booster Capsule", safeRoot);
            // MV-1528: sits centred directly above the booster tray - bottom edge 14 px above the hexagons' top.
            _capsuleRoot.anchorMin = _capsuleRoot.anchorMax = new Vector2(0.5f, 0f);
            _capsuleRoot.pivot = new Vector2(0.5f, 0f);
            _capsuleRoot.sizeDelta = new Vector2(CapsuleWidth, CapsuleHeight);
            _capsuleRoot.anchoredPosition = new Vector2(0f, BoosterTray.HexTop + CapsuleAboveTray);
            var capTrack = NewImage(_capsuleRoot, pill, PanelColor, "Track");
            Stretch(capTrack.rectTransform);
            capTrack.type = Image.Type.Sliced;
            _capsuleFill = NewFill(_capsuleRoot, pill, Color.white, "Capsule Fill");
            _capsuleOutline = NewImage(_capsuleRoot, pillFrame, Color.white, "Capsule Outline");
            Stretch(_capsuleOutline.rectTransform);
            _capsuleOutline.type = Image.Type.Sliced;
            _capsuleLabel = NewLabel(_capsuleRoot, "", TextAnchor.LowerCenter, 16);
            var lr = _capsuleLabel.rectTransform;
            lr.anchorMin = new Vector2(0.5f, 1f); lr.anchorMax = new Vector2(0.5f, 1f);
            lr.pivot = new Vector2(0.5f, 0f);
            lr.sizeDelta = new Vector2(220f, 22f);
            lr.anchoredPosition = new Vector2(0f, 2f);   // name + m:ss ride ABOVE the pill (the tray is below)
            _capsuleRoot.gameObject.SetActive(false);

            _healthCaption = BuildBarCaption("Health Caption", safeRoot, "HEALTH", true);
            _weaponCaption = BuildBarCaption("Capacity Caption", safeRoot, "CAPACITY", false);

            BuildSecondaryIcon(safeRoot);
            ApplyLayout();
        }

        /// <summary>MV-1628: caption sitting just above a bar, left-aligned to the bar's left edge.</summary>
        private static Text BuildBarCaption(string name, RectTransform safeRoot, string text, bool rightAligned)
        {
            var t = NewLabel(NewRect(name, safeRoot), text, rightAligned ? TextAnchor.LowerRight : TextAnchor.LowerLeft, BarCaptionSize);
            var holder = (RectTransform)t.transform.parent;
            holder.anchorMin = holder.anchorMax = new Vector2(0.5f, 1f);
            // MV-1667: at 2x the captions are wider than a short (low-level) bar, so HEALTH hangs LEFT from the
            // badge side of its bar (right edge at centre-60) and CAPACITY hangs RIGHT from centre+60 - they can never meet.
            holder.pivot = new Vector2(rightAligned ? 1f : 0f, 0f);
            holder.sizeDelta = new Vector2(220f, BarCaptionSize + 4f);
            holder.anchoredPosition = new Vector2(rightAligned ? -BarCentreOffset : BarCentreOffset, -(BarTop - 2f));
            t.fontStyle = FontStyle.BoldAndItalic;
            return t;
        }

        /// <summary>MV-1628: "HEALTH 500 / 500" - rebuilt only when either integer changes.</summary>
        public static string CaptionText(string label, int current, int max) => label + "  " + current + " / " + max;

        private void TickCaptions(PlayerHealth health, float gauge)
        {
            if (health != null)
            {
                int cur = Mathf.RoundToInt(health.Current), max = Mathf.RoundToInt(health.Max);
                if (cur != _capHealthCur || max != _capHealthMax)
                {
                    _capHealthCur = cur; _capHealthMax = max;
                    _healthCaption.text = CaptionText("HEALTH", cur, max);
                }
            }
            var kind = MaxWorlds.Weapons.WeaponSystemState.ActivePrimary;
            float cap = HudBarScale.WeaponCapacity(kind, Mathf.Max(0, HudBarScale.CapacityLevel(kind)));
            int wMax = Mathf.RoundToInt(cap), wCur = Mathf.RoundToInt(cap * Mathf.Clamp01(gauge));
            if (wCur != _capWeaponCur || wMax != _capWeaponMax)
            {
                _capWeaponCur = wCur; _capWeaponMax = wMax;
                _weaponCaption.text = CaptionText("CAPACITY", wCur, wMax);
            }
            // The health bar's RIGHT end stays at the badge, so its left edge (and caption) moves with its length.
            float left = -(BarCentreOffset + HealthLen);
            _healthRoot.anchoredPosition = new Vector2(left, _healthRoot.anchoredPosition.y);
        }

        // ---------- layout ----------

        /// <summary>The cluster is a fixed ref-px size anchored top-centre, so nothing depends on the
        /// canvas width any more; kept as the hook tests call after resizing a canvas.</summary>
        public void ApplyLayout(bool force = false) { }

        // ---------- booster / plating / badge API ----------

        /// <summary>MV-1513: BOTTOMLESS look on the weapon gauge - locked full, cyan-white, shimmer.
        /// <paramref name="dim"/> is the flicker half in the last 5 s.</summary>
        public void SetWeaponBottomless(bool active, bool dim)
        {
            _bottomless = active;
            _bottomlessDim = dim;
            if (_weaponShimmer != null) _weaponShimmer.enabled = active && !dim;
        }

        /// <summary>MV-1537: the frame lengths wanted, each a share of W (1 = the full HUD v2 width).
        /// A longer frame grows over <see cref="GrowSeconds"/>; a shorter one snaps (a world reset).</summary>
        public void SetBarRatios(float healthRatio, float weaponRatio)
        {
            _healthRatioTarget = Mathf.Clamp01(healthRatio);
            _weaponRatioTarget = Mathf.Clamp01(weaponRatio);
        }

        /// <summary>The frame lengths currently drawn, as shares of W.</summary>
        public float HealthRatio => _healthRatio;
        public float WeaponRatio => _weaponRatio;
        public RectTransform HealthOutline => _healthGhost;
        public RectTransform WeaponOutline => _weaponGhost;

        private static float Grow(float cur, float target, float dt) =>
            target <= cur ? target : Mathf.Min(target, cur + dt / GrowSeconds);

        private float HealthLen => HudBarScale.FrameLength(_healthRatio);
        private float WeaponLen => HudBarScale.FrameLength(_weaponRatio);

        /// <summary>Overlays a coloured plating on the health bar's fill, 0 = none.</summary>
        public void SetHealthPlating(float fraction, Color color)
        {
            _platingFraction = Mathf.Clamp01(fraction);
            SetFill(_healthPlating, _platingFraction, HealthLen);
            _healthPlating.color = WithAlpha(color, FillAlpha);
        }

        /// <summary>Force Field state for the badge: drawn on the next <see cref="Tick"/>.</summary>
        public void SetForceFieldBadge(bool active, float fraction)
        {
            _ffActive = active;
            _ffFraction = Mathf.Clamp01(fraction);
        }

        // ---------- per-frame ----------

        /// <summary>Brightness multiplier of a blink: 1 at the peak, <paramref name="min"/> at the trough.</summary>
        private static float Blink(float time, float hz, float min) =>
            Mathf.Lerp(min, 1f, 0.5f + 0.5f * Mathf.Sin(time * 2f * Mathf.PI * hz));

        private static Color Scale(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);

        public void Tick(float dt, float time, PlayerHealth health, float gauge, Color gaugeColor)
        {
            float f = health != null ? Mathf.Clamp01(health.Normalized) : 1f;
            State = StateFor(f);

            // MV-1537: frames grow toward their target lengths; the fills are measured against them.
            _healthRatio = Grow(_healthRatio, _healthRatioTarget, dt);
            _weaponRatio = Grow(_weaponRatio, _weaponRatioTarget, dt);
            _healthRoot.sizeDelta = new Vector2(HealthLen, BarHeight);
            _weaponRoot.sizeDelta = new Vector2(WeaponLen, BarHeight);

            // Health fill: red; HealthBarColor thresholds only drive the state / blink below.
            SetFill(_healthFill, f, HealthLen);
            _healthFill.color = WithAlpha(HealthRed, FillAlpha);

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
            SetFill(_healthChip, Mathf.Max(f, _chipFraction), HealthLen);
            SetFill(_healthPlating, _platingFraction, HealthLen);

            // MV-1518: no size pulse / shake. The fill blinks its brightness:
            // Low 1.2 Hz between 100% and 55%; Critical 2.5 Hz between 100% and 40%.
            if (State != MaxStatusState.Normal)
            {
                bool c2 = State == MaxStatusState.Critical;
                _healthFill.color = Scale(_healthFill.color, Blink(time, c2 ? 2.5f : 1.2f, c2 ? 0.40f : 0.55f));
            }

            // Vignette: enabled only while Critical; alpha 0 -> 0.35 -> 0 sine at 1.5 Hz.
            // MV-1543: LAST STAND plays the same warning at full strength (steady 0.6 alpha) for its window.
            bool lastStand = health != null && health.LastStandActive;
            bool crit = State == MaxStatusState.Critical;
            _vignette.enabled = crit || lastStand;
            if (lastStand)
            {
                _vignette.color = new Color(VignetteRed.r, VignetteRed.g, VignetteRed.b, 0.6f);
            }
            else if (crit)
            {
                float a = 0.35f * (0.5f - 0.5f * Mathf.Cos(time * 2f * Mathf.PI * 1.5f));
                _vignette.color = new Color(VignetteRed.r, VignetteRed.g, VignetteRed.b, a);
            }

            // Weapon gauge: colour from the equipped primary; <= 20% blinks the fill like health Low.
            float g = Mathf.Clamp01(gauge);
            if (_bottomless) g = 1f;
            bool low = g <= LowGaugeFraction && !_bottomless;
            SetFill(_weaponFill, g, WeaponLen);
            _weaponFill.color = WithAlpha(gaugeColor, FillAlpha);
            if (low) _weaponFill.color = Scale(_weaponFill.color, Blink(time, 1.2f, 0.55f));
            if (_bottomless)
            {
                Color c = new Color(0.624f, 0.965f, 1f);   // #9FF6FF
                _weaponFill.color = _bottomlessDim ? new Color(c.r, c.g, c.b, 0.5f) : WithAlpha(c, FillAlpha);
                float x = Mathf.Repeat(time * 0.7f, 1f) * 1.2f - 0.1f;
                var r = _weaponShimmer.rectTransform;
                r.anchorMin = new Vector2(Mathf.Clamp01(x - 0.06f), 0f);
                r.anchorMax = new Vector2(Mathf.Clamp01(x + 0.06f), 1f);
                r.offsetMin = new Vector2(0f, 2f); r.offsetMax = new Vector2(0f, -2f);
            }

            TickCaptions(health, _bottomless ? 1f : gauge);
            TickBadge(time);
            TickCapsule(time);
            TickSecondary(dt);
        }

        private void TickBadge(float time)
        {
            float ra = _ffActive ? Rim.a : 0.35f * Rim.a;
            _badgeRim.color = WithAlpha(Rim, ra);
            _badgeFrame.color = WithAlpha(Silver, _ffActive ? 1f : 0.35f);
            _badgeFill.enabled = _ffActive;
            if (!_ffActive) { _badgeFill.fillAmount = 0f; _badgeNumber.text = ""; return; }
            _badgeFill.fillAmount = _ffFraction;
            float k = _ffFraction < BadgeBlinkBelow ? Blink(time, 2.5f, 0.45f) : 1f;
            _badgeFill.color = Scale(ShieldCyan, k);
            _badgeNumber.text = Mathf.CeilToInt(_ffFraction * 100f - 0.001f).ToString();
        }

        private static string NameOf(BoosterKind kind)
        {
            switch (kind)
            {
                case BoosterKind.EmpPulse: return "EMP PULSE";
                case BoosterKind.Overdrive: return "OVERDRIVE";
                case BoosterKind.Bottomless: return "BOTTOMLESS";
                default: return "OVERSHIELD";
            }
        }

        /// <summary>Capsule is driven straight from <see cref="BoosterState"/>: shown only while a booster
        /// is active, fill drains right-to-left, flashes at 4 Hz in the last 5 s.</summary>
        private void TickCapsule(float time)
        {
            bool on = BoosterState.Active.HasValue;
            if (_capsuleRoot.gameObject.activeSelf != on) _capsuleRoot.gameObject.SetActive(on);
            if (!on) return;
            _capsuleRoot.anchoredPosition = new Vector2(0f, BoosterTray.HexTop + CapsuleAboveTray);
            BoosterKind kind = BoosterState.Active.Value;
            Color c = BoosterState.ColorOf(kind);
            bool dim = BoosterState.Remaining <= BoosterState.WarningSeconds
                       && Mathf.FloorToInt(time * 8f) % 2 == 1;
            float a = dim ? 0.25f : 1f;
            SetFill(_capsuleFill, BoosterState.Fraction, CapsuleWidth, 2f * CornerRadius);
            _capsuleFill.color = WithAlpha(c, a * FillAlpha);
            _capsuleOutline.color = WithAlpha(c, a);
            _capsuleLabel.color = WithAlpha(c, a);
            int secs = Mathf.CeilToInt(Mathf.Max(0f, BoosterState.Remaining));
            _capsuleLabel.text = NameOf(kind) + " " + (secs / 60) + ":" + (secs % 60).ToString("00");
        }

        // ---------- helpers ----------

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var r = (RectTransform)go.transform;
            r.SetParent(parent, false);
            return r;
        }

        private static void TopCentre(RectTransform r, float x, float y, float w, float h)
        {
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
            r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(w, h);
            r.anchoredPosition = new Vector2(x, y);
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

        private static RectTransform NewGhost(string name, Transform parent, Sprite frame, float leftEdge)
        {
            var r = NewRect(name, parent);
            TopCentre(r, leftEdge, -(BarTop + BarHeight * 0.5f), BarWidth, BarHeight);
            r.pivot = new Vector2(0f, 0.5f);
            // MV-1577: no outline Image any more - the rect is only the bar's full-width layout extent.
            return r;
        }

        /// <summary>A bar whose LEFT edge sits at <paramref name="leftEdge"/> (MV-1537: it grows rightwards).</summary>
        private static RectTransform NewBar(string name, Transform parent, Sprite pill, float leftEdge, out Image track)
        {
            var r = NewRect(name, parent);
            TopCentre(r, leftEdge, -(BarTop + BarHeight * 0.5f), BarWidth, BarHeight);
            r.pivot = new Vector2(0f, 0.5f);
            var rim = NewImage(r, pill, Rim, "Rim");
            Stretch(rim.rectTransform);
            rim.type = Image.Type.Sliced;
            // MV-1676: the bar's own rounded shape masks everything under it, so a fill is a plain rect of
            // exactly fraction x length and the pill's end caps clip it - a short fill is never cap-wide.
            var clip = r.gameObject.AddComponent<Image>();
            clip.sprite = pill; clip.type = Image.Type.Sliced; clip.color = Color.white; clip.raycastTarget = false;
            r.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            track = NewImage(r, pill, PanelColor, "BG");
            Stretch(track.rectTransform);
            track.type = Image.Type.Sliced;
            return r;
        }

        private static void NewFrame(RectTransform parent, Sprite frame)
        {
            var img = NewImage(parent, frame, Silver, "Frame");
            Stretch(img.rectTransform);
            img.type = Image.Type.Sliced;
        }

        private static Color WithAlpha(Color c, float a) { c.a = a; return c; }

        /// <summary>MV-1517: fill = a left-anchored sliced rounded rect, width = fraction x track width
        /// (min 2 x radius so the ends stay round), hidden at 0. The gloss child follows it.</summary>
        private static void SetFill(Image img, float fraction, float trackWidth, float minWidth = 0f)
        {
            fraction = Mathf.Clamp01(fraction);
            bool show = fraction > 0.0001f;
            if (img.enabled != show) img.enabled = show;
            var gloss = img.transform.Find("Gloss");
            if (gloss != null && gloss.gameObject.activeSelf != show) gloss.gameObject.SetActive(show);
            if (!show) return;
            float w = Mathf.Max(minWidth, fraction * trackWidth);   // MV-1676: bars pass 0 - exact fraction, clipped by the bar mask
            img.rectTransform.sizeDelta = new Vector2(w, 0f);
        }

        private static Image NewFill(RectTransform parent, Sprite pill, Color color, string name)
        {
            bool barFill = parent.GetComponent<Mask>() != null;   // MV-1676: bar fills are plain rects under the bar's mask
            var img = NewImage(parent, barFill ? null : pill, color, name);
            var r = img.rectTransform;
            r.anchorMin = new Vector2(0f, 0f); r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = Vector2.zero;
            r.sizeDelta = new Vector2(2f * CornerRadius, 0f);
            if (!barFill) img.type = Image.Type.Sliced;
            if (name == "Health Fill" || name == "Weapon Fill")
            {
                // Glossy highlight over the upper half of the fill.
                var gloss = NewImage(r, null, new Color(1f, 1f, 1f, GlossAlpha), "Gloss");
                var gr = gloss.rectTransform;
                gr.anchorMin = new Vector2(0f, 0.5f); gr.anchorMax = Vector2.one;
                gr.offsetMin = Vector2.zero;
                gr.offsetMax = new Vector2(0f, -2f);
            }
            return img;
        }

        private static Text NewLabel(Transform parent, string text, TextAnchor align, int size)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = HudFont.Get();
            t.fontSize = size;
            t.fontStyle = FontStyle.Bold;
            t.color = Color.white;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            t.text = text;
            Stretch(t.rectTransform);
            // Dark outline keeps the text readable over any fill colour.
            var o = go.AddComponent<Outline>();
            o.effectColor = new Color(0f, 0f, 0f, 0.9f);
            o.effectDistance = new Vector2(1.5f, -1.5f);
            return t;
        }

        // ---------- shield badge sprites ----------

        private static Sprite s_shield, s_shieldFrame;

        private static bool InsideShield(float x, float y, int w, int h)
        {
            if (y < 0f || y >= h) return false;
            float t = (h - 1 - y) / h;                       // 0 at the top, 1 at the point
            float tx = Mathf.Abs(x - (w - 1) * 0.5f) / (w * 0.5f);
            float limit = 1f;
            if (t < 0.08f) limit = 0.82f + 0.18f * (t / 0.08f);   // softened top corners
            else if (t > 0.5f) limit = 1f - Mathf.Pow((t - 0.5f) / 0.5f, 1.7f);
            return tx <= limit;
        }

        /// <summary>80 x 84 ref-px shield (drawn at 2x): a solid mask, or just its 3 px frame.</summary>
        private static Sprite ShieldSprite(bool frameOnly)
        {
            var cached = frameOnly ? s_shieldFrame : s_shield;
            if (cached != null) return cached;
            const int w = 160, h = 168, stroke = 6;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool inside = InsideShield(x, y, w, h);
                bool keep = inside;
                if (inside && frameOnly)
                {
                    keep = false;
                    for (int i = 0; i < 16 && !keep; i++)
                    {
                        float ang = i * Mathf.PI / 8f;
                        if (!InsideShield(x + Mathf.Cos(ang) * stroke, y + Mathf.Sin(ang) * stroke, w, h)) keep = true;
                    }
                }
                px[y * w + x] = new Color32(255, 255, 255, (byte)(keep ? 255 : 0));
            }
            tex.SetPixels32(px); tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 200f);
            sp.hideFlags = HideFlags.HideAndDontSave;
            if (frameOnly) s_shieldFrame = sp; else s_shield = sp;
            return sp;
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
