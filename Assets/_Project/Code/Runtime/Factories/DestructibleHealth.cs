using System;
using UnityEngine;

namespace MaxWorlds.Factories
{
    /// <summary>
    /// Plain health model for a destructible structure (the Mower Hutch factory, YT-37).
    /// Pure logic (no MonoBehaviour) so damage accumulation and the destroy-once semantics
    /// are unit-testable; the factory's health bar binds <see cref="Normalized"/> +
    /// <see cref="Changed"/>, and it fires <see cref="Destroyed"/> exactly once at 0 HP.
    /// </summary>
    public sealed class DestructibleHealth
    {
        public float Max { get; private set; }
        public float Current { get; private set; }
        public bool IsAlive => Current > 0f;
        public float Normalized => Max > 0f ? Current / Max : 0f;

        /// <summary>Fired on any HP change. Arg = current HP.</summary>
        public event Action<float> Changed;

        /// <summary>Fired once, the moment HP reaches zero.</summary>
        public event Action Destroyed;

        public DestructibleHealth(float max)
        {
            Max = Mathf.Max(1f, max);
            Current = Max;
        }

        /// <summary>
        /// Change the ceiling live (YT-126, the Settings-panel durability sliders). Raising it gives
        /// headroom rather than a heal — Current is left where it was, so a factory the player has
        /// already dented stays dented but now needs more to finish. Lowering it clamps Current down
        /// so the bar can never read past full. Same semantics as PlayerHealth.RefreshMax.
        /// </summary>
        public void Retune(float newMax)
        {
            newMax = Mathf.Max(1f, newMax);
            if (Mathf.Approximately(newMax, Max)) return;
            Max = newMax;
            if (Current > Max) Current = Max;
            Changed?.Invoke(Current);
        }

        /// <summary>MV-1662: sets a new ceiling AND fills to it - for a structure's area-threat scaling at build time
        /// (a fresh device is undamaged), unlike <see cref="Retune"/>, which keeps the damage already taken.</summary>
        public void ResetMax(float newMax)
        {
            Max = Mathf.Max(1f, newMax);
            Current = Max;
            Changed?.Invoke(Current);
        }

        /// <summary>Apply damage. Returns true only on the hit that destroys it.</summary>
        public bool TakeDamage(float amount)
        {
            if (!IsAlive || amount <= 0f) return false;
            Current = Mathf.Max(0f, Current - amount);
            Changed?.Invoke(Current);
            if (Current <= 0f)
            {
                Destroyed?.Invoke();
                return true;
            }
            return false;
        }

        /// <summary>Restore HP toward the ceiling (MV-398: sentinel passive regen). Never revives —
        /// once destroyed, <see cref="IsAlive"/> is false for good, same one-shot semantics as
        /// <see cref="TakeDamage"/> — and never overfills past <see cref="Max"/>.</summary>
        public void Heal(float amount)
        {
            if (!IsAlive || amount <= 0f) return;
            Current = Mathf.Min(Max, Current + amount);
            Changed?.Invoke(Current);
        }

        /// <summary>MV-1311: brings a destroyed structure back to full health — the one deliberate break
        /// from <see cref="Heal"/>'s own one-shot-destroyed rule, used only by a Welder's completed pylon
        /// rebuild channel (<see cref="MaxWorlds.Enemies.RobotEnemy"/>'s own <c>TickWelderPylonRebuild</c>).
        /// Re-arms <see cref="Destroyed"/> to fire again on a future death — a rebuilt structure that dies
        /// again is a fresh destruction, not a replay of the old one.</summary>
        public void Revive()
        {
            if (IsAlive) return;
            Current = Max;
            Changed?.Invoke(Current);
        }

        /// <summary>MV-776: reaches zero HP with no <see cref="Destroyed"/> event — a checkpoint restore
        /// re-applying history a run already earned, not a live kill that should re-trigger whatever a
        /// subscriber wires to that event (loot, HUD signal, VFX). One-shot, same as
        /// <see cref="TakeDamage"/>: a no-op once already destroyed.</summary>
        public void SilentlyDestroy()
        {
            if (!IsAlive) return;
            Current = 0f;
            Changed?.Invoke(Current);
        }
    }
}
