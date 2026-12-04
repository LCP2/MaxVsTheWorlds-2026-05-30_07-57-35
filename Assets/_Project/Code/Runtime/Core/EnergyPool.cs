using System;
using UnityEngine;

namespace MaxWorlds.Core
{
    /// <summary>
    /// Plain energy/ammo model for the slice gadget (YT-35). Drains while firing,
    /// regenerates after a short idle delay. Pure logic (no MonoBehaviour) so it's
    /// unit-testable; the HUD (YT-30) binds <see cref="Normalized"/> + <see cref="Changed"/>.
    /// </summary>
    public sealed class EnergyPool
    {
        public float Max { get; private set; }
        public float Current { get; private set; }

        /// <summary>Resize the tank to a new capacity (YT-133: the Augmentation harness enlarges it).
        /// Raising it hands the extra straight to Current — a bigger tank you have to earn back is a
        /// worse upgrade than one that just tops you up — while lowering it clamps. Rebuilding the pool
        /// instead would drop the HUD's <see cref="Changed"/> subscription, so we mutate in place.</summary>
        public void Retune(float newMax)
        {
            newMax = Mathf.Max(0f, newMax);
            if (Mathf.Approximately(newMax, Max)) return;
            float headroom = newMax - Max;
            Max = newMax;
            Current = Mathf.Clamp(Current + Mathf.Max(0f, headroom), 0f, Max);
            Changed?.Invoke(Current);
        }

        /// <summary>
        /// Refill rate per second. Settable so the dev tuning panel can retune a live tank without
        /// rebuilding it (YT-105) — rebuilding would reset <see cref="Current"/> mid-fight and lose
        /// the HUD's <see cref="Changed"/> subscription.
        /// </summary>
        public float RegenPerSec
        {
            get => _regenPerSec;
            set => _regenPerSec = Mathf.Max(0f, value);
        }

        /// <summary>MV-1367: while true the tank does not regenerate AND the post-drain regen delay is
        /// held at zero, so regen resumes only <c>regenDelay</c> seconds after this is cleared. Set by a
        /// primary every frame its trigger is held (LIGHT MISSILE), so the gauge visibly drains.</summary>
        public bool RegenSuspended { get; set; }

        /// <summary>MV-1513 BOTTOMLESS: while true every spend succeeds and leaves <see cref="Current"/> untouched.
        /// Per-instance (only the primaries' own pools are ever switched on). Turning it on tops the tank up.</summary>
        public bool Bottomless
        {
            get => _bottomless;
            set
            {
                if (_bottomless == value) return;
                _bottomless = value;
                if (value) Refill();
            }
        }

        private bool _bottomless;
        private float _regenPerSec;
        private readonly float _regenDelay;
        private float _timeSinceDrain;

        /// <summary>Fired whenever Current changes (HUD subscribes).</summary>
        public event Action<float> Changed;

        public float Normalized => Max > 0f ? Current / Max : 0f;

        public EnergyPool(float max, float regenPerSec, float regenDelay)
        {
            Max = Mathf.Max(0f, max);
            _regenPerSec = Mathf.Max(0f, regenPerSec);
            _regenDelay = Mathf.Max(0f, regenDelay);
            Current = Max;
        }

        /// <summary>True if at least <paramref name="cost"/> energy is available.</summary>
        public bool CanSpend(float cost) => _bottomless || Current >= cost;

        /// <summary>Spend energy if available. Returns false (no change) if insufficient.</summary>
        public bool TrySpend(float cost)
        {
            if (cost <= 0f || _bottomless) return true;
            if (Current < cost) return false;
            Current -= cost;
            _timeSinceDrain = 0f;
            Changed?.Invoke(Current);
            return true;
        }

        /// <summary>Top the tank straight back up. Used by dev/filming mode (YT-60) so the stream
        /// can be held indefinitely; nothing in a normal session calls it.</summary>
        public void Refill()
        {
            if (Current >= Max) return;
            Current = Max;
            Changed?.Invoke(Current);
        }

        /// <summary>Advance regen. Call once per frame with deltaTime.</summary>
        public void Tick(float dt)
        {
            if (Current >= Max) return;
            if (RegenSuspended) { _timeSinceDrain = 0f; return; }
            _timeSinceDrain += dt;
            if (_timeSinceDrain < _regenDelay) return;
            float before = Current;
            Current = Mathf.Min(Max, Current + _regenPerSec * dt);
            if (!Mathf.Approximately(before, Current)) Changed?.Invoke(Current);
        }
    }
}
