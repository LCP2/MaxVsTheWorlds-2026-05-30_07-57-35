using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Combat;
using MaxWorlds.Player;
using MaxWorlds.Weapons;

namespace MaxWorlds.Pickups
{
    /// <summary>
    /// MV-1661: a pure, test-callable model of how strong Max is at a point in a world, for the Area Threat
    /// scaling (<see cref="MaxWorlds.Enemies.AreaThreat"/>). Sits next to <see cref="WorldEconomyModel"/> because
    /// it is driven by it: at the end of area n the economy has paid <c>CumulativeThrough(n)</c> Parts of the
    /// world's <c>FullUpgradeCost</c>, so every RIG node of the world is expected at
    /// <c>start + round((max - start) x u(n))</c> with <c>u(n) = clamp01(CumulativeThrough(n) / FullUpgradeCost)</c>.
    ///
    /// <see cref="DamagePerSecond"/> is SINGLE-TARGET damage only (primary + secondary), read from each weapon's own
    /// level-parametrised functions via <see cref="RigEffectLines.TryValue"/> - no bounce/chain/splash bonus, so
    /// the curve is conservative and deterministic. Damage that is a share of another stat (the Water Balloon's
    /// share of target max health) is NOT counted. <see cref="EffectiveHealth"/> is Max's health plus the
    /// Force Field's absorb cap.
    /// </summary>
    public static class MaxPowerModel
    {
        /// <summary>Every RIG node of <paramref name="worldIndex"/>'s native board with its world-start level and
        /// max, derived exactly as <see cref="WorldEconomyModel.FullUpgradeCostFor"/> does (ENERGY/MOVE carried at
        /// the previous world's own caps). Points <see cref="RigBoard"/> at that board; callers that care restore it.</summary>
        public static void BoardLevels(int worldIndex, out string[] ids, out int[] start, out int[] max)
        {
            WorldDefinition row = WorldCatalog.Get(worldIndex);
            int previousWorld = worldIndex - 1;
            IReadOnlyDictionary<string, int> prevCaps = previousWorld >= 0 ? RigBoard.SnapshotMaxLevels(previousWorld) : null;
            RigBoard.UseLoadout(worldIndex, row.PrimaryWeapon, row.SecondaryWeapon);
            var idList = new List<string>(RigBoard.AllIds);
            ids = idList.ToArray();
            start = new int[ids.Length];
            max = new int[ids.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                string id = ids[i];
                string cat = RigBoard.Category(id);
                max[i] = RigBoard.MaxLevel(id);
                int s = RigBoard.StartLevel(id);
                if ((cat == "ENERGY" || cat == "MOVE") && prevCaps != null && prevCaps.TryGetValue(id, out int carried))
                    s = Mathf.Min(max[i], Mathf.Max(s, carried));
                start[i] = s;
            }
        }

        /// <summary>The level each node sits at when <paramref name="u"/> (0..1) of the world's full upgrade cost
        /// has been spent: <c>start + round((max - start) x u)</c>.</summary>
        public static Dictionary<string, int> LevelsAt(string[] ids, int[] start, int[] max, float u)
        {
            u = Mathf.Clamp01(u);
            var levels = new Dictionary<string, int>(ids.Length);
            for (int i = 0; i < ids.Length; i++)
                levels[ids[i]] = start[i] + Mathf.RoundToInt((max[i] - start[i]) * u);
            return levels;
        }

        /// <summary>MV-1677: the levels of a FOCUSED build at the end of each area (1-based; index 0 unused). The model's cumulative Parts
        /// (<see cref="WorldEconomyModel.CumulativeThrough"/>) are spent greedily at the real <see cref="CellSpend"/> prices: each step buys
        /// the next level (with whatever parent unlocks it needs) that adds the most <see cref="FullLoadoutDamage"/> per Part, only in
        /// families the world's sheds have opened by then; it stops when no damage-adding purchase is affordable (leftover Parts carry
        /// to the next area). Board must already be pointed at the world (<see cref="BoardLevels"/>).</summary>
        public static Dictionary<string, int>[] FocusedLevelsByArea(int worldIndex, WorldEconomyModel economy, string[] ids, int[] start)
        {
            int areas = economy.PartsByArea.Length - 1;
            var result = new Dictionary<string, int>[areas + 1];
            List<string> lockedOrder = WorldEconomyModel.LockedCategoryOrder(worldIndex);   // re-points the board at this world
            var open = new HashSet<string>();
            foreach (string id in ids)
            {
                string cat = RigBoard.Category(id);
                if (!lockedOrder.Contains(cat)) open.Add(cat);
            }
            var levels = new Dictionary<string, int>(ids.Length);
            for (int i = 0; i < ids.Length; i++) levels[ids[i]] = start[i];
            float spent = 0f;
            for (int a = 1; a <= areas; a++)
            {
                int k = economy.FamiliesUnlockedThrough != null ? economy.FamiliesUnlockedThrough[a] : 0;
                for (int c = 0; c < k && c < lockedOrder.Count; c++) open.Add(lockedOrder[c]);
                float budget = economy.CumulativeThrough(a) - spent;
                float current = FullLoadoutDamage(worldIndex, levels);
                while (true)
                {
                    Dictionary<string, int> bestLevels = null;
                    float bestRatio = 0f, bestCost = 0f, bestDamage = 0f;
                    foreach (string id in ids)
                    {
                        var scratch = new Dictionary<string, int>(levels);
                        float cost = 0f;
                        if (!RaiseOne(id, scratch, open, ref cost) || cost > budget) continue;
                        float damage = FullLoadoutDamage(worldIndex, scratch);
                        float ratio = (damage - current) / cost;
                        if (damage > current && ratio > bestRatio) { bestRatio = ratio; bestLevels = scratch; bestCost = cost; bestDamage = damage; }
                    }
                    if (bestLevels == null) break;
                    levels = bestLevels; budget -= bestCost; spent += bestCost; current = bestDamage;
                }
                result[a] = new Dictionary<string, int>(levels);
            }
            return result;
        }

        /// <summary>Raises <paramref name="id"/> one level in <paramref name="levels"/> at the real prices, first lifting its parent to level 2
        /// when it is still locked (the cell-unlock rule: parent at level 2). False when the family is not open or the node is maxed.</summary>
        private static bool RaiseOne(string id, Dictionary<string, int> levels, HashSet<string> open, ref float cost)
        {
            if (!open.Contains(RigBoard.Category(id))) return false;
            int level = levels[id];
            if (level >= RigBoard.MaxLevel(id)) return false;
            if (level == 0)
            {
                string parent = RigBoard.Parent(id);
                if (!string.IsNullOrEmpty(parent) && levels.ContainsKey(parent))
                    while (levels[parent] < 2) if (!RaiseOne(parent, levels, open, ref cost)) return false;
                cost += CellSpend.UnlockCostFor(id);
            }
            else cost += CellSpend.UpgradeCostFor(id, level);
            levels[id] = level + 1;
            return true;
        }

        /// <summary>Max's single-target damage per second (primary + secondary) with <paramref name="levels"/> on
        /// <paramref name="worldIndex"/>'s native loadout. Reads <see cref="RigBoard.ActiveWorldIndex"/> for the
        /// rocket table, so <see cref="BoardLevels"/>/<c>UseLoadout</c> must have pointed the board at this world.</summary>
        public static float DamagePerSecond(int worldIndex, IReadOnlyDictionary<string, int> levels)
        {
            WorldDefinition row = WorldCatalog.Get(worldIndex);
            WeaponCatalog.PrimaryKind primary = row.PrimaryWeapon;
            SecondaryKind secondary = row.SecondaryWeapon;
            float V(string id) =>
                levels.TryGetValue(id, out int l) && RigEffectLines.TryValue(primary, secondary, id, l, out float v, out _) ? v : 0f;
            int L(string id) => levels.TryGetValue(id, out int l) ? l : 0;

            float dps = 0f;
            switch (primary)
            {
                case WeaponCatalog.PrimaryKind.Rcda: dps = V("p_dmg") / WaterBlaster.DefaultFireInterval; break;
                case WeaponCatalog.PrimaryKind.Undertow: dps = V("p_dmg") / Undertow.DefaultFireInterval; break;
                case WeaponCatalog.PrimaryKind.Lppe:
                case WeaponCatalog.PrimaryKind.Ricochet: dps = V("p_dmg") * V("p_rof"); break;
                case WeaponCatalog.PrimaryKind.LightMissile: dps = V("p_dmg") * V("p_cnt") * V("p_rof"); break;
            }

            switch (secondary)
            {
                case SecondaryKind.ShoulderRack:
                    if (L("s_rkt") >= 1 && V("s_rld") > 0f) dps += V("s_rkt") * V("s_sal") / V("s_rld");
                    break;
                case SecondaryKind.Orbitals:
                    if (L("s_orb") >= 1) dps += V("s_orb") * V("s_odm") / Orbitals.PerTargetHitCooldownSeconds;
                    break;
                // SecondaryKind.WaterBalloon: its damage is a share of the target's max health - never counted.
            }
            return dps;
        }

        /// <summary>MV-1673: Max's PRIMARY-only single-target damage per second at <paramref name="levels"/> (no secondary) - what a
        /// sentinel's damage is a share of. Same primary formulas as <see cref="DamagePerSecond"/>.</summary>
        public static float PrimaryDamagePerSecond(int worldIndex, IReadOnlyDictionary<string, int> levels)
        {
            WorldDefinition row = WorldCatalog.Get(worldIndex);
            WeaponCatalog.PrimaryKind primary = row.PrimaryWeapon;
            float V(string id) =>
                levels.TryGetValue(id, out int l) && RigEffectLines.TryValue(primary, row.SecondaryWeapon, id, l, out float v, out _) ? v : 0f;
            switch (primary)
            {
                case WeaponCatalog.PrimaryKind.Rcda: return V("p_dmg") / WaterBlaster.DefaultFireInterval;
                case WeaponCatalog.PrimaryKind.Undertow: return V("p_dmg") / Undertow.DefaultFireInterval;
                case WeaponCatalog.PrimaryKind.Lppe:
                case WeaponCatalog.PrimaryKind.Ricochet: return V("p_dmg") * V("p_rof");
                case WeaponCatalog.PrimaryKind.LightMissile: return V("p_dmg") * V("p_cnt") * V("p_rof");
            }
            return 0f;
        }

        /// <summary>MV-1671: single-target damage Max can deal from ONE full energy tank plus ONE full rocket rack
        /// at <paramref name="levels"/> on <paramref name="worldIndex"/>'s native loadout. Tank = the primary's own
        /// max energy at its capacity level; shots per tank = tank / energy per shot (continuous primaries: tank /
        /// drain per second x damage per second). Rack (ShoulderRack worlds only) = the world's modelled rack size
        /// (<see cref="WorldDefinition.RocketRackModelSize"/>) x rocket damage at its level. Orbitals and the water balloon add nothing. Reads
        /// <see cref="RigBoard.ActiveWorldIndex"/> like <see cref="DamagePerSecond"/>.</summary>
        public static float FullLoadoutDamage(int worldIndex, IReadOnlyDictionary<string, int> levels)
        {
            WorldDefinition row = WorldCatalog.Get(worldIndex);
            WeaponCatalog.PrimaryKind primary = row.PrimaryWeapon;
            float V(string id) =>
                levels.TryGetValue(id, out int l) && RigEffectLines.TryValue(primary, row.SecondaryWeapon, id, l, out float v, out _) ? v : 0f;
            int L(string id) => levels.TryGetValue(id, out int l) ? l : 0;

            float total = 0f;
            switch (primary)
            {
                case WeaponCatalog.PrimaryKind.Rcda:
                {
                    // Tank is fixed; the FLOW track cuts the drain, so the same tank lasts longer.
                    float drain = V("p_flw");
                    if (drain > 0f) total = BlasterTuning.MaxEnergy / drain * (V("p_dmg") / WaterBlaster.DefaultFireInterval);
                    break;
                }
                case WeaponCatalog.PrimaryKind.Undertow:
                    total = V("p_cap") / BlasterTuning.EnergyPerSecond * (V("p_dmg") / Undertow.DefaultFireInterval);
                    break;
                case WeaponCatalog.PrimaryKind.Lppe:
                    total = V("p_cap") / PulseLaser.DefaultEnergyPerPulse * V("p_dmg");
                    break;
                case WeaponCatalog.PrimaryKind.Ricochet:
                    total = V("p_cap") / Ricochet.DefaultEnergyPerDisc * V("p_dmg");
                    break;
                case WeaponCatalog.PrimaryKind.LightMissile:
                    total = V("p_cap") / LightMissile.DefaultEnergyPerBall * V("p_dmg");
                    break;
            }

            if (row.SecondaryWeapon == SecondaryKind.ShoulderRack && row.RocketRackModelSize > 0 && L("s_rkt") >= 1)
                total += row.RocketRackModelSize * V("s_rkt");
            return total;
        }

        /// <summary>Max's effective health: base health x HEALTH level multiplier, plus the Force Field's absorb cap
        /// (0 until FORCE FIELD is owned).</summary>
        public static float EffectiveHealth(int worldIndex, IReadOnlyDictionary<string, int> levels)
        {
            WorldDefinition row = WorldCatalog.Get(worldIndex);
            int hp = levels.TryGetValue("e_hp", out int h) ? h : 0;
            float eff = PlayerHealth.DefaultMaxHealth * AbilityTuning.PlayerMaxHealthMultiplier(hp);
            if (levels.TryGetValue("e_ff", out int ff) && ff >= 1 &&
                RigEffectLines.TryValue(row.PrimaryWeapon, row.SecondaryWeapon, "e_ff", ff, out float cap, out _))
                eff += cap;
            return eff;
        }
    }
}
