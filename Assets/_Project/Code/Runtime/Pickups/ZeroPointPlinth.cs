using UnityEngine;
using MaxWorlds.Rendering;
using MaxWorlds.UI;
using MaxWorlds.VFX;
using MaxWorlds.Weapons;

namespace MaxWorlds.Pickups
{
    /// <summary>
    /// MV-1606: the ZERO POINT plinth in Reef area 1 - a small lit plinth (about 1 m tall, 0.8 m across) holding the
    /// glowing orange canister. Walking into it grants RIG node <c>e_zp</c> at level 1 and plays the existing NEW
    /// ABILITY pickup moment ("NEW ABILITY: ZERO POINT"). Built only while <c>e_zp</c> is not owned. It is NOT a
    /// shed drop and never touches the shed booster / Device plan or the Morphing Module draft.
    /// </summary>
    [MaxWorlds.Core.PerfSection("pickups")]
    public sealed class ZeroPointPlinth : MonoBehaviour
    {
        public const float Height = 1.0f, Width = 0.8f;
        public const float CollectRadius = 1.1f;   // metres on the ground plane, from the plinth's centre

        private static readonly Color OrangeColor = new Color(1f, 0.541f, 0.122f);
        private Transform _canister;
        private bool _collected;

        public bool Collected => _collected;

        /// <summary>Builds the plinth's meshes under this object (no collider: walking into it collects).</summary>
        public void Build()
        {
            var plinth = GameObject.CreatePrimitive(PrimitiveType.Cube);
            plinth.name = "Plinth";
            Strip(plinth);
            plinth.transform.SetParent(transform, false);
            plinth.transform.localScale = new Vector3(Width, Height, Width);
            plinth.transform.localPosition = new Vector3(0f, Height * 0.5f, 0f);
            Paint(plinth, new Color(0.16f, 0.17f, 0.21f), false);

            var rim = GameObject.CreatePrimitive(PrimitiveType.Cube);
            rim.name = "Lit Rim";
            Strip(rim);
            rim.transform.SetParent(transform, false);
            rim.transform.localScale = new Vector3(Width + 0.06f, 0.06f, Width + 0.06f);
            rim.transform.localPosition = new Vector3(0f, Height - 0.03f, 0f);
            Paint(rim, OrangeColor, true);

            var can = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            can.name = "Canister";
            Strip(can);
            can.transform.SetParent(transform, false);
            can.transform.localScale = new Vector3(0.22f, 0.3f, 0.22f);   // a cylinder primitive is 2 m tall
            can.transform.localPosition = new Vector3(0f, Height + 0.4f, 0f);
            Paint(can, OrangeColor, true);
            _canister = can.transform;
        }

        private static void Strip(GameObject go)
        {
            var col = go.GetComponent<Collider>();
            if (col != null) Object.DestroyImmediate(col);
        }

        private static void Paint(GameObject go, Color color, bool glow)
        {
            var r = go.GetComponent<Renderer>();
            Material m = glow ? VfxMaterials.AdditiveTinted(color) : FlatColorMaterial.Get(color);
            if (m != null) r.sharedMaterial = m;
        }

        private void Update()
        {
            if (_collected) return;
            if (_canister != null)
            {
                _canister.localRotation = Quaternion.Euler(0f, Time.time * 60f, 0f);
                _canister.localPosition = new Vector3(0f, Height + 0.4f + 0.05f * Mathf.Sin(Time.time * 2f), 0f);
            }
            var player = GameObject.FindGameObjectWithTag("Player");
            if (player != null) TryCollect(player.transform.position);
        }

        /// <summary>Collects if <paramref name="playerPosition"/> is within <see cref="CollectRadius"/> (ground plane)
        /// and the node is not yet owned. Returns true when it granted ZERO POINT.</summary>
        public bool TryCollect(Vector3 playerPosition)
        {
            if (_collected) return false;
            Vector3 d = playerPosition - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude > CollectRadius * CollectRadius) return false;
            if (!WeaponSystemState.AcquireById(ZeroPointTuning.NodeId)) return false;
            _collected = true;
            HudSignals.EmitPickup(transform.position + Vector3.up, "NEW ABILITY: ZERO POINT", OrangeColor);
            gameObject.SetActive(false);
            return true;
        }
    }
}
