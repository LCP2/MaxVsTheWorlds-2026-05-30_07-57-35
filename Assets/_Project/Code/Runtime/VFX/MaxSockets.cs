using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Weapons;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// MV-1609: where Max's weapons are held, and the one place every shot, beam and spray starts.
    ///
    /// Before this, each weapon chose its own origin (Max's capsule centre, or a fixed offset from it), so
    /// shots came "randomly out of parts of his body". Now there are two sockets on the model's skeleton:
    /// <see cref="PrimarySocket"/>, a child of <c>mixamorig:RightHand</c> (the held gun), and
    /// <see cref="SecondarySocket"/>, a child of <c>mixamorig:Spine2</c> (the shoulder rack, the orbital
    /// emitter, the water-bomb launcher). Each held weapon carries a <c>WeaponMuzzle</c> child at its tip;
    /// <see cref="PrimaryMuzzle"/> / <see cref="SecondaryMuzzle"/> are the ones currently mounted. Only the
    /// DIRECTION of a shot is still aim-driven; the ORIGIN is the muzzle's world position.
    ///
    /// <see cref="MaxRig"/> keeps posing the gun and the rack as it always did (its IK hands reach for grips on
    /// the gun), and calls <see cref="Sync"/> to land each socket exactly on that pose, so the held weapons
    /// look as they did while now being real descendants of the hand and spine bones.
    /// </summary>
    public sealed class MaxSockets : MonoBehaviour
    {
        public const string MuzzleName = "WeaponMuzzle";

        /// <summary>The live sockets, or null before the rig exists / after it is destroyed.</summary>
        public static MaxSockets Active { get; private set; }

        /// <summary>The player object whose weapons these sockets belong to.</summary>
        public Transform Owner { get; private set; }

        public Transform PrimarySocket { get; private set; }
        public Transform SecondarySocket { get; private set; }

        /// <summary>MV-1612: a child of <c>mixamorig:Hips</c> at Max's left hip, where the ZERO POINT canister
        /// hangs between runs. Null until <see cref="CreateHipSocket"/>.</summary>
        public Transform HipSocket { get; private set; }

        private readonly Dictionary<WeaponCatalog.PrimaryKind, Transform> _primaryModelMuzzles =
            new Dictionary<WeaponCatalog.PrimaryKind, Transform>();
        private Transform _rackMuzzle, _bombMuzzle, _orbitalMuzzle;

        /// <summary>The mounted primary's muzzle (follows the loadout via <see cref="SelectPrimary"/>).</summary>
        public Transform PrimaryMuzzle { get; private set; }

        /// <summary>The mounted secondary's muzzle (the rack's tube tips).</summary>
        public Transform SecondaryMuzzle { get; private set; }

        private Transform _primaryFollow, _secondaryFollow;
        private Transform _heldGunMuzzle;

        /// <summary>MV-1643: the visual muzzle of the gun MaxGunGrip holds (null reverts to the mounted model's).</summary>
        public void SetHeldGunMuzzle(Transform muzzle)
        {
            _heldGunMuzzle = muzzle;
            SelectPrimary(WeaponSystemState.ActivePrimary);
        }
        private GameObject _rcda, _lppe, _ricochet;

        /// <summary>Builds both sockets and re-parents the held gun and the rack onto them, keeping their
        /// world poses. <paramref name="gunPivot"/> / <paramref name="rackParent"/> are the rig points whose
        /// pose each socket is forced to by <see cref="Sync"/>.</summary>
        public static MaxSockets Create(GameObject host, Transform owner,
                                        Transform rightHand, Transform spine2,
                                        Transform gunPivot, Transform gun,
                                        Transform rackParent, Transform rackMount,
                                        GameObject rcda, GameObject lppe, GameObject ricochet)
        {
            var s = host.AddComponent<MaxSockets>();
            s.Owner = owner;
            s._primaryFollow = gunPivot;
            s._secondaryFollow = rackParent;
            s._rcda = rcda; s._lppe = lppe; s._ricochet = ricochet;

            s.PrimarySocket = NewSocket("PrimarySocket", rightHand);
            s.SecondarySocket = NewSocket("SecondarySocket", spine2);
            s.Sync();

            if (gun != null) gun.SetParent(s.PrimarySocket, worldPositionStays: true);
            if (rackMount != null)
            {
                rackMount.SetParent(s.SecondarySocket, worldPositionStays: true);
                s.SecondaryMuzzle = rackMount.Find(MuzzleName);
            }
            s.SelectPrimary(WeaponSystemState.ActivePrimary);
            Active = s;
            return s;
        }

        private static Transform NewSocket(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, worldPositionStays: false);
            return go.transform;
        }

        /// <summary>Lands each socket on its rig pose and cancels the bone hierarchy's scale, so what hangs
        /// off a socket is drawn at its authored size.</summary>
        public void Sync()
        {
            Place(PrimarySocket, _primaryFollow);
            Place(SecondarySocket, _secondaryFollow);
        }

        private static void Place(Transform socket, Transform follow)
        {
            if (socket == null || follow == null) return;
            socket.SetPositionAndRotation(follow.position, follow.rotation);
            socket.localScale = Vector3.one;
            Vector3 l = socket.lossyScale;
            if (l.x > 1e-5f && l.y > 1e-5f && l.z > 1e-5f)
                socket.localScale = new Vector3(1f / l.x, 1f / l.y, 1f / l.z);
        }

        /// <summary>Mounts the muzzle of the gadget that <paramref name="primary"/> draws (the Undertow and
        /// Light Missile show the RCDA's housing).</summary>
        public void SelectPrimary(WeaponCatalog.PrimaryKind primary)
        {
            if (_heldGunMuzzle != null) { PrimaryMuzzle = _heldGunMuzzle; return; }   // MV-1643: the gun in Max's hands
            if (_primaryModelMuzzles.TryGetValue(primary, out Transform own) && own != null)
            {
                PrimaryMuzzle = own;   // MV-1612: the mounted Meshy model's own muzzle
                return;
            }
            GameObject g = primary == WeaponCatalog.PrimaryKind.Lppe ? _lppe
                         : primary == WeaponCatalog.PrimaryKind.Ricochet ? _ricochet
                         : _rcda;
            Transform m = g != null ? g.transform.Find(MuzzleName) : null;
            if (m != null) PrimaryMuzzle = m;
        }

        /// <summary>MV-1612: records a mounted primary model's muzzle (the model's <c>WeaponMuzzle</c> child).</summary>
        public void RegisterPrimaryModel(WeaponCatalog.PrimaryKind kind, Transform model)
        {
            Transform m = WeaponModelCatalog.MuzzleOf(model);
            if (m != null) _primaryModelMuzzles[kind] = m;
            SelectPrimary(WeaponSystemState.ActivePrimary);
        }

        /// <summary>MV-1612: records the secondary models' muzzles and mounts the current one.</summary>
        public void RegisterSecondaryModels(Transform rack, Transform bomb, Transform orbitals)
        {
            _rackMuzzle = WeaponModelCatalog.MuzzleOf(rack) ?? SecondaryMuzzle;
            _bombMuzzle = WeaponModelCatalog.MuzzleOf(bomb);
            _orbitalMuzzle = WeaponModelCatalog.MuzzleOf(orbitals);
            SelectSecondary(WeaponSystemState.SecondaryKind);
        }

        public void SelectSecondary(SecondaryKind kind)
        {
            Transform m = kind == SecondaryKind.Orbitals ? _orbitalMuzzle
                        : kind == SecondaryKind.WaterBalloon ? _bombMuzzle : _rackMuzzle;
            if (m != null) SecondaryMuzzle = m;
        }

        /// <summary>MV-1612: the hip socket, on <paramref name="hips"/>, at Max's left hip (his +X is his right).</summary>
        public void CreateHipSocket(Transform hips, Transform maxRoot)
        {
            if (HipSocket != null || hips == null) return;
            HipSocket = NewSocket("HipSocket", hips);
            Vector3 world = maxRoot.TransformPoint(new Vector3(-0.22f, 0.62f, 0.02f));
            HipSocket.SetPositionAndRotation(world, maxRoot.rotation);
            Vector3 l = HipSocket.lossyScale;
            if (l.x > 1e-5f && l.y > 1e-5f && l.z > 1e-5f)
                HipSocket.localScale = new Vector3(1f / l.x, 1f / l.y, 1f / l.z);
        }

        private void OnDestroy()
        {
            if (Active == this) Active = null;
        }

        // ---------------------------------------------------------------- building muzzles

        /// <summary>Adds a <see cref="MuzzleName"/> child to <paramref name="holder"/> at a world point.</summary>
        public static Transform AddMuzzle(Transform holder, Vector3 worldPoint)
        {
            if (holder == null) return null;
            var go = new GameObject(MuzzleName);
            go.transform.SetParent(holder, worldPositionStays: false);
            go.transform.position = worldPoint;
            return go.transform;
        }

        /// <summary>The forward-most (+Z of <paramref name="space"/>) end of a gadget's geometry: the barrel
        /// tip. X/Y are the average of the mesh corners within 5 cm of the front.</summary>
        public static Vector3 ForwardTip(Transform space, GameObject gadget)
        {
            var pts = new List<Vector3>();
            foreach (var mf in gadget.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds b = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = b.center + Vector3.Scale(b.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    pts.Add(space.InverseTransformPoint(mf.transform.TransformPoint(c)));
                }
            }
            if (pts.Count == 0) return gadget.transform.position;
            float maxZ = float.MinValue;
            foreach (var p in pts) if (p.z > maxZ) maxZ = p.z;
            Vector3 sum = Vector3.zero; int n = 0;
            foreach (var p in pts) if (p.z > maxZ - 0.05f) { sum += p; n++; }
            Vector3 tip = sum / n; tip.z = maxZ;
            return space.TransformPoint(tip);
        }

        /// <summary>The centre of a set of renderers' meshes, in world space (the rack's three tube tips).</summary>
        public static Vector3 CentreOf(IReadOnlyList<MeshRenderer> renderers, Vector3 fallback)
        {
            Vector3 sum = Vector3.zero; int n = 0;
            for (int i = 0; i < renderers.Count; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                sum += r.transform.TransformPoint(mf.sharedMesh.bounds.center); n++;
            }
            return n > 0 ? sum / n : fallback;
        }

        // ---------------------------------------------------------------- origins for weapons

        /// <summary>Where a primary weapon on <paramref name="weapon"/>'s object fires from: the mounted
        /// muzzle's world position, or <paramref name="fallback"/> when Max has no rig (tests, menus).</summary>
        public static Vector3 PrimaryOrigin(Component weapon, Vector3 fallback) =>
            Owns(weapon) && Active.PrimaryMuzzle != null ? Active.PrimaryMuzzle.position : fallback;

        /// <summary>The secondary equivalent of <see cref="PrimaryOrigin"/>.</summary>
        public static Vector3 SecondaryOrigin(Component weapon, Vector3 fallback) =>
            Owns(weapon) && Active.SecondaryMuzzle != null ? Active.SecondaryMuzzle.position : fallback;

        private static bool Owns(Component weapon) =>
            Active != null && weapon != null && Active.Owner == weapon.transform;
    }
}
