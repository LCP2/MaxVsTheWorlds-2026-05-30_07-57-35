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
        // MV-1599: iPhone-sized. On an 852x393 pt phone 1 ref px is ~0.40 pt, so 136 px is ~55 pt (Apple's
        // minimum hit target is 44 pt = 128 ref px at the iPhone SE's 0.347 pt/px) and the 32 px captions are >= 11 pt.
        public const float ButtonSize = 136f;
        public const float TeleportSize = 150f;
        public const float Radius = 275f;
        public const float RingWidth = 10f;
        /// <summary>MV-1599: the caption box (32 px bold, e.g. SENTINEL / TELEPORT) - wider than the disc, sits low inside it. MV-1607: 196 (was 180; the 24 px Sentinel / booster-tray and Force Field / Sentinel gaps cap it) so TELEPORT / SENTINEL at 32 px bold fit under CI font metrics.</summary>
        public const float CaptionWidth = 196f, CaptionHeight = 36f, CaptionLift = 10f;
        /// <summary>MV-1599: a control's glyph rides this far above centre when it carries a caption.</summary>
        public const float GlyphLift = 18f;

        /// <summary>The sticks sit this far further out sideways and down than their MV-1104 corner spot.</summary>
        public const float StickShiftX = 40f;
        public const float StickShiftY = 35f;

        public const float ForceFieldDeg = 90f, SentinelDeg = 45f, TeleportDeg = 0f;
        // Only while Capture is owned (World 3): all four re-space on the same circle.
        // MV-1599: at 136 px with 32 px captions four controls no longer fit on one 275 px circle inside the
        // screen, so Capture takes an outer slot (above-right of Sentinel) and the other three keep their angles.
        public const float CaptureOwnedCaptureDeg = 62f, CaptureRadius = 430f;

        /// <summary>MV-1606: ZERO POINT takes the outer ring above Capture. 93 deg at 470 px (Capture is 62 deg at 430): at
        /// 430 it would sit 155 px from Force Field (needs 160); 470 clears Force Field by 58 px, Capture by 108 px, and the
        /// 232 px "ZERO POINT" caption box clears Capture's disc by ~43 px and the left edge by ~8 px. The booster tray tops out
        /// well below (y ~421).</summary>
        public const float ZeroPointDeg = 93f, ZeroPointRadius = 470f, ZeroPointCaptionWidth = 232f;

        public const float DiscAlpha = 0.3f, OutlineAlpha = 0.45f, RingAlpha = 0.75f, GlyphAlpha = 0.8f, CaptionAlpha = 0.7f;
        public const float GlyphSize = 48f, CaptionSize = 32f;

        /// <summary>Move-stick centre x from the safe-area left edge (JoystickCornerOffset 189 minus <see cref="StickShiftX"/>).</summary>
        public const float StickCentreX = (100f + 30f) * AbilityControlArt.ControlSizeScale + 20f - StickShiftX;
        public const float StickCentreY = (100f + 30f) * AbilityControlArt.ControlSizeScale + 20f - StickShiftY;
        /// <summary>MV-1599: the Teleport control's right and top extents (disc + ring, or its caption), from the safe-area
        /// left / bottom edges. The booster tray keeps 24 px clear of these.</summary>
        public const float TeleportRight = StickCentreX + Radius + (CaptionWidth > TeleportSize ? CaptionWidth : TeleportSize) * 0.5f;
        public const float TeleportTop = StickCentreY + TeleportSize * 0.5f;

        /// <summary>Offset of a control centre at <paramref name="degrees"/> from the move-stick centre, in
        /// canvas reference px (+x right, +y up).</summary>
        public static Vector2 Offset(float degrees)
        {
            float rad = degrees * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * Radius;
        }

        public static Vector2 ZeroPointOffset()
        {
            float rad = ZeroPointDeg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * ZeroPointRadius;
        }

        /// <summary>Offset of the Capture control (outer slot), same convention as <see cref="Offset"/>.</summary>
        public static Vector2 CaptureOffset()
        {
            float rad = CaptureOwnedCaptureDeg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * CaptureRadius;
        }
    }
}
