using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Arena;

namespace MaxWorlds.Enemies
{
    /// <summary>
    /// MV-1501 (Lee's option A, all worlds): "a robot goes through some objects, not others."
    ///
    /// <b>Robot-proof cover</b> never lets a robot's body pass, by any mechanic: every solid cover piece
    /// 1.0 m or taller, every destructible while standing, every see-through / hedge / pipe piece, the area
    /// walls, gates, relays, pylons, Parts Caches and vaults. <b>Low props</b> (solid, indestructible,
    /// under <see cref="LowPropMaxHeight"/>: planters, tables, benches, bins, bollards, A-boards) do NOT
    /// block a robot body - a robot's controller ignores their colliders. Max is still blocked by them and
    /// shots still treat them exactly as before (their layer is untouched).
    ///
    /// Physical movement (<see cref="CharacterController.Move"/>) can never cross a collider, so the only
    /// way a robot ever got through cover was a DIRECT position write (the relay stall step and the
    /// guaranteed-arrival glide, deck/area clamps, repositions). <see cref="Clamp"/> and
    /// <see cref="ClampDestination"/> are applied to each of those writes.
    /// </summary>
    public static class RobotProofCover
    {
        /// <summary>Solid, indestructible cover shorter than this is a low prop (Lee: "under 1.0 m").</summary>
        public const float LowPropMaxHeight = 1.0f;

        /// <summary>Spacing of the samples a direct write is checked at. Thinnest wall is 0.4 m and the
        /// smallest robot radius is well over 0.1 m, so a 0.1 m step cannot straddle a collider.</summary>
        private const float SampleStep = 0.1f;

        private static readonly HashSet<Collider> s_proof = new HashSet<Collider>();
        private static readonly List<Collider> s_low = new List<Collider>();
        private static readonly Collider[] s_buf = new Collider[64];

        /// <summary>Bumped whenever the low-prop set changes, so a robot re-applies its ignores lazily.</summary>
        public static int Version { get; private set; } = 1;

        public static int ProofCount => s_proof.Count;

        public static void Reset()
        {
            s_proof.Clear();
            s_low.Clear();
            Version++;
        }

        /// <summary>The one classification rule, from the authored cover facts.</summary>
        public static bool IsLowProp(CoverKind kind, CoverDressing dressing, float height, float hp) =>
            kind == CoverKind.Solid && dressing != CoverDressing.Hedge && dressing != CoverDressing.Pipe
            && hp <= 0f && height < LowPropMaxHeight;

        public static void RegisterProof(Collider c)
        {
            if (c == null || c.isTrigger || c is CharacterController) return;
            s_proof.Add(c);
        }

        public static void RegisterLow(Collider c)
        {
            if (c == null || c.isTrigger || c is CharacterController) return;
            if (s_low.Contains(c)) return;
            s_low.Add(c);
            s_proof.Remove(c);
            Version++;
        }

        public static bool IsLow(Collider c) => c != null && s_low.Contains(c);

        /// <summary>Registers every solid collider under <paramref name="root"/> that sits on the Cover layer
        /// (walls, gates, props, hutches, caches) and is not a low prop. Cover pieces register themselves.</summary>
        public static void RegisterTree(Transform root, bool anyLayer)
        {
            if (root == null) return;
            int coverLayer = CoverLayer.Index;
            foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            {
                if (c == null || c.isTrigger || c is CharacterController) continue;
                if (!anyLayer && c.gameObject.layer != coverLayer) continue;
                if (s_low.Contains(c)) continue;
                s_proof.Add(c);
            }
        }

        /// <summary>Makes <paramref name="cc"/> ignore every low-prop collider. Idempotent per
        /// <see cref="Version"/>: <paramref name="appliedVersion"/> is the caller's own stamp.</summary>
        public static void ApplyLowPropIgnores(CharacterController cc, ref int appliedVersion)
        {
            if (cc == null || !cc.enabled || !cc.gameObject.activeInHierarchy) return;
            if (appliedVersion == Version) return;
            for (int i = 0; i < s_low.Count; i++)
            {
                Collider low = s_low[i];
                if (low == null || !low.enabled || !low.gameObject.activeInHierarchy) continue;
                Physics.IgnoreCollision(cc, low, true);
            }
            appliedVersion = Version;
        }

        /// <summary>True when a robot body (capsule of <paramref name="cc"/>) centred at feet position
        /// <paramref name="p"/> would overlap robot-proof cover. <paramref name="hit"/> is the first one.</summary>
        public static bool Blocked(CharacterController cc, Vector3 p, out Collider hit)
        {
            hit = null;
            if (cc == null || s_proof.Count == 0) return false;
            Vector3 c = p + cc.center;
            float half = Mathf.Max(0f, cc.height * 0.5f - cc.radius);
            Vector3 a = c + Vector3.up * half, b = c - Vector3.up * half;
            int n = Physics.OverlapCapsuleNonAlloc(a, b, cc.radius, s_buf, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider o = s_buf[i];
                if (o != null && o.enabled && s_proof.Contains(o)) { hit = o; return true; }
            }
            return false;
        }

        private static bool SegmentFree(CharacterController cc, Vector3 from, Vector3 to)
        {
            float len = (to - from).magnitude;
            int steps = Mathf.Max(1, Mathf.CeilToInt(len / SampleStep));
            for (int i = 1; i <= steps; i++)
                if (Blocked(cc, Vector3.Lerp(from, to, i / (float)steps), out _)) return false;
            return true;
        }

        /// <summary>Pushes <paramref name="p"/> out of any robot-proof collider it overlaps (flat), or
        /// returns it unchanged when it is clear.</summary>
        public static Vector3 Eject(CharacterController cc, Vector3 p)
        {
            for (int iter = 0; iter < 6; iter++)
            {
                if (!Blocked(cc, p, out Collider hit)) return p;
                Vector3 centre = p + cc.center;
                Vector3 closest = hit.ClosestPoint(centre);
                Vector3 away = centre - closest; away.y = 0f;
                float d = away.magnitude;
                if (d > 1e-3f)
                {
                    p += away / d * (cc.radius - d + 0.03f);
                }
                else
                {
                    Vector3 fromMiddle = centre - hit.bounds.center; fromMiddle.y = 0f;
                    if (fromMiddle.sqrMagnitude < 1e-6f) fromMiddle = Vector3.right;
                    Vector3 e = hit.bounds.extents;
                    p += fromMiddle.normalized * (Mathf.Max(e.x, e.z) + cc.radius + 0.03f);
                }
            }
            return p;
        }

        /// <summary>The furthest point of the direct write <paramref name="from"/> -> <paramref name="to"/>
        /// that does not pass into or through robot-proof cover: <paramref name="to"/> itself when the whole
        /// path is clear, else a slide along one axis, else <paramref name="from"/> (ejected if it is itself
        /// inside cover).</summary>
        public static Vector3 Clamp(CharacterController cc, Vector3 from, Vector3 to)
        {
            if (cc == null || s_proof.Count == 0) return to;
            if (Blocked(cc, from, out _)) from = Eject(cc, from);
            if (SegmentFree(cc, from, to)) return to;

            var slideX = new Vector3(to.x, to.y, from.z);
            var slideZ = new Vector3(from.x, to.y, to.z);
            bool okX = (slideX - from).sqrMagnitude > 1e-8f && SegmentFree(cc, from, slideX);
            bool okZ = (slideZ - from).sqrMagnitude > 1e-8f && SegmentFree(cc, from, slideZ);
            if (okX && okZ) return (slideX - from).sqrMagnitude >= (slideZ - from).sqrMagnitude ? slideX : slideZ;
            if (okX) return slideX;
            if (okZ) return slideZ;
            return from;
        }

        /// <summary>For a jump (teleport, fall recovery, grate hop): the destination is made not to lie
        /// inside robot-proof cover. The jump itself may still cross cover - that is what a jump is.</summary>
        public static Vector3 ClampDestination(CharacterController cc, Vector3 to) =>
            cc == null || s_proof.Count == 0 ? to : Eject(cc, to);
    }
}
