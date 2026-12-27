using System.Collections.Generic;

namespace MaxWorlds.Factories
{
    /// <summary>
    /// MV-1685 (Mothership): linked pylons. Once the first pylon of a device falls, every pylon of that device must fall
    /// within <see cref="Seconds"/>, or the fallen ones rebuild at full HP (the Welder's <see cref="Pylon.Heal"/> path) and
    /// the window resets. Static, scene-free state ticked from the pylon update path (or driven directly by a test).
    /// </summary>
    public static class LinkedPylonWindow
    {
        /// <summary><see cref="MaxWorlds.Arena.WorldDials.linkedPylonWindowSeconds"/>; 0 = rule off.</summary>
        public static float Seconds;

        private static readonly Dictionary<string, float> Remaining = new Dictionary<string, float>();
        private static readonly List<string> Scratch = new List<string>();
        private static int _lastFrame = -1;

        public static void Reset() { Seconds = 0f; Remaining.Clear(); _lastFrame = -1; }

        /// <summary>True while <paramref name="deviceId"/>'s window is counting down.</summary>
        public static bool IsRunning(string deviceId) => !string.IsNullOrEmpty(deviceId) && Remaining.ContainsKey(deviceId);

        /// <summary>Called by every pylon each frame; only the first call per frame ticks.</summary>
        public static void TickFrame(int frame, float dt)
        {
            if (frame == _lastFrame) return;
            _lastFrame = frame;
            Tick(dt);
        }

        public static void Tick(float dt)
        {
            if (Seconds <= 0f) { if (Remaining.Count > 0) Remaining.Clear(); return; }

            IReadOnlyList<Pylon> all = Pylon.RegisteredPylons;
            Scratch.Clear();
            for (int i = 0; i < all.Count; i++)
            {
                Pylon p = all[i];
                if (p == null || string.IsNullOrEmpty(p.Feeds) || Scratch.Contains(p.Feeds)) continue;
                Scratch.Add(p.Feeds);
            }

            for (int d = 0; d < Scratch.Count; d++)
            {
                string device = Scratch[d];
                int total = Pylon.TotalFeedersOf(device), alive = Pylon.LiveFeedersOf(device);
                if (alive == total || alive == 0) { Remaining.Remove(device); continue; } // none fallen, or all fallen (detonation)

                float left = Remaining.TryGetValue(device, out float r) ? r : Seconds;
                left -= dt;
                if (left > 0f) { Remaining[device] = left; continue; }

                Remaining.Remove(device);
                for (int i = 0; i < all.Count; i++)
                {
                    Pylon p = all[i];
                    if (p != null && !p.IsAlive && p.Feeds == device) p.Heal(1f);
                }
            }
        }
    }
}
