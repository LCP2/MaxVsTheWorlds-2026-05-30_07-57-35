using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Enemies
{
    /// <summary>
    /// MV-1661 / MV-1678: robot and device toughness is SECONDS-TO-KILL at the average (even-spread) Max at the RIG levels
    /// <see cref="WorldEconomyModel"/>'s cumulative Parts buy by the end of the robot's area, capped by a share of his tank:
    /// <c>HP(class, n) = primaryDps(n) x min(ttk(class, n), cap(class) x tankSeconds(n))</c>, ttk linear from area 1 to the last
    /// area (<see cref="WorldDials.toughnessTtk"/>). Tank size never drives toughness. This replaces the MV-1671 loadout share and the
    /// MV-1661 power-ratio x ramp health multiplier and every authored / overridden max health. Damage
    /// (<see cref="DamageMultiplier"/>) is unchanged: it tracks Max's effective health and
    /// <c>threatDamageRampEnd</c>. Bosses are out of scope. Curves are cached per world; shares are read live.
    /// </summary>
    public static class AreaThreat
    {
        private sealed class Curve
        {
            public int AreaCount;
            public float AuthoredDamageRampEnd = 1f;
            public float[] Power;        // 1-based, single-target dps at the expected rig of each area
            public float[] PrimaryPower; // 1-based, MV-1673 primary-only single-target dps
            public float[] RobotPrimaryPower; // 1-based, MV-1689 primary dps robot classes are sized to (damage-first or even-spread per world)
            public float[] TankSeconds;  // 1-based, MV-1678 seconds of primary fire in one full tank at the expected rig
            public ToughnessTtk Ttk;
            public DeviceProduction Production;   // MV-1683
            public float[] EffHealth;   // 1-based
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
                WorldEconomyModel economy = WorldEconomyModel.Compute(worldIndex, toughnessBasis: true);   // MV-1704: World 1 robot toughness stays on its pre-MV-1704 basis
                MaxPowerModel.BoardLevels(worldIndex, out string[] ids, out int[] start, out int[] max);
                int n = cfg.dials.areaCount;
                var curve = new Curve
                {
                    AreaCount = n,
                    AuthoredDamageRampEnd = cfg.dials.threatDamageRampEnd,
                    Power = new float[n + 1],
                    PrimaryPower = new float[n + 1],
                    RobotPrimaryPower = new float[n + 1],
                    TankSeconds = new float[n + 1],
                    Ttk = cfg.dials.toughnessTtk ?? (cfg.dials.toughnessTtk = new ToughnessTtk()),
                    Production = cfg.dials.deviceProduction ?? (cfg.dials.deviceProduction = new DeviceProduction()),
                    EffHealth = new float[n + 1],
                };
                bool damageFirst = string.Equals(cfg.dials.toughnessPowerModel, WorldDials.DamageFirstModel, System.StringComparison.OrdinalIgnoreCase);
                int dmgIdx = System.Array.IndexOf(ids, "p_dmg");
                for (int a = 1; a <= n; a++)
                {
                    float u = economy.FullUpgradeCost > 0f ? Mathf.Clamp01(economy.CumulativeThrough(a) / economy.FullUpgradeCost) : 0f;
                    Dictionary<string, int> levels = MaxPowerModel.LevelsAt(ids, start, max, u);
                    curve.Power[a] = MaxPowerModel.DamagePerSecond(worldIndex, levels);
                    curve.PrimaryPower[a] = MaxPowerModel.PrimaryDamagePerSecond(worldIndex, levels);
                    curve.TankSeconds[a] = MaxPowerModel.TankSeconds(worldIndex, levels);
                    curve.RobotPrimaryPower[a] = curve.PrimaryPower[a];
                    if (damageFirst && dmgIdx >= 0)
                    {
                        // MV-1689: every Part banked by the end of area a goes into p_dmg first, in level order at its real prices.
                        var df = new Dictionary<string, int>(ids.Length);
                        for (int i = 0; i < ids.Length; i++) df[ids[i]] = start[i];
                        float budget = economy.CumulativeThrough(a);
                        int lv = start[dmgIdx];
                        if (lv == 0 && max[dmgIdx] >= 1 && budget >= CellSpend.UnlockCostFor("p_dmg")) { budget -= CellSpend.UnlockCostFor("p_dmg"); lv = 1; }
                        while (lv >= 1 && lv < max[dmgIdx] && budget >= CellSpend.UpgradeCostFor("p_dmg", lv)) { budget -= CellSpend.UpgradeCostFor("p_dmg", lv); lv++; }
                        df["p_dmg"] = lv;
                        curve.RobotPrimaryPower[a] = MaxPowerModel.PrimaryDamagePerSecond(worldIndex, df);
                    }
                    curve.EffHealth[a] = MaxPowerModel.EffectiveHealth(worldIndex, levels);
                }
                return curve;
            }
            finally { RigBoard.RestoreSelection(live); }
        }

        private static int ClampArea(Curve c, int area) => Mathf.Clamp(area, 1, c.AreaCount);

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

        /// <summary>The world's live toughness dial (the cached config's own object, so a test or tool can retune it).</summary>
        public static ToughnessTtk TtkFor(int worldIndex) => CurveFor(worldIndex)?.Ttk;

        /// <summary>MV-1683: the world's device production table and its area count (null / 0 for an unknown world).</summary>
        public static DeviceProduction ProductionFor(int worldIndex, out int areaCount)
        {
            Curve c = CurveFor(worldIndex);
            areaCount = c?.AreaCount ?? 0;
            return c?.Production;
        }

        /// <summary>Seconds of continuous primary fire one full tank gives Max at the end of <paramref name="area"/> (0 for an unknown world).</summary>
        public static float TankSecondsAt(int worldIndex, int area)
        {
            Curve c = CurveFor(worldIndex);
            return c == null ? 0f : c.TankSeconds[ClampArea(c, area)];
        }

        /// <summary>Seconds-to-kill a <paramref name="cls"/> is built for in <paramref name="area"/>, after the tank cap: the class's
        /// ttk (linear from area 1 to the last area) limited to cap x tank seconds.</summary>
        public static float SecondsToKill(int worldIndex, int area, ToughnessClass cls)
        {
            Curve c = CurveFor(worldIndex);
            if (c == null) return 0f;
            float[] d = c.Ttk.For(cls);
            float t = c.AreaCount < 2 ? 0f : (ClampArea(c, area) - 1f) / (c.AreaCount - 1f);
            return Mathf.Min(Mathf.Lerp(d[0], d[1], t), d[2] * c.TankSeconds[ClampArea(c, area)]);
        }

        /// <summary>MV-1678: max HP of a <paramref name="cls"/> in <paramref name="area"/> = primary dps x seconds-to-kill; 0 when the
        /// world is unknown (callers keep their authored health then). Area 0 (unstamped) reads as area 1.</summary>
        public static float TargetHealth(int worldIndex, int area, ToughnessClass cls)
        {
            Curve c = CurveFor(worldIndex);
            if (c == null) return 0f;
            bool robot = cls == ToughnessClass.Small || cls == ToughnessClass.Medium || cls == ToughnessClass.Heavy
                         || cls == ToughnessClass.Brute || cls == ToughnessClass.Breaker;
            float dps = robot ? c.RobotPrimaryPower[ClampArea(c, area)] : c.PrimaryPower[ClampArea(c, area)];
            return dps * SecondsToKill(worldIndex, area, cls);
        }

        /// <summary>MV-1689: the primary dps robot classes are sized to at the end of <paramref name="area"/> - the damage-first curve
        /// when the world's <c>toughnessPowerModel</c> is "damageFirst", else the even-spread <see cref="PrimaryPowerAt"/>.</summary>
        public static float RobotPrimaryPowerAt(int worldIndex, int area)
        {
            Curve c = CurveFor(worldIndex);
            return c == null ? 0f : c.RobotPrimaryPower[ClampArea(c, area)];
        }

        public static ToughnessClass ClassOf(EnemyKind kind)
        {
            switch (kind)
            {
                case EnemyKind.Bruiser: case EnemyKind.Orbital: case EnemyKind.Jammer:
                case EnemyKind.Projector: case EnemyKind.ArcStriker: case EnemyKind.Tractor:
                    return ToughnessClass.Medium;
                case EnemyKind.Heavy: case EnemyKind.Charger: return ToughnessClass.Heavy;
                case EnemyKind.Brute: return ToughnessClass.Brute;
                case EnemyKind.Breaker: case EnemyKind.Dreadnought: return ToughnessClass.Breaker;
                default: return ToughnessClass.Small;
            }
        }

        /// <summary>MV-1673: Max's modelled PRIMARY single-target dps at the end of <paramref name="area"/> (0 for an unknown world).</summary>
        public static float PrimaryPowerAt(int worldIndex, int area)
        {
            Curve c = CurveFor(worldIndex);
            return c == null ? 0f : c.PrimaryPower[ClampArea(c, area)];
        }

        /// <summary>MV-1673: a sentinel's damage per shot at Damage level <paramref name="damageLevel"/> in <paramref name="area"/>:
        /// share(level) x Max's modelled primary dps there x the sentinel's fire interval. Falls back to the flat
        /// <see cref="AbilityTuning.SentinelDamagePerShot"/> when the world has no model.</summary>
        public static float SentinelDamagePerShot(int worldIndex, int area, int damageLevel)
        {
            float dps = PrimaryPowerAt(worldIndex, area);
            if (dps <= 0f)
                return AbilityTuning.SentinelDamagePerShot(damageLevel, AbilityTuning.DefaultSentinelBaseDamage, AbilityTuning.DefaultSentinelDamagePerLevel);
            return AbilityTuning.SentinelDamageShare(damageLevel) * dps * AbilityTuning.DefaultSentinelFireInterval;
        }

        /// <summary>MV-1673: the world and area being played now (world 0, area 1 with no director, e.g. a bare test scene).</summary>
        public static void ResolvePlayed(ref AreaAccumulationDirector cached, out int worldIndex, out int area)
        {
            if (cached == null) cached = Object.FindFirstObjectByType<AreaAccumulationDirector>();
            worldIndex = cached != null ? cached.ActiveWorldIndex : 0;
            area = cached != null ? Mathf.Max(1, cached.CurrentArea) : 1;
        }

        /// <summary>MV-1673: a sentinel's max HP at Health level <paramref name="hpLevel"/> in <paramref name="area"/>:
        /// the flat (120 + 30 x level) scaled by the area's <see cref="DamageMultiplier"/>.</summary>
        public static float SentinelMaxHp(int worldIndex, int area, int hpLevel) =>
            AbilityTuning.SentinelMaxHp(hpLevel, AbilityTuning.DefaultSentinelBaseHp, AbilityTuning.DefaultSentinelHpPerLevel)
            * DamageMultiplier(worldIndex, area);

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

        /// <summary>The robot's archetype with its max health SET to its class's share of Max's full loadout (MV-1671 - authored,
        /// override and Settings-multiplied health are all replaced) and its contact/touch damage scaled by the area's damage
        /// multiplier. <paramref name="area"/> 0 (unstamped) reads as area 1.</summary>
        public static EnemyArchetype Apply(EnemyArchetype archetype, WorldConfig cfg, int worldIndex, int area)
        {
            if (cfg == null) return archetype;   // legacy path with no world config: nothing to scale against
            float target = TargetHealth(worldIndex, area, ClassOf(archetype.Kind));
            float hm = target > 0f && archetype.MaxHealth > 0f ? target / archetype.MaxHealth : 1f;
            return archetype.Scaled(hm, DamageMultiplier(worldIndex, area));
        }
    }
}
