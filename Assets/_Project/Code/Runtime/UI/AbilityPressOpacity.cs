using UnityEngine;
using MaxWorlds.Core;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MaxWorlds.UI
{
    /// <summary>MV-1530: the HUD v3.1 ability buttons are see-through at rest; while one is pressed its
    /// graphics go to full opacity, and snap back to their resting alpha on release.</summary>
    [PerfSection("hud")]
    public sealed class AbilityPressOpacity : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        public Graphic[] Targets;
        private float[] _base;
        private bool _pressed;

        public bool Pressed => _pressed;

        public void OnPointerDown(PointerEventData e) => Begin();
        public void OnPointerUp(PointerEventData e) => End();
        public void OnPointerExit(PointerEventData e) => End();
        private void OnDisable() => End();

        private void Begin()
        {
            if (_pressed || Targets == null) return;
            _base = new float[Targets.Length];
            for (int i = 0; i < Targets.Length; i++) _base[i] = Targets[i] != null ? Targets[i].color.a : 1f;
            _pressed = true;
            SetAll(null);
        }

        private void End()
        {
            if (!_pressed) return;
            _pressed = false;
            SetAll(_base);
        }

        private void LateUpdate()
        {
            if (_pressed) SetAll(null);
        }

        private void SetAll(float[] alphas)
        {
            for (int i = 0; i < Targets.Length; i++)
            {
                if (Targets[i] == null) continue;
                var c = Targets[i].color;
                c.a = alphas != null ? alphas[i] : 1f;
                Targets[i].color = c;
            }
        }
    }
}
