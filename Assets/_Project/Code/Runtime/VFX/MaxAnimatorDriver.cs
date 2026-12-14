using UnityEngine;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// The exact drive Lee signed off on 2026-12-14 (Max_reel_v2, scratch project MaxReelDriver):
    /// the body turns to the aim, and the Animator on SmartRigArmature (Max.controller, one 2D
    /// freeform-directional blend tree) gets the velocity expressed in the aim frame, damped 0.15 s.
    /// Copy this file unchanged; call Tick once per frame from the player.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MaxAnimatorDriver : MonoBehaviour
    {
        public const float Damp = 0.15f;      // signed-off value
        public const float TurnRate = 12f;    // signed-off value (exponential turn toward aim)
        static readonly int MoveX = Animator.StringToHash("MoveX");
        static readonly int MoveZ = Animator.StringToHash("MoveZ");

        Animator _anim;

        void Awake() { _anim = GetComponentInChildren<Animator>(); }

        /// <param name="worldVelocity">Max's actual horizontal velocity this frame (m/s).</param>
        /// <param name="aimDirection">World-space aim direction (y ignored).</param>
        /// <param name="moveSpeed">Max's walk speed (PlayerController.moveSpeed) so full stick = 1.</param>
        public void Tick(Vector3 worldVelocity, Vector3 aimDirection, float moveSpeed, float dt)
        {
            aimDirection.y = 0f;
            if (aimDirection.sqrMagnitude > 1e-6f)
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(aimDirection),
                    1f - Mathf.Exp(-TurnRate * dt));
            worldVelocity.y = 0f;
            Vector3 move = moveSpeed > 0f ? Vector3.ClampMagnitude(worldVelocity / moveSpeed, 1f) : Vector3.zero;
            Vector3 local = Quaternion.Inverse(transform.rotation) * move;
            if (_anim == null) return;
            _anim.SetFloat(MoveX, local.x, Damp, dt);
            _anim.SetFloat(MoveZ, local.z, Damp, dt);
        }
    }
}
