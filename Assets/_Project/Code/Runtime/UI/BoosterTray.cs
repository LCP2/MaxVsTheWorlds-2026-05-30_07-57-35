using System;
using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Pickups;

namespace MaxWorlds.UI
{
    /// <summary>
    /// MV-1526 (HUD v2): the bottom-centre BOOSTER TRAY - four hexagon slots (Overshield, EMP, Overdrive,
    /// Bottomless) showing what Max HOLDS (<see cref="BoosterState.Held"/>, max 3). A tap on a lit slot calls
    /// <see cref="BoosterState.Use"/>. While any booster runs every slot dims to 0.35 and ignores taps.
    /// All sizes are 1920x1080 reference px. Owned and ticked by <see cref="HudController"/>; plain class.
    /// </summary>
    public sealed class BoosterTray : IDisposable
    {
        public const float SlotSize = 80f;
        public const float Pitch = 98f;
        public const float BottomEdge = 64f;
        public const float DimAlpha = 0.35f;
        public const float HexAlpha = 0.75f;
        public const float GhostSeconds = 0.4f;
        public static readonly BoosterKind[] Order =
            { BoosterKind.Overshield, BoosterKind.EmpPulse, BoosterKind.Overdrive, BoosterKind.Bottomless };

        private const float HexWidth = SlotSize * 0.8660254f;   // pointy-top regular hexagon, circumradius 40

        private sealed class Slot
        {
            public BoosterKind Kind;
            public RectTransform Root;
            public Image Fill, Outline;
            public Text Glyph, Count;
            public Image Badge;
            public Button Button;
        }

        private readonly RectTransform _root;
        private readonly Canvas _canvas;
        private readonly RectTransform _tray;
        private readonly Slot[] _slots = new Slot[Order.Length];
        private readonly Text _hint;
        private RectTransform _ghost;
        private Text _ghostText;
        private Vector2 _ghostFrom, _ghostTo;
        private float _ghostAge = GhostSeconds;

        public RectTransform TrayRect => _tray;
        public RectTransform SlotRect(BoosterKind kind) => _slots[Array.IndexOf(Order, kind)].Root;
        public bool SlotInteractable(BoosterKind kind) => _slots[Array.IndexOf(Order, kind)].Button.interactable;
        public bool BadgeVisible(BoosterKind kind) => _slots[Array.IndexOf(Order, kind)].Badge.gameObject.activeSelf;
        public Text CountText(BoosterKind kind) => _slots[Array.IndexOf(Order, kind)].Count;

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
            _tray.sizeDelta = new Vector2(Pitch * (Order.Length - 1) + SlotSize, SlotSize);
            _tray.anchoredPosition = new Vector2(0f, BottomEdge);

            for (int i = 0; i < Order.Length; i++)
            {
                var s = new Slot { Kind = Order[i] };
                s.Root = NewRect("Slot " + Order[i], _tray);
                s.Root.anchorMin = s.Root.anchorMax = new Vector2(0.5f, 0.5f);
                s.Root.sizeDelta = new Vector2(SlotSize, SlotSize);
                s.Root.anchoredPosition = new Vector2((i - (Order.Length - 1) * 0.5f) * Pitch, 0f);

                var hit = s.Root.gameObject.AddComponent<Image>();   // 80 x 80 invisible tap area
                hit.color = new Color(0f, 0f, 0f, 0f);
                s.Button = s.Root.gameObject.AddComponent<Button>();
                s.Button.transition = Selectable.Transition.None;
                BoosterKind kind = Order[i];
                s.Button.onClick.AddListener(() => BoosterState.Use(kind));

                s.Fill = NewImage(s.Root, hex, new Color(0.05f, 0.06f, 0.09f, HexAlpha), "Hex", HexWidth, SlotSize);
                s.Outline = NewImage(s.Root, ring, Color.white, "Outline", HexWidth, SlotSize);
                s.Glyph = NewLabel(s.Root, BoosterState.GlyphOf(kind), 38);
                Stretch(s.Glyph.rectTransform);

                s.Badge = NewImage(s.Root, disc, Color.white, "Count Badge", 30f, 30f);
                s.Badge.rectTransform.anchorMin = s.Badge.rectTransform.anchorMax = new Vector2(1f, 1f);
                s.Badge.rectTransform.anchoredPosition = new Vector2(-12f, -6f);
                s.Count = NewLabel(s.Badge.rectTransform, "", 20);
                s.Count.color = new Color(0.05f, 0.06f, 0.09f);
                Stretch(s.Count.rectTransform);
                _slots[i] = s;
            }

            _hint = NewLabel(_tray, "TAP TO USE", 14);
            _hint.color = new Color(0.9f, 0.92f, 0.95f, 0.6f);
            var hr = _hint.rectTransform;
            hr.anchorMin = hr.anchorMax = new Vector2(0.5f, 0f);
            hr.pivot = new Vector2(0.5f, 1f);
            hr.sizeDelta = new Vector2(240f, 18f);
            hr.anchoredPosition = new Vector2(0f, -4f);

            var g = NewRect("Pickup Ghost", safeRoot);
            g.sizeDelta = new Vector2(SlotSize, SlotSize);
            _ghostText = NewLabel(g, "", 38);
            Stretch(_ghostText.rectTransform);
            g.gameObject.SetActive(false);
            _ghost = g;

            BoosterState.PickedUp += OnPickedUp;
            Tick(0f);
        }

        public void Dispose() => BoosterState.PickedUp -= OnPickedUp;

        private void OnPickedUp(BoosterKind kind, Vector3 world)
        {
            Camera cam = Camera.main;
            if (cam == null || _ghost == null) return;
            Vector3 sp = cam.WorldToScreenPoint(world);
            if (sp.z < 0f) return;
            Camera uiCam = _canvas != null && _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : cam;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_root, sp, uiCam, out _ghostFrom)) return;
            _ghostTo = (Vector2)_root.InverseTransformPoint(SlotRect(kind).position);
            _ghostText.text = BoosterState.GlyphOf(kind);
            _ghostText.color = BoosterState.ColorOf(kind);
            _ghostAge = 0f;
            _ghost.gameObject.SetActive(true);
        }

        public void Tick(float dt)
        {
            bool running = BoosterState.Active.HasValue;
            for (int i = 0; i < _slots.Length; i++)
            {
                var s = _slots[i];
                int held = BoosterState.Held(s.Kind);
                Color c = BoosterState.ColorOf(s.Kind);
                float a = held > 0 && !running ? 1f : DimAlpha;
                s.Outline.color = new Color(c.r, c.g, c.b, a);
                s.Glyph.color = new Color(c.r, c.g, c.b, a);
                s.Fill.color = new Color(0.05f, 0.06f, 0.09f, HexAlpha * (a < 1f ? 0.6f + 0.4f * DimAlpha : 1f));
                s.Button.interactable = held > 0 && !running;
                bool badge = held > 0;
                if (s.Badge.gameObject.activeSelf != badge) s.Badge.gameObject.SetActive(badge);
                if (badge)
                {
                    s.Badge.color = new Color(1f, 1f, 1f, running ? DimAlpha : 1f);
                    s.Count.text = held.ToString();
                }
            }
            if (_ghostAge < GhostSeconds)
            {
                _ghostAge += dt;
                float t = Mathf.Clamp01(_ghostAge / GhostSeconds);
                _ghost.anchoredPosition = Vector2.Lerp(_ghostFrom, _ghostTo, t * t * (3f - 2f * t));
                if (_ghostAge >= GhostSeconds) _ghost.gameObject.SetActive(false);
            }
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
