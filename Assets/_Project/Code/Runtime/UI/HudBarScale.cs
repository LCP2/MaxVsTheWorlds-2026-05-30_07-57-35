using UnityEngine;
using MaxWorlds.Combat;
using MaxWorlds.Player;
using MaxWorlds.Weapons;

namespace MaxWorlds.UI
{
    /// <summary>
    /// MV-1537: how long Max's two top-HUD bars are drawn. Bar LENGTH shows capacity bought, so one unit
    /// of energy/health always spans the same on-screen distance and the bar drains at a constant visual
    /// rate whatever the capacity. A bar's full drawable width W (<see cref="MaxStatusBars.BarWidth"/>)
    /// is the capacity at the TOP level; the frame is W x current / top. Pure and static.
    ///
    /// World 1's RCDA tank never changes size - its <c>p_flw</c> cuts the DRAIN - so its "capacity" is the
    /// tank measured in base-drain units: MaxEnergy / drainFactor(level). Spending the same number of
    /// those units moves the fill the same distance at every level. Primaries with no capacity node
    /// (UNDERTOW) are always full length.
    /// </summary>
    public static class HudBarScale
    {
        /// <summary>The lowest drain factor <see cref="WeaponCatalog.EffectiveDrainPerSecond"/> allows.</summary>
        private const float DrainFloor = 0.2f;

        /// <summary>The share of the base drain the RCDA pays at a CAPACITY level (1 at L0, 0.2 at L8).</summary>
        public static float RcdaDrainFactor(int level) =>
            Mathf.Max(DrainFloor, 1f - WeaponCatalog.DefaultRcdaDepletionRatePerLevel * Mathf.Max(0, level));

        /// <summary>The primary's capacity at a CAPACITY-track level, in the units the bar is drawn in.</summary>
        public static float WeaponCapacity(WeaponCatalog.PrimaryKind kind, int level)
        {
            switch (kind)
            {
                case WeaponCatalog.PrimaryKind.Rcda:
                    return BlasterTuning.MaxEnergy / RcdaDrainFactor(level);
                case WeaponCatalog.PrimaryKind.Lppe:
                case WeaponCatalog.PrimaryKind.Ricochet:
                case WeaponCatalog.PrimaryKind.LightMissile:
                    return WeaponCatalog.EffectiveMaxEnergy(BlasterTuning.MaxEnergy, level,
                        WeaponCatalog.DefaultLppeCapacityPerLevel);
                default:
                    return BlasterTuning.MaxEnergy;
            }
        }

        /// <summary>The primary's CAPACITY level right now, or -1 when it has no capacity node.</summary>
        public static int CapacityLevel(WeaponCatalog.PrimaryKind kind)
        {
            switch (kind)
            {
                case WeaponCatalog.PrimaryKind.Rcda: return WeaponSystemState.TrackLevel(WeaponTrackKind.Capacity);
                case WeaponCatalog.PrimaryKind.Lppe: return WeaponSystemState.LppeTrackLevel(LppeTrackKind.Capacity);
                case WeaponCatalog.PrimaryKind.Ricochet: return WeaponSystemState.RicochetTrackLevel(RicochetTrackKind.Capacity);
                case WeaponCatalog.PrimaryKind.LightMissile: return WeaponSystemState.LightMissileTrackLevel(LightMissileTrackKind.Capacity);
                default: return -1;
            }
        }

        /// <summary>The top CAPACITY level of the primary's own track, or -1 when it has none.</summary>
        public static int CapacityTopLevel(WeaponCatalog.PrimaryKind kind)
        {
            switch (kind)
            {
                case WeaponCatalog.PrimaryKind.Rcda: return WeaponCatalog.MaxLevel(WeaponTrackKind.Capacity);
                case WeaponCatalog.PrimaryKind.Lppe: return WeaponCatalog.MaxLevel(LppeTrackKind.Capacity);
                case WeaponCatalog.PrimaryKind.Ricochet: return 5;
                case WeaponCatalog.PrimaryKind.LightMissile: return WeaponCatalog.MaxLevel(LightMissileTrackKind.Capacity);
                default: return -1;
            }
        }

        /// <summary>Weapon bar frame length as a share of W, for a CAPACITY level (1 = full width).</summary>
        public static float WeaponFrameRatio(WeaponCatalog.PrimaryKind kind, int level)
        {
            int top = CapacityTopLevel(kind);
            if (top < 0) return 1f;
            float topCap = WeaponCapacity(kind, top);
            return topCap > 0f ? Mathf.Clamp01(WeaponCapacity(kind, level) / topCap) : 1f;
        }

        /// <summary>The weapon bar's frame ratio for the equipped primary at its current CAPACITY level.</summary>
        public static float LiveWeaponFrameRatio()
        {
            var kind = WeaponSystemState.ActivePrimary;
            int level = CapacityLevel(kind);
            return level < 0 ? 1f : WeaponFrameRatio(kind, level);
        }

        /// <summary>Health bar frame length as a share of W: current max over the max at the top HEALTH level.</summary>
        public static float HealthFrameRatio(float currentMax, float topMax) =>
            topMax > 0f ? Mathf.Clamp01(currentMax / topMax) : 1f;

        /// <summary>Frame length in ref px for a ratio (never below the pill's two rounded ends).</summary>
        public static float FrameLength(float ratio) =>
            Mathf.Max(2f * MaxStatusBars.CornerRadius, Mathf.Clamp01(ratio) * MaxStatusBars.BarWidth);

        /// <summary>Fill length in ref px: the frame ratio times the tank's own 0..1 reading, over W.</summary>
        public static float FillLength(float frameRatio, float normalized) =>
            Mathf.Clamp01(frameRatio) * Mathf.Clamp01(normalized) * MaxStatusBars.BarWidth;
    }
}
