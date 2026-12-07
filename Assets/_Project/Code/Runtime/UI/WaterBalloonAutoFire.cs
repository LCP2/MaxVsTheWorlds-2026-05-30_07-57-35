using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Weapons;

namespace MaxWorlds.UI
{
    /// <summary>
    /// MV-1529: the Water Balloon throws itself, always. There is no HUD control, no AUTO toggle and no
    /// manual aim - from the moment <see cref="AbilityKind.WaterBalloon"/> is owned, this fires whenever
    /// the ability is ready and a target cluster is in range (<see cref="WaterBalloonAutoAim"/>), the
    /// same "just does its thing" behaviour the rockets have in later worlds. Replaces the auto-fire
    /// that used to live inside the (now removed from the HUD) Water Balloon joystick.
    /// </summary>
    [MaxWorlds.Core.PerfSection("hud")]
    public sealed class WaterBalloonAutoFire : MonoBehaviour
    {
        /// <summary>How often auto-fire re-checks for a target after a check that found none - throttles
        /// the O(n^2) scan to a few times a second (MV-373).</summary>
        private const float RetryIntervalSeconds = 0.25f;

        private PlayerAbilities _abilities;
        private float _retryCooldown;
        private static readonly List<Vector3> s_targets = new List<Vector3>(32);

        /// <summary>Wired by <c>HudController</c>; the throw origin is the abilities' own transform (Max).</summary>
        public void Init(PlayerAbilities abilities) => _abilities = abilities;

        /// <summary>True when an <see cref="Update"/> would currently scan for a throw: the balloon is
        /// owned and ready. A test reads this without simulating frames.</summary>
        public bool Active => _abilities != null &&
                              WeaponSystemState.IsAcquired(AbilityKind.WaterBalloon) && _abilities.WaterBalloonReady;

        private void Update()
        {
            if (!Active) return;

            if (_retryCooldown > 0f)
            {
                _retryCooldown -= Time.deltaTime;
                return;
            }

            BuildTargets(_abilities.transform.position, RobotEnemy.Active, s_targets);

            if (!WaterBalloonAutoAim.TryFindBestLanding(
                    _abilities.transform.position, PlayerAbilities.ThrowDistance, PlayerAbilities.SplashRadius,
                    s_targets, out Vector3 direction, out float distance))
            {
                _retryCooldown = RetryIntervalSeconds;
                return;
            }

            _abilities.TryThrowWaterBalloon(direction, distance);
        }

        /// <summary>MV-733: the auto-fire target scan. A robot only survives into
        /// <paramref name="targets"/> when it is <see cref="RobotEnemy.IsEngageable"/> AND standing in
        /// the SAME area as <paramref name="playerPosition"/>. A robot whose area can't be resolved is
        /// excluded rather than guessed into range - never throw at something that can't be confirmed
        /// reachable.</summary>
        private static void BuildTargets(Vector3 playerPosition, IReadOnlyList<RobotEnemy> robots, List<Vector3> targets)
        {
            targets.Clear();

            MapData map = EnemyNavigation.Map;
            MapZone playerZone = map != null ? map.ZoneAt(playerPosition.x, playerPosition.y, playerPosition.z) : null;
            int playerArea = playerZone != null ? AreaAccumulationDirector.AreaIndexOf(playerZone.id) : 0;
            if (playerArea <= 0) return;

            for (int i = 0; i < robots.Count; i++)
            {
                var robot = robots[i];
                if (robot == null || !robot.IsEngageable) continue;

                Vector3 pos = robot.transform.position;
                MapZone robotZone = map.ZoneAt(pos.x, pos.y, pos.z);
                int robotArea = robotZone != null ? AreaAccumulationDirector.AreaIndexOf(robotZone.id) : 0;
                if (robotArea != playerArea) continue;

                targets.Add(pos);
            }
        }
    }
}
