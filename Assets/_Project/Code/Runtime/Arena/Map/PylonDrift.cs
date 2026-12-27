using UnityEngine;

namespace MaxWorlds.Arena
{
    /// <summary>
    /// MV-1685 (Reef): a pylon whose authored position lies inside a current lane of its area drifts back and forth
    /// (ping-pong) along the lane's long axis, between the two lane ends inset by half the pylon footprint. Pure maths so
    /// the loader, the validator and the runtime pylon share one definition.
    /// </summary>
    public static class PylonDrift
    {
        public const float InsetM = 1.3f;

        /// <summary>The lane of <paramref name="area"/> holding (<paramref name="x"/>,<paramref name="z"/>), as a drift span
        /// along its long axis. False when the pylon is on no lane or the lane is too short to move in.</summary>
        public static bool TryLane(WorldArea area, float x, float z, out bool alongX, out float lo, out float hi, out float sign)
        {
            alongX = true; lo = hi = 0f; sign = 1f;
            if (area?.currents == null) return false;
            foreach (WorldCurrent c in area.currents)
            {
                if (c == null) continue;
                Rect r = area.WorldRectOf(c.x, c.z, c.w, c.d);
                if (!r.Contains(new Vector2(x, z))) continue;
                alongX = r.width >= r.height;
                lo = (alongX ? r.xMin : r.yMin) + InsetM;
                hi = (alongX ? r.xMax : r.yMax) - InsetM;
                if (hi <= lo) return false;
                Vector3 d = MapGeometry.CurrentDirectionVector(c.dir);
                float along = alongX ? d.x : d.z;
                sign = along < 0f ? -1f : 1f;
                return true;
            }
            return false;
        }

        /// <summary>Moves <paramref name="coord"/> by <paramref name="distance"/> metres along the span, bouncing off both
        /// ends; <paramref name="sign"/> flips at each bounce. A start outside the span is clamped in first.</summary>
        public static void Advance(ref float coord, ref float sign, float lo, float hi, float distance)
        {
            coord = Mathf.Clamp(coord, lo, hi);
            if (hi <= lo || distance <= 0f) return;
            int guard = 0;
            while (distance > 0f && guard++ < 64)
            {
                float room = sign > 0f ? hi - coord : coord - lo;
                if (distance < room) { coord += sign * distance; return; }
                coord += sign * room;
                distance -= room;
                sign = -sign;
            }
        }
    }
}
