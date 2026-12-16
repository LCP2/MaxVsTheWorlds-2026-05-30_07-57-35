using UnityEngine;
using UnityEngine.UI;

namespace MaxWorlds.UI
{
    /// <summary>
    /// MV-1647: the big centre-screen "WAVE n" banner a challenge pad shows as each wave begins. Same
    /// parenting idiom as <see cref="FinaleBanner"/> (the live HUD's scaled canvas, else a standalone
    /// scaled canvas). Never blocks input (raycasts off). Times itself in <see cref="Update"/> via
    /// <see cref="Advance"/>, so a test can drive it without a frame loop.
    /// </summary>
    [MaxWorlds.Core.PerfSection("hud")]
    public sealed class WaveBanner : MonoBehaviour
    {
        public const float HoldSeconds = 1.2f;
        public const float FadeInSeconds = 0.15f;
        public const float FadeOutSeconds = 0.2f;
        public const float TextHeightFraction = 0.09f; // ticket: at least 8% of screen height

        private const float RefW = 1920f, RefH = 1080f;

        private Text _text;
        private CanvasGroup _group;
        private float _elapsed;
        private float _duration;

        /// <summary>The text currently (or last) shown.</summary>
        public string Text => _text != null ? _text.text : string.Empty;

        /// <summary>How long the current show lasts in total, fades included.</summary>
        public float DurationSeconds => _duration;

        public float Alpha => _group != null ? _group.alpha : 0f;

        public static WaveBanner Create(Color color)
        {
            var go = new GameObject("MV-1647 Wave Banner", typeof(RectTransform), typeof(CanvasGroup));
            var root = (RectTransform)go.transform;

            Canvas hudCanvas = HudController.ActiveCanvas;
            Transform parent;
            if (hudCanvas != null)
            {
                parent = hudCanvas.transform;
            }
            else
            {
                var canvasGo = new GameObject("MV-1647 Wave Banner Canvas", typeof(Canvas), typeof(CanvasScaler));
                var canvas = canvasGo.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 150;
                var scaler = canvasGo.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(RefW, RefH);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
                scaler.matchWidthOrHeight = 0.5f;
                parent = canvas.transform;
            }

            root.SetParent(parent, worldPositionStays: false);
            root.anchorMin = Vector2.zero; root.anchorMax = Vector2.one;
            root.offsetMin = Vector2.zero; root.offsetMax = Vector2.zero;

            var banner = go.AddComponent<WaveBanner>();
            banner._group = go.GetComponent<CanvasGroup>();
            banner._group.alpha = 0f;
            banner._group.blocksRaycasts = false;
            banner._group.interactable = false;

            var textGo = new GameObject("Text", typeof(Text), typeof(Outline));
            textGo.transform.SetParent(root, worldPositionStays: false);
            var text = textGo.GetComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontStyle = FontStyle.Bold;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = color;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            var outline = textGo.GetComponent<Outline>();
            outline.effectColor = new Color(0.04f, 0.04f, 0.05f, 1f);
            outline.effectDistance = new Vector2(4f, -4f);
            banner._text = text;
            return banner;
        }

        /// <summary>Shows <paramref name="text"/> for <paramref name="duration"/> seconds (restarts any
        /// show in progress).</summary>
        public void Show(string text, float duration = HoldSeconds)
        {
            Canvas canvas = _text.GetComponentInParent<Canvas>();
            float canvasHeight = canvas != null ? Mathf.Max(1f, ((RectTransform)canvas.transform).rect.height) : RefH;
            float size = canvasHeight * TextHeightFraction;
            _text.fontSize = Mathf.Max(1, Mathf.RoundToInt(size));
            var rt = _text.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(canvasHeight * 2f, size * 1.4f);
            rt.anchoredPosition = Vector2.zero;

            _text.text = text ?? string.Empty;
            _duration = duration;
            _elapsed = 0f;
            _group.alpha = AlphaAt(0f, duration);
        }

        /// <summary>Alpha at <paramref name="t"/> seconds into a show of <paramref name="duration"/>.</summary>
        public static float AlphaAt(float t, float duration)
        {
            if (t < 0f || t >= duration) return 0f;
            float a = Mathf.Clamp01(t / FadeInSeconds);
            float tail = Mathf.Clamp01((duration - t) / FadeOutSeconds);
            return Mathf.Min(a, tail);
        }

        public void Advance(float dt)
        {
            if (_duration <= 0f) return;
            _elapsed += dt;
            _group.alpha = AlphaAt(_elapsed, _duration);
        }

        private void Update() => Advance(Time.unscaledDeltaTime);

        public void DestroySelf()
        {
            if (Application.isPlaying) Destroy(gameObject);
            else DestroyImmediate(gameObject);
        }
    }
}
