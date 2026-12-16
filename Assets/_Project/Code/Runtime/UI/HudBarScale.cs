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
                case WeaponCatalog.PrimaryKind.Undertow:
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
                case WeaponCatalog.PrimaryKind.Undertow: return WeaponSystemState.UndertowTrackLevel(UndertowTrackKind.Capacity);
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
                case WeaponCatalog.PrimaryKind.Undertow: return 5;
                case WeaponCatalog.PrimaryKind.LightMissile: return WeaponCatalog.MaxLevel(LightMissileTrackKind.Capacity);
                default: return -1;
            }
        }

        /// <summary>MV-1628: every bar starts at this share of W at upgrade level 0 (was 0.625, MV-1577).</summary>
        public const float StartRatio = 0.25f;

        /// <summary>MV-1577: frame share of W for an upgrade LEVEL: linear from 0.25 (L0) to 1 (top).</summary>
        public static float LevelRatio(int level, int topLevel) =>
            topLevel <= 0 ? StartRatio
                : StartRatio + (1f - StartRatio) * Mathf.Clamp01((float)Mathf.Max(0, level) / topLevel);

        /// <summary>Weapon bar frame length as a share of W, for a CAPACITY level (no track = StartRatio).</summary>
        public static float WeaponFrameRatio(WeaponCatalog.PrimaryKind kind, int level) =>
            LevelRatio(level, CapacityTopLevel(kind));

        /// <summary>The weapon bar's frame ratio for the equipped primary at its current CAPACITY level.</summary>
        public static float LiveWeaponFrameRatio()
        {
            var kind = WeaponSystemState.ActivePrimary;
            return WeaponFrameRatio(kind, Mathf.Max(0, CapacityLevel(kind)));
        }

        /// <summary>Health bar frame length as a share of W, from the e_hp level and its top level.</summary>
        public static float HealthFrameRatio(int level, int topLevel) => LevelRatio(level, topLevel);

        /// <summary>Health frame ratio for the live e_hp level.</summary>
        public static float LiveHealthFrameRatio() =>
            LevelRatio(RigState.Level(PlayerHealth.HealthNodeId), RigBoard.MaxLevel(PlayerHealth.HealthNodeId));

        /// <summary>Frame length in ref px for a ratio (never below the pill's two rounded ends).</summary>
        public static float FrameLength(float ratio) =>
            Mathf.Max(2f * MaxStatusBars.CornerRadius, Mathf.Clamp01(ratio) * MaxStatusBars.BarWidth);

        /// <summary>Fill length in ref px: the frame ratio times the tank's own 0..1 reading, over W.</summary>
        public static float FillLength(float frameRatio, float normalized) =>
            Mathf.Clamp01(frameRatio) * Mathf.Clamp01(normalized) * MaxStatusBars.BarWidth;
    }
}
