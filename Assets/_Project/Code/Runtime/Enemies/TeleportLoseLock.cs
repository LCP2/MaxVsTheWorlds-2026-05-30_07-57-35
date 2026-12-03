using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.UI;

namespace MaxWorlds.Enemies
{
    /// <summary>
    /// MV-1503: after Max teleports (<see cref="HudSignals.MaxTeleported"/>) every ranged/targeted robot
    /// attack loses its lock for <see cref="Seconds"/>: nothing new may START (aim, telegraph, charge-up,
    /// shot), anything in progress is cancelled, and in-flight homing projectiles fly straight. Melee is
    /// untouched.
    ///
    /// No global clock: each weapon/projectile owns a <see cref="Follower"/> that notices the teleport
    /// (a generation counter bumped by the event) and then counts the window down on its OWN dt, so it works
    /// identically in play and in a test that ticks by hand.
    /// </summary>
    public static class TeleportLoseLock
    {
        public const float DefaultSeconds = 1f;

        private static int _generation;

        static TeleportLoseLock() { HudSignals.MaxTeleported += (_, __) => _generation++; }

        /// <summary>The "Teleport Lose-Lock (s)" slider (0-3, default 1). 0 = off.</summary>
        public static float Seconds => Mathf.Clamp(DevTuning.Or(DevTuning.TeleportLoseLockSeconds, DefaultSeconds), 0f, 3f);

        /// <summary>Per-weapon state. Create it (<see cref="New"/>) when the weapon/projectile is created.</summary>
        public struct Follower
        {
            private int _seen;
            private float _left;

            public static Follower New() => new Follower { _seen = _generation };

            /// <summary>Advance by <paramref name="dt"/>. Returns true while the lock is active.
            /// <paramref name="fresh"/> is true on the one tick a teleport is first noticed (cancel live aims then).</summary>
            public bool Tick(float dt, out bool fresh)
            {
                fresh = false;
                if (_seen != _generation)
                {
                    _seen = _generation;
                    _left = Seconds;
                    fresh = _left > 0f;
                    return fresh;
                }
                if (_left > 0f) _left -= dt;
                return _left > 0f;
            }
        }
    }
}
