using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Enemies
{
    /// <summary>
    /// MV-1661 (Lee's 2026-12-20 difficulty review): robot health and damage scale PER AREA with Max's modelled
    /// power, plus a challenge ramp, in every world. Replaces the time-based Invasion Level's robot toughening
    /// (<see cref="DifficultyDirector.ToughnessMultiplier"/> no longer scales robots; spawn speed still does).
    ///
    /// The rule: at the Max the economy expects in area n, every robot takes its area-1 time-to-kill x ramp(n),
    /// and Max's time-to-die under the same robot fire is his area-1 value / ramp(n). So
    /// <c>healthMult(n) = power(n)/power(1) x ramp(n)</c> and <c>damageMult(n) = effHealth(n)/effHealth(1) x damageRamp(n)</c>,
    /// with <c>healthRamp(n) = lerp(1, threatRampEnd, ...)</c> and a separate <c>damageRamp(n) = lerp(1, threatDamageRampEnd, ...)</c> (default 1.0: Lee 2026-12-20 - MV-1658's faster fast tier already raised contact danger, so damage only keeps pace with Max's effective health). power / effHealth come from
    /// <see cref="MaxPowerModel"/> at the RIG levels <see cref="WorldEconomyModel"/>'s cumulative Parts buy by area n.
    /// <c>rampEnd</c> is <c>dials.threatRampEnd</c> (default 1.5) or the live <see cref="DevTuning.ThreatRampEnd"/>.
    ///
    /// A robot takes the multiplier of the area it BELONGS to (a pre-placed next-area garrison member takes its own
    /// area's, not the area Max stands in). Bosses are out of scope. The power curves are cached per world; the
    /// ramp is evaluated live so the dial retunes mid-run.
    /// </summary>
    public static class AreaThreat
    {
        private sealed class Curve
        {
            public int AreaCount;
            public float AuthoredRampEnd = 1.5f;
            public float AuthoredDamageRampEnd = 1f;
            public float[] Power;        // 1-based, single-target dps at the expected rig of each area
            public float[] EffHealth;    // 1-based
        }

        private static readonly Dictionary<int, Curve> s_cache = new Dictionary<int, Curve>();

        /// <summary>Drops every cached curve (test isolation, or after retuning prices/economy at runtime).</summary>
        public static void ResetCache() => s_cache.Clear();

        private static Curve CurveFor(int worldIndex)
        {
            if (s_cache.TryGetValue(worldIndex, out Curve cached)) return cached;
            Curve curve = Build(worldIndex);
            s_cache[worldIndex] = curve;
            return curve;
        }

        private static Curve Build(int worldIndex)
        {
            if (worldIndex < 0 || worldIndex >= WorldCatalog.Count) return null;
            WorldDefinition row = WorldCatalog.Get(worldIndex);
            WorldConfig cfg = WorldLibrary.Load(row.ConfigKey);
            if (cfg?.dials == null || cfg.dials.areaCount < 1) return null;

            RigBoard.Selection live = RigBoard.CaptureSelection();
            try
            {
                WorldEconomyModel economy = WorldEconomyModel.Compute(worldIndex);
                MaxPowerModel.BoardLevels(worldIndex, out string[] ids, out int[] start, out int[] max);
                int n = cfg.dials.areaCount;
                var curve = new Curve
                {
                    AreaCount = n,
                    AuthoredRampEnd = cfg.dials.threatRampEnd,
                    AuthoredDamageRampEnd = cfg.dials.threatDamageRampEnd,
                    Power = new float[n + 1],
                    EffHealth = new float[n + 1],
                };
                for (int a = 1; a <= n; a++)
                {
                    float u = economy.FullUpgradeCost > 0f ? Mathf.Clamp01(economy.CumulativeThrough(a) / economy.FullUpgradeCost) : 0f;
                    Dictionary<string, int> levels = MaxPowerModel.LevelsAt(ids, start, max, u);
                    curve.Power[a] = MaxPowerModel.DamagePerSecond(worldIndex, levels);
                    curve.EffHealth[a] = MaxPowerModel.EffectiveHealth(worldIndex, levels);
                }
                return curve;
            }
            finally { RigBoard.RestoreSelection(live); }
        }

        private static int ClampArea(Curve c, int area) => Mathf.Clamp(area, 1, c.AreaCount);

        /// <summary>The live ramp ceiling for <paramref name="worldIndex"/> (dial or DevTuning override); 1 for an unknown world.</summary>
        public static float RampEnd(int worldIndex)
        {
            Curve c = CurveFor(worldIndex);
            return c == null ? 1f : DevTuning.Or(DevTuning.ThreatRampEnd, c.AuthoredRampEnd);
        }

        /// <summary>healthRamp(n) = lerp(1, threatRampEnd, (n-1)/(areaCount-1)).</summary>
        public static float Ramp(int worldIndex, int area)
        {
            Curve c = CurveFor(worldIndex);
            if (c == null || c.AreaCount < 2) return 1f;
            float t = (ClampArea(c, area) - 1f) / (c.AreaCount - 1f);
            return Mathf.Lerp(1f, DevTuning.Or(DevTuning.ThreatRampEnd, c.AuthoredRampEnd), t);
        }

        /// <summary>damageRamp(n) = lerp(1, threatDamageRampEnd, (n-1)/(areaCount-1)); default ceiling 1.0 (no ramp).</summary>
        public static float DamageRamp(int worldIndex, int area)
        {
            Curve c = CurveFor(worldIndex);
            if (c == null || c.AreaCount < 2) return 1f;
            float t = (ClampArea(c, area) - 1f) / (c.AreaCount - 1f);
            return Mathf.Lerp(1f, DevTuning.Or(DevTuning.ThreatDamageRampEnd, c.AuthoredDamageRampEnd), t);
        }

        /// <summary>power(n) / power(1): how much more damage Max deals at area n than at area 1 (1 for an unknown world).</summary>
        public static float PowerRatio(int worldIndex, int area)
        {
            Curve c = CurveFor(worldIndex);
            if (c == null || c.Power[1] <= 0f) return 1f;
            return c.Power[ClampArea(c, area)] / c.Power[1];
        }

        /// <summary>effHealth(n) / effHealth(1): how much sturdier Max is at area n than at area 1.</summary>
        public static float EffectiveHealthRatio(int worldIndex, int area)
        {
            Curve c = CurveFor(worldIndex);
            if (c == null || c.EffHealth[1] <= 0f) return 1f;
            return c.EffHealth[ClampArea(c, area)] / c.EffHealth[1];
        }

        public static float HealthMultiplier(int worldIndex, int area) => PowerRatio(worldIndex, area) * Ramp(worldIndex, area);

        public static float DamageMultiplier(int worldIndex, int area) => EffectiveHealthRatio(worldIndex, area) * DamageRamp(worldIndex, area);

        /// <summary>Max's modelled single-target dps at area <paramref name="area"/> (0 for an unknown world) - for logging/tests.</summary>
        public static float PowerAt(int worldIndex, int area)
        {
            Curve c = CurveFor(worldIndex);
            return c == null ? 0f : c.Power[ClampArea(c, area)];
        }

        /// <summary>Max's modelled effective health at area <paramref name="area"/> (0 for an unknown world).</summary>
        public static float EffectiveHealthAt(int worldIndex, int area)
        {
            Curve c = CurveFor(worldIndex);
            return c == null ? 0f : c.EffHealth[ClampArea(c, area)];
        }

        /// <summary>The robot's archetype with its health scaled by the area's health multiplier and its contact/touch
        /// damage by the area's damage multiplier. <paramref name="area"/> 0 (unstamped) reads as area 1.</summary>
        public static EnemyArchetype Apply(EnemyArchetype archetype, WorldConfig cfg, int worldIndex, int area) =>
            cfg == null ? archetype   // legacy path with no world config: nothing to scale against
                : archetype.Scaled(HealthMultiplier(worldIndex, area), DamageMultiplier(worldIndex, area));
    }
}
