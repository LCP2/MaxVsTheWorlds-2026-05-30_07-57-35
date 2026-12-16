using UnityEngine;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// Max v3 locomotion (signed-off asset, imported unchanged). Twin-stick split:
    /// LEGS face the way Max moves (run-forward clip), or away from it when he moves against his aim
    /// (jog-backward clip), so the legs are never more than 90 deg off the aim. The UPPER BODY is
    /// twisted back to the aim across Spine/Spine1/Spine2 after the Animator runs.
    /// Stride is matched to Max's ACTUAL ground speed every frame (Animator.speed = speed / clip native
    /// speed), so speed upgrades stay foot-locked. Root motion is never applied: the game moves Max.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MaxLocomotion3 : MonoBehaviour
    {
        // Measured on the signed-off prefab (1.3x Max): ground speed of each clip at Animator.speed 1.
        public const float ForwardNativeSpeed = 2.35f;   // Run_and_Shoot
        public const float BackwardNativeSpeed = 2.22f;  // Max_Jog_Backward_Gun
        public const float MoveThreshold = 0.15f;        // m/s below which Max is standing
        public const float LegTurnRate = 14f;            // 1-exp(-k dt) slerp
        public const float MaxTwist = 95f;               // deg, upper body vs legs
        public const float Damp = 0.08f;

        static readonly int MoveZ = Animator.StringToHash("MoveZ");
        Animator _anim;
        Transform _spine, _spine1, _spine2, _hips;
        Vector3 _aim = Vector3.forward;
        bool _backward;
        float _twist;

        /// <summary>Degrees the upper body is turned from the legs this frame (for checks).</summary>
        public float Twist => _twist;
        public bool Backward => _backward;

        void Awake()
        {
            _anim = GetComponentInChildren<Animator>();
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "mixamorig:Spine") _spine = t;
                else if (t.name == "mixamorig:Spine1") _spine1 = t;
                else if (t.name == "mixamorig:Spine2") _spine2 = t;
                else if (t.name == "mixamorig:Hips") _hips = t;
            }
        }

        /// <summary>Call once per frame. worldVelocity = Max's real ground velocity (m/s, any speed upgrade),
        /// aimDirection = where he is aiming (his facing when not aiming).</summary>
        public void Tick(Vector3 worldVelocity, Vector3 aimDirection, float dt)
        {
            worldVelocity.y = 0f; aimDirection.y = 0f;
            if (aimDirection.sqrMagnitude > 1e-6f) _aim = aimDirection.normalized;
            float speed = worldVelocity.magnitude;
            bool moving = speed > MoveThreshold;
            Vector3 legsWant = _aim;
            if (moving)
            {
                Vector3 m = worldVelocity / speed;
                float d = Vector3.Dot(m, _aim);
                // hysteresis so a sideways strafe does not flicker between the two clips
                if (_backward ? d > 0.15f : d < -0.15f) _backward = !_backward;
                legsWant = _backward ? -m : m;
            }
            else _backward = false;

            Quaternion target = Quaternion.LookRotation(legsWant, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, target, 1f - Mathf.Exp(-LegTurnRate * dt));

            if (_anim == null) return;
            float z = moving ? (_backward ? -1f : 1f) : 0f;
            _anim.SetFloat(MoveZ, z, Damp, dt);
            float native = _backward ? BackwardNativeSpeed : ForwardNativeSpeed;
            _anim.speed = moving ? Mathf.Clamp(speed / native, 0.3f, 3f) : 1f;
        }

        void LateUpdate()
        {
            // In place, always: whatever horizontal travel a clip carries, the hips are pinned over Max's
            // own position (the game's circle). The feet then plant only because playback speed matches.
            if (_hips)
            {
                Vector3 h = _hips.position;
                _hips.position = new Vector3(transform.position.x, h.y, transform.position.z);
            }
            Vector3 legs = transform.forward; legs.y = 0f;
            _twist = Mathf.Clamp(Vector3.SignedAngle(legs, _aim, Vector3.up), -MaxTwist, MaxTwist);
            Quaternion step = Quaternion.AngleAxis(_twist / 3f, Vector3.up);
            if (_spine) _spine.rotation = step * _spine.rotation;
            if (_spine1) _spine1.rotation = step * _spine1.rotation;
            if (_spine2) _spine2.rotation = step * _spine2.rotation;
        }
    }
}
