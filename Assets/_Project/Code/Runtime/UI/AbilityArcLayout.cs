using UnityEngine;

namespace MaxWorlds.UI
{
    /// <summary>
    /// MV-1525 (HUD v2): where the ability buttons sit. Every ability control is a small round button
    /// on a circle of <see cref="Radius"/> reference px around the fire-stick centre. Slot 0 is directly
    /// LEFT of the stick; each further slot steps <see cref="StepDegrees"/> clockwise, up toward directly
    /// above it. Only available controls take a slot and they pack from slot 0 with no gaps — the
    /// packing itself lives in <c>HudController.LayoutAbilityArc</c>, this is just the geometry.
    /// </summary>
    public static class AbilityArcLayout
    {
        public const float ButtonSize = 80f;
        public const float SmallButtonSize = 64f;
        public const float Radius = 230f;
        public const float StepDegrees = 22f;
        public const float RingWidth = 6f;

        /// <summary>Offset of slot <paramref name="slot"/>'s centre from the fire-stick centre, in
        /// canvas reference px (+x right, +y up).</summary>
        public static Vector2 SlotOffset(int slot)
        {
            float deg = 180f - StepDegrees * slot;   // 180 = left; decreasing = clockwise toward 90 = above
            float rad = deg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * Radius;
        }
    }
}
