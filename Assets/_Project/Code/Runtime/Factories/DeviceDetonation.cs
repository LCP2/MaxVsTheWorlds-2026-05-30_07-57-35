using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Enemies;

namespace MaxWorlds.Factories
{
    /// <summary>
    /// MV-1681: the shared detonation fuse for every pylon-fed device (shed, replicator, cradle).
    /// While any pylon feeds a device it is immune (the device's own TakeDamage refuses). When the last
    /// feeding pylon dies, <see cref="Tick"/> starts a committed fuse: the device flashes for
    /// <see cref="FlashSeconds"/>, then a <see cref="BlastRadius"/> blast kills every robot in range (never
    /// Max, pylons, canisters or cover) and <see cref="Tick"/> returns true once so the device can die
    /// through its own existing destroyed path. A device with no pylons configured never starts a fuse.
    /// </summary>
    public sealed class DeviceDetonation
    {
        public const float FlashSeconds = 1.0f;
        public const float BlastRadius = 4.0f;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private float _elapsed;
        private Renderer[] _flashRenderers;
        private MaterialPropertyBlock _mpb;

        /// <summary>True from the moment the last pylon died until the device is gone. Committed: a Welder
        /// reviving a pylon mid-fuse does not cancel it.</summary>
        public bool Started { get; private set; }

        /// <summary>True once the blast has fired - the device's death came from detonation, so it fires no
        /// death-throes surge ("a destroyed device makes nothing more").</summary>
        public bool Detonated { get; private set; }

        /// <summary>Advance the fuse. Returns true exactly once, on the tick the fuse completes (the blast
        /// has already killed the robots in range); the caller then kills the device.</summary>
        public bool Tick(float dt, string id, bool alive, Transform body)
        {
            if (!alive || Detonated) return false;

            if (!Started)
            {
                if (Pylon.TotalFeedersOf(id) <= 0 || Pylon.LiveFeedersOf(id) > 0) return false;
                if (!Pylon.AllSparksArrived(id)) return false;   // MV-1687: the 1 s flash starts when the death spark reaches the device
                Started = true;
                _elapsed = 0f;
                _flashRenderers = CollectRenderers(body);
                _mpb = new MaterialPropertyBlock();
            }

            _elapsed += dt;
            if (_elapsed < FlashSeconds)
            {
                ApplyFlash(Mathf.PingPong(_elapsed * 6f, 1f));
                return false;
            }

            ApplyFlash(0f);
            Blast(body.position);
            Detonated = true;
            return true;
        }

        private static Renderer[] CollectRenderers(Transform body)
        {
            var list = new List<Renderer>();
            foreach (Renderer r in body.GetComponentsInChildren<Renderer>(false))
            {
                if (r == null || r is LineRenderer || r is ParticleSystemRenderer) continue;
                if (r.GetComponentInParent<RobotEnemy>() != null) continue;
                list.Add(r);
            }
            return list.ToArray();
        }

        private void ApplyFlash(float t)
        {
            if (_flashRenderers == null) return;
            Color flash = Color.Lerp(new Color(1f, 0.15f, 0.1f), Color.white, t) * (1f + 2f * t);
            for (int i = 0; i < _flashRenderers.Length; i++)
            {
                Renderer r = _flashRenderers[i];
                if (r == null) continue;
                if (t <= 0f) { r.SetPropertyBlock(null); continue; }
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(EmissionColorId, flash);
                _mpb.SetColor(BaseColorId, Color.Lerp(Color.white, flash, 0.5f));
                r.SetPropertyBlock(_mpb);
            }
        }

        /// <summary>Kills every live robot within <see cref="BlastRadius"/> of <paramref name="centre"/> (flat
        /// distance). Robots only: Max, pylons, canisters and cover are never touched. No loot - a blast is not
        /// a farming tool.</summary>
        public static int Blast(Vector3 centre)
        {
            var victims = new List<RobotEnemy>();
            IReadOnlyCollection<RobotEnemy> all = RobotEnemy.All;
            foreach (RobotEnemy e in all)
            {
                if (e == null || !e.IsAlive) continue;
                Vector3 d = e.transform.position - centre; d.y = 0f;
                if (d.sqrMagnitude <= BlastRadius * BlastRadius) victims.Add(e);
            }
            for (int i = 0; i < victims.Count; i++) victims[i].KillWithoutDrops();
            return victims.Count;
        }
    }
}
