using UnityEngine;
using MaxWorlds.Arena;

namespace MaxWorlds.Enemies
{
    /// <summary>
    /// MV-1494: "a robot stays inside its own area's walls". Pure helpers shared by the Replicator queue
    /// (slot placement, twin spots), the factory muster points, and <see cref="RobotEnemy"/>'s 1 s
    /// containment safety net. A zone's rect is the wall CENTRE line; the walkable interior starts
    /// <c>wallThickness / 2</c> inside it.
    /// </summary>
    public static class AreaContainment
    {
        /// <summary>How far past the inner wall face a robot may be before the safety net moves it.</summary>
        public const float EscapeSlack = 0.25f;

        /// <summary>Seconds between safety-net checks per robot.</summary>
        public const float CheckInterval = 1f;

        /// <summary>The largest robot collider radius plus the usual 0.1 m cover margin.</summary>
        public const float RobotClearance = 0.65f;

        /// <summary>The level-0 zone of 1-based <paramref name="areaIndex"/>, or null.</summary>
        public static MapZone ZoneOfArea(MapData map, int areaIndex)
        {
            if (map?.zones == null || areaIndex <= 0) return null;
            MapZone any = null;
            foreach (MapZone z in map.zones)
            {
                if (z == null || z.AreaIndex != areaIndex) continue;
                if (z.level == 0) return z;
                any = z;
            }
            return any;
        }

        /// <summary>Distance from the zone rect edge to the inner wall face.</summary>
        public static float InnerInset(MapData map) => (map != null ? map.wallThickness : MapData.DefaultWallThickness) * 0.5f;

        /// <summary>True when a robot of <see cref="RobotClearance"/> radius standing at <paramref name="p"/>
        /// fits inside the zone's walkable interior.</summary>
        public static bool FitsInterior(MapData map, MapZone zone, Vector3 p)
        {
            if (zone == null) return true;
            float m = InnerInset(map) + RobotClearance - 0.001f;   // MV-1638: a clamped point sits exactly on the edge; 1 mm of float tolerance
            return p.x >= zone.XMin + m && p.x <= zone.XMax - m && p.z >= zone.ZMin + m && p.z <= zone.ZMax - m;
        }

        /// <summary>Clamps <paramref name="p"/> to where a robot fits inside <paramref name="zone"/>.</summary>
        public static Vector3 ClampToInterior(MapData map, MapZone zone, Vector3 p) =>
            zone == null ? p : zone.Clamp(p, InnerInset(map) + RobotClearance);

        /// <summary>The zone a factory/relay at <paramref name="factoryPosition"/> stands in (level-aware).</summary>
        public static MapZone ZoneAtFactory(MapData map, Vector3 factoryPosition) =>
            map?.ZoneAt(factoryPosition.x, factoryPosition.y, factoryPosition.z);

        /// <summary>True when <paramref name="p"/> is more than <see cref="EscapeSlack"/> beyond the inner wall
        /// face of the robot's own <paramref name="zone"/> and not standing in a zone linked to it by a doorway.</summary>
        public static bool IsEscaped(MapData map, MapZone zone, Vector3 p)
        {
            if (map == null || zone == null) return false;
            float inset = InnerInset(map) - EscapeSlack;   // negative: the slack extends past the face
            bool outside = p.x < zone.XMin + inset || p.x > zone.XMax - inset
                        || p.z < zone.ZMin + inset || p.z > zone.ZMax - inset;
            if (!outside) return false;
            MapZone at = map.ZoneAt(p.x, p.z);
            return at == null || at == zone || (!MapZone.ShareFootprint(at, zone) && !map.AreLinked(at.id, zone.id));
        }

        /// <summary>The nearest free interior point to <paramref name="p"/>: the clamped point, or the nearest
        /// ring point around it that is clear of cover.</summary>
        public static Vector3 NearestFreeInterior(MapData map, MapZone zone, Vector3 p)
        {
            Vector3 c = ClampToInterior(map, zone, p);
            if (!Blocked(c)) return c;
            for (int ring = 1; ring <= 8; ring++)
                for (int a = 0; a < 12; a++)
                {
                    float ang = a * (Mathf.PI * 2f / 12f);
                    Vector3 q = ClampToInterior(map, zone, c + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * (ring * 0.6f));
                    if (!Blocked(q)) return q;
                }
            return c;
        }

        private static bool Blocked(Vector3 p) =>
            Physics.CheckSphere(new Vector3(p.x, p.y + 0.6f, p.z), 0.55f, CoverLayer.Mask, QueryTriggerInteraction.Ignore);
    }
}
