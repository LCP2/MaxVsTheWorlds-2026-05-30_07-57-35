using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Pickups;
using MaxWorlds.VFX;

namespace MaxWorlds.UI
{
    /// <summary>
    /// MV-1526 (HUD v2): the bottom-centre BOOSTER TRAY - four hexagon slots (Overshield, EMP, Overdrive,
    /// Bottomless) showing what Max HOLDS (<see cref="BoosterState.Held"/>, max 5). A tap on a lit slot calls
    /// <see cref="BoosterState.Use"/>. While any booster runs every slot dims to 0.35 and ignores taps.
    /// All sizes are 1920x1080 reference px. Owned and ticked by <see cref="HudController"/>; plain class.
    /// </summary>
    public sealed class BoosterTray : IDisposable
    {
        // MV-1599: iPhone-sized. 128 ref px = 44 pt on the smallest iPhone (Apple's minimum hit target).
        public const float SlotSize = 128f;
        // MV-1599: the ticket's 270 px pitch put four boosters' left end on Sentinel's caption (ticket rule 3a: reduce Pitch,
        // never so far that names overlap). 252 = NameWidth + 24 px between neighbouring names.
        public const float Pitch = 252f;
        /// <summary>The name label's box (MV-1574: the 32 ref-px names "OVERSHIELD" / "BOTTOMLESS" fit 228).</summary>
        public const float NameWidth = 228f;
        /// <summary>No-overlap clearance the tray keeps from the ability arc.</summary>
        public const float Clearance = 24f;
        public const float BottomEdge = 74f;   // MV-1574: label box grew 20 -> 36 px; the hexes stay where they were (HexTop unchanged)
        public const float LabelHeight = 36f;
        /// <summary>MV-1574: name and count-badge size, 1920x1080 ref px (the MV-472 phone floor is 32).</summary>
        public const float NameFontSize = 32f;
        public const float CountFontSize = 32f;
        /// <summary>Top of the hexagons above the screen bottom (the capsule sits 14 px above this).</summary>
        public const float HexTop = BottomEdge + LabelHeight + SlotSize;
        /// <summary>MV-1599: the hexagons' top above the screen bottom RIGHT NOW (the tray rises above Teleport when four
        /// boosters would otherwise reach it). The Booster Capsule follows this.</summary>
        public static float LiveHexTop = HexTop;
        public const float DimAlpha = 0.35f;
        public const float HexAlpha = 0.3f;          // MV-1528 v3.1: see-through
        public const float OutlineAlpha = 0.65f;
        public const float GlyphAlpha = 0.8f;
        public const float LabelAlpha = 0.75f;
        public const float TapFlashSeconds = 0.3f;
        public const float GhostSeconds = 0.4f;
        public static readonly BoosterKind[] Order =
            { BoosterKind.Overshield, BoosterKind.EmpPulse, BoosterKind.Overdrive, BoosterKind.Bottomless };

        private const float HexWidth = SlotSize * 0.8660254f;   // pointy-top regular hexagon

        private sealed class Slot
        {
            public BoosterKind Kind;
            public RectTransform Root;
            public Image Fill, Outline;
            public Text Glyph;
            public TextMeshProUGUI Count, Name;
            public Image GlyphIcon;
            public Image Badge;
            public Button Button;
            public float Flash;
        }

        private readonly RectTransform _root;
        private readonly Canvas _canvas;
        private readonly RectTransform _tray;
        private readonly Slot[] _slots = new Slot[Order.Length];
        private RectTransform _ghost;
        private Text _ghostText;
        private Image _ghostIcon;
        private Vector2 _ghostFrom, _ghostTo;
        private float _ghostAge = GhostSeconds;

        public RectTransform TrayRect => _tray;
        public bool TrayVisible => _tray.gameObject.activeSelf;
        public int VisibleSlotCount { get { int n = 0; foreach (var s in _slots) if (s.Root.gameObject.activeSelf) n++; return n; } }
        public bool SlotVisible(BoosterKind kind) => _slots[Array.IndexOf(Order, kind)].Root.gameObject.activeSelf;
        public TextMeshProUGUI SlotNameText(BoosterKind kind) => _slots[Array.IndexOf(Order, kind)].Name;
        public Image SlotFill(BoosterKind kind) => _slots[Array.IndexOf(Order, kind)].Fill;
        public Image SlotOutline(BoosterKind kind) => _slots[Array.IndexOf(Order, kind)].Outline;
        public RectTransform SlotRect(BoosterKind kind) => _slots[Array.IndexOf(Order, kind)].Root;
        public bool SlotInteractable(BoosterKind kind) => _slots[Array.IndexOf(Order, kind)].Button.interactable;
        public bool BadgeVisible(BoosterKind kind) => _slots[Array.IndexOf(Order, kind)].Badge.gameObject.activeSelf;
        /// <summary>MV-1554: the slot's drawn glyph (non-null only for kinds that use a sprite).</summary>
        public Image SlotGlyphIcon(BoosterKind kind) => _slots[Array.IndexOf(Order, kind)].GlyphIcon;
        public Text SlotGlyphText(BoosterKind kind) => _slots[Array.IndexOf(Order, kind)].Glyph;
        public TextMeshProUGUI CountText(BoosterKind kind) => _slots[Array.IndexOf(Order, kind)].Count;

        public BoosterTray(RectTransform safeRoot, Canvas canvas)
        {
            _root = safeRoot;
            _canvas = canvas;
            Sprite hex = HudTextures.Polygon(6, -90f, 69, 80);
            Sprite ring = HudTextures.PolygonOutline(6, -90f, 69, 80, 4f);
            Sprite disc = HudTextures.Disc(64);

            _tray = NewRect("Booster Tray", safeRoot);
            _tray.anchorMin = _tray.anchorMax = new Vector2(0.5f, 0f);
            _tray.pivot = new Vector2(0.5f, 0f);
            _tray.sizeDelta = new Vector2(SlotSize, SlotSize + LabelHeight);
            _tray.anchoredPosition = new Vector2(0f, BottomEdge);

            for (int i = 0; i < Order.Length; i++)
            {
                var s = new Slot { Kind = Order[i] };
                s.Root = NewRect("Slot " + Order[i], _tray);
                s.Root.anchorMin = s.Root.anchorMax = new Vector2(0.5f, 0f);
                s.Root.sizeDelta = new Vector2(SlotSize, SlotSize);
                s.Root.anchoredPosition = new Vector2(0f, LabelHeight + SlotSize * 0.5f);

                var hit = s.Root.gameObject.AddComponent<Image>();   // 80 x 80 invisible tap area
                hit.color = new Color(0f, 0f, 0f, 0f);
                s.Button = s.Root.gameObject.AddComponent<Button>();
                s.Button.transition = Selectable.Transition.None;
                BoosterKind kind = Order[i];
                var slot = s;
                s.Button.onClick.AddListener(() => { if (PressBooster(kind)) slot.Flash = TapFlashSeconds; });

                s.Fill = NewImage(s.Root, hex, new Color(0.05f, 0.06f, 0.09f, HexAlpha), "Hex", HexWidth, SlotSize);
                s.Outline = NewImage(s.Root, ring, Color.white, "Outline", HexWidth, SlotSize);
                s.Glyph = NewLabel(s.Root, BoosterState.GlyphOf(kind), 48);
                Stretch(s.Glyph.rectTransform);
                if (BoosterState.UsesSprite(kind))
                {
                    s.GlyphIcon = NewImage(s.Root, HudTextures.Infinity(64), Color.white, "Glyph Icon", 66f, 33f);   // cap-height of the 48 pt letters
                }

                s.Badge = NewImage(s.Root, disc, Color.white, "Count Badge", 48f, 48f);
                s.Badge.rectTransform.anchorMin = s.Badge.rectTransform.anchorMax = new Vector2(1f, 1f);
                s.Badge.rectTransform.anchoredPosition = new Vector2(-14f, -8f);
                s.Count = NewCrisp(s.Badge.rectTransform, "", CountFontSize, 0f);
                s.Count.color = new Color(0.05f, 0.06f, 0.09f);
                Stretch(s.Count.rectTransform);

                s.Name = NewCrisp(s.Root, NameOf(kind), NameFontSize, -4f);   // slightly condensed so BOTTOMLESS fits one pitch
                var nr = s.Name.rectTransform;
                nr.anchorMin = nr.anchorMax = new Vector2(0.5f, 0f);
                nr.pivot = new Vector2(0.5f, 1f);
                nr.sizeDelta = new Vector2(NameWidth, LabelHeight);
                nr.anchoredPosition = new Vector2(0f, -2f);
                _slots[i] = s;
            }

            var g = NewRect("Pickup Ghost", safeRoot);
            g.sizeDelta = new Vector2(SlotSize, SlotSize);
            _ghostText = NewLabel(g, "", 54);
            Stretch(_ghostText.rectTransform);
            _ghostIcon = NewImage(g, HudTextures.Infinity(64), Color.white, "Ghost Icon", 76f, 38f);
            _ghostIcon.gameObject.SetActive(false);
            g.gameObject.SetActive(false);
            _ghost = g;

            BoosterState.PickedUp += OnPickedUp;
            Tick(0f);
        }

        public void Dispose() => BoosterState.PickedUp -= OnPickedUp;

        public static string NameOf(BoosterKind kind)
        {
            switch (kind)
            {
                case BoosterKind.Overshield: return "OVERSHIELD";
                case BoosterKind.EmpPulse: return "EMP";
                case BoosterKind.Overdrive: return "OVERDRIVE";
                default: return "BOTTOMLESS";
            }
        }

        private void OnPickedUp(BoosterKind kind, Vector3 world)
        {
            Tick(0f);   // the slot may not exist yet - lay it out so the ghost has somewhere to fly
            Camera cam = Camera.main;
            if (cam == null || _ghost == null) return;
            Vector3 sp = cam.WorldToScreenPoint(world);
            if (sp.z < 0f) return;
            Camera uiCam = _canvas != null && _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : cam;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_root, sp, uiCam, out _ghostFrom)) return;
            _ghostTo = (Vector2)_root.InverseTransformPoint(SlotRect(kind).position);
            _ghostText.text = BoosterState.GlyphOf(kind);
            _ghostText.color = BoosterState.ColorOf(kind);
            _ghostIcon.gameObject.SetActive(BoosterState.UsesSprite(kind));
            _ghostIcon.color = BoosterState.ColorOf(kind);
            _ghostAge = 0f;
            _ghost.gameObject.SetActive(true);
        }

        public void Tick(float dt)
        {
            bool running = BoosterState.Active.HasValue;
            int visible = 0;
            for (int i = 0; i < _slots.Length; i++) if (BoosterState.Held(_slots[i].Kind) > 0) visible++;
            if (_tray.gameObject.activeSelf != (visible > 0)) _tray.gameObject.SetActive(visible > 0);
            _tray.sizeDelta = new Vector2(Pitch * Mathf.Max(0, visible - 1) + Mathf.Max(SlotSize, NameWidth), SlotSize + LabelHeight);
            // MV-1599: with enough boosters held the tray's left end would reach the Teleport control; raise it above
            // Teleport's top (never narrower than the names, never smaller than 32 px text) when that happens.
            float rootW = _root.rect.width;
            float left = (rootW >= 1200f ? rootW : 1920f) * 0.5f   // a canvas not yet sized (editor, first frame) reports a tiny root: assume the 1920 reference
                        - _tray.sizeDelta.x * 0.5f;
            float bottom = visible > 0 && left < AbilityArcLayout.TeleportRight + Clearance ? AbilityArcLayout.TeleportTop + Clearance + 4f : BottomEdge;   // +4: the name boxes hang 2 px under the tray rect
            _tray.anchoredPosition = new Vector2(0f, bottom);
            LiveHexTop = bottom + LabelHeight + SlotSize;
            int idx = 0;
            for (int i = 0; i < _slots.Length; i++)
            {
                var s = _slots[i];
                int held = BoosterState.Held(s.Kind);
                bool on = held > 0;
                if (s.Root.gameObject.activeSelf != on) s.Root.gameObject.SetActive(on);
                if (!on) continue;
                s.Root.anchoredPosition = new Vector2((idx - (visible - 1) * 0.5f) * Pitch, LabelHeight + SlotSize * 0.5f);
                idx++;
                s.Flash = Mathf.Max(0f, s.Flash - dt);
                float k = running ? DimAlpha : 1f;
                float f = s.Flash > 0f ? 1f : 0f;   // tapped: full opacity for TapFlashSeconds
                Color c = BoosterState.ColorOf(s.Kind);
                s.Outline.color = new Color(c.r, c.g, c.b, Mathf.Lerp(OutlineAlpha * k, 1f, f));
                s.Glyph.color = new Color(c.r, c.g, c.b, Mathf.Lerp(GlyphAlpha * k, 1f, f));
                if (s.GlyphIcon != null) s.GlyphIcon.color = s.Glyph.color;
                s.Name.color = new Color(c.r, c.g, c.b, Mathf.Lerp(LabelAlpha * k, 1f, f));
                s.Fill.color = new Color(0.05f, 0.06f, 0.09f, Mathf.Lerp(HexAlpha * k, 1f, f));
                s.Button.interactable = !running;
                s.Badge.color = new Color(1f, 1f, 1f, k);
                s.Count.text = held.ToString();
            }
            if (_ghostAge < GhostSeconds)
            {
                _ghostAge += dt;
                float t = Mathf.Clamp01(_ghostAge / GhostSeconds);
                _ghost.anchoredPosition = Vector2.Lerp(_ghostFrom, _ghostTo, t * t * (3f - 2f * t));
                if (_ghostAge >= GhostSeconds) _ghost.gameObject.SetActive(false);
            }
        }

        /// <summary>MV-1610: Max plays Booster_Activate and the booster's effect starts at the clip's 0.45 s beat,
        /// not at the press. Movement is not locked. With no rig (or no gesture clip) it is used at once.</summary>
        private static bool PressBooster(BoosterKind kind)
        {
            MaxGestureMachine g = MaxRig.Instance != null ? MaxRig.Instance.Gestures : null;
            if (g != null && BoosterState.CanUse(kind)) return g.BeginBooster(() => BoosterState.Use(kind));
            return BoosterState.Use(kind);
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var r = (RectTransform)go.transform;
            r.SetParent(parent, false);
            return r;
        }

        private static void Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
            r.offsetMin = Vector2.zero; r.offsetMax = Vector2.zero;
        }

        private static Image NewImage(Transform parent, Sprite sprite, Color color, string name, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite; img.color = color; img.raycastTarget = false;
            var r = img.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(w, h);
            return img;
        }

        /// <summary>MV-1574: crisp TMP label (CrispUi font) with a ~70% black outline so the tinted text reads on any floor.</summary>
        private static TextMeshProUGUI NewCrisp(Transform parent, string text, float size, float characterSpacing)
        {
            var t = CrispUi.Text(parent, "Label", text, size, Color.white);
            t.fontStyle = FontStyles.Bold;
            t.characterSpacing = characterSpacing;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.outlineWidth = 0.22f;
            t.outlineColor = new Color32(0, 0, 0, 178);
            return t;
        }

        private static Text NewLabel(Transform parent, string text, int size)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = HudFont.Get();
            t.fontSize = size;
            t.fontStyle = FontStyle.Bold;
            t.color = Color.white;
            t.alignment = TextAnchor.MiddleCenter;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            t.text = text;
            return t;
        }
    }
}
