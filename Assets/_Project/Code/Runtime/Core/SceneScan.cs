using UnityEngine;

namespace MaxWorlds.Core
{
    /// <summary>MV-1493: the one place runtime code does a scene-wide <c>FindObjectsByType</c>, so the number of scans per
    /// second is a measurable quantity (a per-tick scan that scales with the scene is what froze the City by a15-a18).
    /// Prefer a live registry (<c>RobotEnemy.All</c>, <c>Replicator.All</c>, <c>AssemblyCradle.All</c>) on any path that polls.</summary>
    public static class SceneScan
    {
        /// <summary>Scene-wide scans made through <see cref="Find{T}"/> since the last <see cref="ResetCount"/>.</summary>
        public static int Count { get; private set; }

        public static void ResetCount() => Count = 0;

        public static T[] Find<T>(bool includeInactive) where T : Object
        {
            Count++;
            return Object.FindObjectsByType<T>(includeInactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
        }
    }
}
