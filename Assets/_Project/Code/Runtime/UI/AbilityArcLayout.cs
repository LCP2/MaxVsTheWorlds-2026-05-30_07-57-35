using UnityEngine;

namespace MaxWorlds.UI
{
    /// <summary>
    /// MV-1530 (HUD v3, building on MV-1525): where the ability buttons sit. Force Field, Sentinel and
    /// Teleport (and World 3's Capture) sit on a circle of <see cref="Radius"/> reference px around the
    /// MOVE-stick centre. Angles are anticlockwise from directly right of the stick. Only available
    /// controls show; the packing itself lives in <c>HudController.LayoutAbilityArc</c>, this is just the
    /// geometry.
    /// </summary>
    public static class AbilityArcLayout
    {
        public const float ButtonSize = 96f;
        public const float TeleportSize = 110f;
        public const float Radius = 245f;
        public const float RingWidth = 7f;

        /// <summary>The sticks sit this far further out sideways and down than their MV-1104 corner spot.</summary>
        public const float StickShiftX = 40f;
        public const float StickShiftY = 35f;

        public const float ForceFieldDeg = 90f, SentinelDeg = 45f, TeleportDeg = 0f;
        // Only while Capture is owned (World 3): all four re-space on the same circle.
        public const float CaptureOwnedCaptureDeg = 112f, CaptureOwnedForceFieldDeg = 75f, CaptureOwnedSentinelDeg = 38f;

        public const float DiscAlpha = 0.3f, OutlineAlpha = 0.45f, RingAlpha = 0.75f, GlyphAlpha = 0.8f, CaptionAlpha = 0.7f;
        public const float GlyphSize = 34f, CaptionSize = 16f;

        /// <summary>Offset of a control centre at <paramref name="degrees"/> from the move-stick centre, in
        /// canvas reference px (+x right, +y up).</summary>
        public static Vector2 Offset(float degrees)
        {
            float rad = degrees * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * Radius;
        }
    }
}
