using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Enemies;

namespace MaxWorlds.Player
{
    /// <summary>
    /// MV-1563: Max-vs-robot contact, resolved on Max's side. Every robot collider ignores Max's
    /// (YT-74, so a swarm can never wall him in), which left nothing physical between them. Each frame,
    /// after Max has moved, any live robot whose body he has moved into is resolved here: he cannot enter
    /// it, the component of his movement toward it is limited to the push speed (the robot is displaced by
    /// that much, through its own CharacterController so cover still stops it), and he pays a share of his
    /// max HP per second as normal damage while pushing. Tangential movement is untouched. Dreadnought and
    /// Breaker never move: Max is simply held out, at no cost.
    /// </summary>
    public static class PlayerRobotPush
    {
        public static float PushSpeed => DevTuning.Or(DevTuning.RobotPushSpeed, PlayerTuning.DefaultRobotPushSpeed);
        public static float PushDamagePercentPerSecond =>
            DevTuning.Or(DevTuning.RobotPushDamagePercentPerSecond, PlayerTuning.DefaultRobotPushDamagePercentPerSecond);

        /// <summary>Resolves this frame's contact. <paramref name="frameStart"/> is where Max stood before
        /// he moved this frame. Returns true when he pushed at least one robot.</summary>
        public static bool Resolve(CharacterController cc, PlayerHealth health, Vector3 frameStart, float dt)
        {
            if (cc == null || dt <= 0f) return false;
            Vector3 moved = cc.transform.position - frameStart;
            moved.y = 0f;
            var robots = RobotEnemy.Active;
            bool pushed = false;
            float pushStep = PushSpeed * dt;
            for (int i = 0; i < robots.Count; i++)
            {
                RobotEnemy r = robots[i];
                if (r == null || !r.IsAlive || r.IsConverted || r.Current == RobotEnemy.State.Submerged) continue;
                Vector3 maxPos = cc.transform.position;
                Vector3 toRobot = r.transform.position - maxPos;
                toRobot.y = 0f;
                float min = r.BodyContactDistance;
                float dist = toRobot.magnitude;
                if (dist >= min) continue;
                Vector3 dir = dist > 1e-4f
                    ? toRobot / dist
                    : (moved.sqrMagnitude > 1e-8f ? moved.normalized : Vector3.forward);

                // Only shove while he is driving into it; otherwise he is just held out.
                float into = Vector3.Dot(moved, dir);
                float moveInto = 0f;
                if (into > 1e-5f && r.IsShovable)
                    moveInto = r.Shove(dir * Mathf.Min(pushStep, min - dist));
                if (moveInto > 1e-5f) pushed = true;

                // Max ends exactly at contact distance from the robot's (possibly displaced) centre.
                Vector3 robotPos = r.transform.position;
                Vector3 target = robotPos - dir * min;
                target.y = maxPos.y;
                CharacterControllerSafety.SafeReposition(cc, target, "PlayerRobotPush");
            }

            if (pushed && health != null && health.IsAlive)
            {
                float amount = PushDamagePercentPerSecond / 100f * health.Max * dt;
                if (amount > 0f)
                    health.TakeDamage(new DamageInfo(amount, cc.transform.position, Vector3.up, Team.Neutral,
                        source: DamageSource.Environment));
            }
            return pushed;
        }
    }
}
