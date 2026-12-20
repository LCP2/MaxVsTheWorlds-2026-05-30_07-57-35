using System;
using System.Collections.Generic;
using UnityEngine;

namespace MaxWorlds.Pickups
{
    /// <summary>MV-1510: the four timed one-off power-ups a destroyed robot-source machine drops.</summary>
    public enum BoosterKind
    {
        Overshield,
        EmpPulse,
        Overdrive,
        Bottomless,
    }

    /// <summary>
    /// MV-1510: the ONE active booster - pure static state (EditMode-testable, same idiom as
    /// <c>AnimSequence</c>). One at a time: collecting a booster replaces the current one and restarts
    /// the timer. <see cref="Duration"/> is one shared 30 s for every kind. The ACTIVE one ends on death, world
    /// change and run end (<see cref="BoosterDirector"/> calls <see cref="ClearActive"/>); HELD counts persist (MV-1581).
    /// Also owns the deterministic drop cycle Overshield -> EmpPulse -> Overdrive -> Bottomless, which
    /// SKIPS any kind whose effect is not implemented yet (each kind registers itself via
    /// <see cref="Register"/>), so no pickup ever does nothing.
    /// </summary>
    public static class BoosterState
    {
        /// <summary>The standard booster length, seconds (Lee, 2026-12-04).</summary>
        public const float Duration = 30f;

        /// <summary>The last seconds in which the HUD icon and Max's plating flash/flicker.</summary>
        public const float WarningSeconds = 5f;

        private static readonly HashSet<BoosterKind> Implemented = new HashSet<BoosterKind> { BoosterKind.Overshield, BoosterKind.EmpPulse, BoosterKind.Overdrive, BoosterKind.Bottomless };
        private static int _cycleIndex;

        public static BoosterKind? Active { get; private set; }
        public static float Remaining { get; private set; }

        public static bool IsActive(BoosterKind kind) => Active.HasValue && Active.Value == kind;

        /// <summary>Raised when a booster is collected (kind) - effects/HUD may react.</summary>
        public static event Action<BoosterKind> Collected;

        /// <summary>Raised when OVERSHIELD swallows a hit (world point of the hit) - drives the gold spark burst.</summary>
        public static event Action<Vector3> OvershieldBlocked;

        /// <summary>MV-1526: raised with the pickup's world point when one is banked - the tray flies a ghost glyph from it.</summary>
        public static event Action<BoosterKind, Vector3> PickedUp;

        public static void ReportPickedUp(BoosterKind kind, Vector3 point) => PickedUp?.Invoke(kind, point);

        public static void ReportBlockedHit(Vector3 point) => OvershieldBlocked?.Invoke(point);

        /// <summary>Marks a kind's effect as implemented so the drop cycle may offer it.</summary>
        /// <summary>MV-1512: OVERDRIVE's primary-weapon damage factor - 2 while active, else 1.</summary>
        public const float OverdriveDamageMultiplier = 2f;

        /// <summary>MV-1512: OVERDRIVE's fire-rate factor (x1.5).</summary>
        public const float OverdriveRateMultiplier = 1.5f;

        public static float PrimaryDamageMultiplier => IsActive(BoosterKind.Overdrive) ? OverdriveDamageMultiplier : 1f;

        /// <summary>1/1.5 while OVERDRIVE is active, else 1 - multiply a primary's fire interval by it.</summary>
        public static float PrimaryFireIntervalMultiplier => IsActive(BoosterKind.Overdrive) ? 1f / OverdriveRateMultiplier : 1f;

        public static void Register(BoosterKind kind) => Implemented.Add(kind);

        /// <summary>MV-1526: the most of one kind Max can hold (5, MV-1585); extras stay on the ground.</summary>
        public const int MaxHeld = 5;   // MV-1585: was 3

        private static readonly int[] HeldCounts = new int[Enum.GetValues(typeof(BoosterKind)).Length];

        /// <summary>MV-1526: how many of <paramref name="kind"/> Max is holding (0..<see cref="MaxHeld"/>).</summary>
        public static int Held(BoosterKind kind) => HeldCounts[(int)kind];

        /// <summary>MV-1526: raised when a booster STARTS running (kind) - effects react to this, not to pickup.</summary>
        public static event Action<BoosterKind> Activated;

        /// <summary>MV-1526: adds one to the held count. False at <see cref="MaxHeld"/> - the pickup is not consumed.</summary>
        public static bool Collect(BoosterKind kind)
        {
            if (HeldCounts[(int)kind] >= MaxHeld) return false;
            HeldCounts[(int)kind]++;
            HeldChanged?.Invoke();
            Collected?.Invoke(kind);
            return true;
        }

        /// <summary>MV-1610: <see cref="Use"/> would succeed right now.</summary>
        public static bool CanUse(BoosterKind kind) => !Active.HasValue && HeldCounts[(int)kind] > 0;

        /// <summary>MV-1526: true only if one is held AND nothing is running; spends it and runs it for <see cref="Duration"/>.</summary>
        public static bool Use(BoosterKind kind)
        {
            if (Active.HasValue || HeldCounts[(int)kind] <= 0) return false;
            HeldCounts[(int)kind]--;
            Active = kind;
            Remaining = DurationOf(kind);
            HeldChanged?.Invoke();
            Activated?.Invoke(kind);
            return true;
        }

        /// <summary>MV-1664: run length per kind - EMP PULSE is the 10 s world-wide silence, every other kind keeps <see cref="Duration"/>.</summary>
        public static float DurationOf(BoosterKind kind) => kind == BoosterKind.EmpPulse ? EmpPulse.SilenceSeconds : Duration;

        public static void Tick(float dt)
        {
            if (!Active.HasValue) return;
            Remaining -= dt;
            if (Remaining <= 0f) { Active = null; Remaining = 0f; }   // expiry keeps what Max still holds
        }

        /// <summary>Stops the running booster only; what Max holds survives (scene/world loads - MV-1526).</summary>
        public static void ClearActive()
        {
            Active = null;
            Remaining = 0f;
        }

        /// <summary>Stops the running booster AND empties every held count. MV-1581: NO runtime path calls this any more
        /// (death, menu and world change use <see cref="ClearActive"/>; held counts persist with the save slot) - it is
        /// the full reset for tests and for a process with no slot to restore from.</summary>
        public static void Clear()
        {
            Active = null;
            Remaining = 0f;
            Array.Clear(HeldCounts, 0, HeldCounts.Length);
            HeldChanged?.Invoke();
        }

        /// <summary>MV-1581: raised whenever a held count changes (collect, use, restore) - the director persists it.</summary>
        public static event Action HeldChanged;

        /// <summary>MV-1581: the held counts in <see cref="BoosterKind"/> order, for the save slot.</summary>
        public static int[] SnapshotHeld() => (int[])HeldCounts.Clone();

        /// <summary>MV-1581: replaces every held count from a save (null/short = 0s), clamped to 0..<see cref="MaxHeld"/>.
        /// Does not touch the active booster and does not raise <see cref="HeldChanged"/> (a load is not a change to persist).</summary>
        public static void RestoreHeld(int[] counts)
        {
            for (int i = 0; i < HeldCounts.Length; i++)
                HeldCounts[i] = counts != null && i < counts.Length ? Mathf.Clamp(counts[i], 0, MaxHeld) : 0;
        }

        /// <summary>The kind the next machine drop carries - advances the cycle, skipping unimplemented kinds.</summary>
        public static BoosterKind NextDropKind()
        {
            for (int i = 0; i < DropSequence.Length; i++)
            {
                BoosterKind kind = DropSequence[_cycleIndex % DropSequence.Length];
                _cycleIndex++;
                if (Implemented.Contains(kind)) return kind;
            }
            return BoosterKind.Overshield;
        }

        /// <summary>MV-1634 (Lee, 2026-12-14): the fixed 10-slot drop order - Bottomless 4, Overdrive 3, EMP 2, Overshield 1,
        /// spread out. Deterministic, so a checkpoint restore or rebuild assigns the same kinds.</summary>
        private static readonly BoosterKind[] DropSequence =
        {
            BoosterKind.Bottomless, BoosterKind.Overdrive, BoosterKind.EmpPulse, BoosterKind.Bottomless, BoosterKind.Overdrive,
            BoosterKind.Bottomless, BoosterKind.Overshield, BoosterKind.EmpPulse, BoosterKind.Overdrive, BoosterKind.Bottomless,
        };

        /// <summary>Restart the per-world drop cycle (world change / run end).</summary>
        public static void ResetCycle() => _cycleIndex = 0;

        /// <summary>Remaining/Duration, 0..1.</summary>
        public static float Fraction => Mathf.Clamp01(Remaining / (Active.HasValue ? DurationOf(Active.Value) : Duration));

        public static Color ColorOf(BoosterKind kind)
        {
            switch (kind)
            {
                case BoosterKind.EmpPulse: return new Color(0.239f, 0.663f, 1f);     // #3DA9FF
                case BoosterKind.Overdrive: return new Color(1f, 0.227f, 0.102f);    // #FF3A1A
                case BoosterKind.Bottomless: return new Color(0.624f, 0.965f, 1f);   // #9FF6FF
                default: return new Color(1f, 0.784f, 0.239f);                       // #FFC83D
            }
        }

        /// <summary>MV-1554: true when the kind's glyph is a drawn sprite (<c>HudTextures.Infinity</c>) rather than text.</summary>
        public static bool UsesSprite(BoosterKind kind) => kind == BoosterKind.Bottomless;

        public static string GlyphOf(BoosterKind kind)
        {
            switch (kind)
            {
                case BoosterKind.EmpPulse: return "E";
                case BoosterKind.Overdrive: return "O";
                case BoosterKind.Bottomless: return "";   // MV-1554: drawn as a sprite (see UsesSprite) - no font has U+221E on device
                default: return "S";
            }
        }
    }
}
