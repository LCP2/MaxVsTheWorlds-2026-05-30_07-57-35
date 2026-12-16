using UnityEngine;

namespace MaxWorlds.VFX
{
    /// <summary>Holds the primary weapon model IN Max's hands: placed at the right hand, pointed along
    /// the line right hand -> left hand (the clips' two-handed grip) blended with the aim, so it follows
    /// every pose. Runs after MaxLocomotion3's twist.</summary>
    [DefaultExecutionOrder(100)]
    public sealed class MaxGunGrip : MonoBehaviour
    {
        public Transform gun;              // weapon root; its +Z is the barrel
        public Vector3 gripOffset = new Vector3(0f, 0f, 0.12f);   // metres along the barrel from the midpoint of the two hands
        Transform _rh, _lh;
        public float HandGap { get; private set; }

        void Awake()
        {
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "mixamorig:RightHand") _rh = t;
                else if (t.name == "mixamorig:LeftHand") _lh = t;
            }
        }

        void LateUpdate()
        {
            if (!gun || !_rh) return;
            Vector3 fwd = transform.forward;
            var loco = GetComponent<MaxLocomotion3>();
            if (loco) fwd = Quaternion.AngleAxis(loco.Twist, Vector3.up) * fwd;
            fwd.y = 0f; fwd.Normalize();
            gun.rotation = Quaternion.LookRotation(fwd, Vector3.up);
            Vector3 grip = _lh ? (_rh.position + _lh.position) * 0.5f : _rh.position;
            gun.position = grip + gun.rotation * gripOffset;
            HandGap = Vector3.Distance(gun.position, _rh.position);
        }
    }
}
