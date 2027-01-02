using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;

namespace MaxWorlds.Pickups
{
    /// <summary>
    /// Authored magnitudes for the drop economy (WV-226). MV-290 retired power cells as ability
    /// fuel (abilities are cooldown-gated only, the primary never depletes); MV-458 gave them a new
    /// role instead — THE RIG board's primary progression currency (<see cref="MaxWorlds.Weapons.CellSpend"/>),
    /// not merely a display-only counter any more.
    /// </summary>
    public static class CellEconomyTuning
    {
        /// <summary>Power cells a large-robot kill drops, guaranteed (WV-226, v0.5 recut spec §5
        /// <c>cellsPerLargeKill</c>) — small robots drop nothing at all. Used as the flat fallback rate
        /// when a per-area budget can't be resolved (no live area context, e.g. a test scene) or a
        /// dev-tuning override is active (<see cref="MaxWorlds.Core.DevTuning.CellsPerLargeKill"/>).</summary>
        public const float DefaultCellsPerLargeKill = 0.75f;

        /// <summary>Total power cells authored for area 1's full large-kill haul (MV-375) — the
        /// intercept of <see cref="CellsForArea"/>.</summary>
        public const float CellsAreaIntercept = 3f;

        /// <summary>Total power cells the per-area budget rises by for every area past the first
        /// (MV-375) — a straight line, deliberately NOT the compounding rate
        /// <see cref="MaxWorlds.Enemies.DifficultyEngine.TargetBudget"/> grows the robot population by.</summary>
        public const float CellsAreaSlope = 1.5f;

        /// <summary>The authored total power cells for a full clear of 1-based <paramref name="areaIndex"/>
        /// (MV-375) — <c>intercept + slope × (area - 1)</c>, a straight line by construction so it can
        /// never compound the way a flat per-kill rate did once multiplied by
        /// <see cref="MaxWorlds.Enemies.DifficultyEngine.TargetBudget"/>'s exponential population growth.
        /// <see cref="MaxWorlds.Pickups.PickupDirector"/> divides this by the area's actual solved
        /// large-kill count to get each kill's real drop, so the run's cell curve holds to exactly this
        /// authored line no matter how population tuning (MV-284/MV-365) changes underneath it.</summary>
        public static float CellsForArea(int areaIndex) =>
            Mathf.Max(0f, CellsAreaIntercept + CellsAreaSlope * Mathf.Max(0, areaIndex - 1));

        /// <summary>How many <see cref="MaxWorlds.Pickups.PickupKind.PowerCellSecondary"/> pickups drop
        /// for every Parts pickup dropped (MV-672) — 1-for-1 by default (MV-767 raised this from
        /// MV-680's 0.4; Rack ammo was the scarcest thing in World 2 and the reason the secondary
        /// weapon went unused). Tunable via <see cref="MaxWorlds.Core.DevTuning.PowerCellDropRatio"/>;
        /// scales <see cref="MaxWorlds.Pickups.PickupDirector"/>'s fractional accumulator, not a flat
        /// modulo, so a non-integer ratio still lands on the right long-run average.</summary>
        public const float DefaultPowerCellDropRatio = 1.0f;

        /// <summary>MV-1677 (Lee, 22 Dec: "an absolutely excessive number of ammo and parts are being dropped"): robot-kill secondary ammo
        /// (rockets / Energy Cells, water-bomb ammo) drops at this share of the old rate. Authored crates are unchanged.</summary>
        public const float SecondaryKillDropShare = 1f / 3f;

        /// <summary>MV-1029 (Lee, TestFlight 29 Sep 2026): "World 3 upgrades are too expensive. I'm
        /// not accumulating parts quickly enough to upgrade and keep pace with the number of robots."
        /// World 3 threw more robots at Max than World 1/2 without a matching faucet raise — prices
        /// stay comparable across worlds (the lever is supply, not cost), so this doubles World 3's
        /// per-area budget alone. Tunable on device via the Settings panel's "W3 parts x" knob
        /// (<see cref="MaxWorlds.Core.DevTuning.ReefPartsMultiplier"/>).</summary>
        public const float DefaultReefPartsMultiplier = 2f;

        /// <summary>MV-1665: World 1's robot Parts-drop multiplier is back to 1 (MV-1663's 4.33 also scaled every shed-spawned kill and the
        /// rocket rate, which is linked to the legacy roll). Its Parts supply is now <see cref="World1KillBudget"/>.</summary>
        public const float DefaultWorld1PartsMultiplier = 1f;

        /// <summary>MV-1665: World 1's kill budget for 1-based <paramref name="area"/> - the old MV-1663 supply (CellsForArea x 4.33)
        /// as a per-area cap, so kills stop paying once an area's budget is paid however many robots sheds spawn.</summary>
        public static float World1KillBudget(int area) => Mathf.Max(0f, World1PartsScale * (World1KillBudgetStart + World1KillBudgetSlope * (area - 1)));   // MV-1677: a near-flat budget, no longer the rising CellsForArea line

        /// <summary>MV-1704: the ONE World 1 Parts-income dial - scales the kill budget line (<see cref="World1KillBudget"/>). Tuned against the corrected
        /// <see cref="WorldEconomyModel"/> (power-up caches counted, four authored Devices) so World 1 coverage is a17 <= 40%, a30 65-75%.</summary>
        public const float World1PartsScale = 1.4f;

        /// <summary>MV-1704: the MV-1677 World 1 kill budget, frozen - <see cref="WorldEconomyModel"/>'s toughness basis (what AreaThreat sizes robots to) keeps it so retuning income never moves robot toughness.</summary>
        public static float World1LegacyKillBudget(int area) => Mathf.Max(0f, 26f - 0.215f * (area - 1));

        /// <summary>MV-1677: World 1's kill budget line (Parts per area) - supply is scarce, a full RIG is never reachable within the world.</summary>
        public const float World1KillBudgetStart = 26f, World1KillBudgetSlope = -0.215f;   // MV-1677: scarce - a15 ~26%, a30 ~60% of the full-upgrade cost (was a22 ~100%)

        /// <summary>MV-1359: World 5's robot Parts-drop multiplier (<see cref="MaxWorlds.Arena.WorldDefinition.PartsMultiplier"/>). MV-1663 (0.7 -> 4.75): fully upgraded by about a20 (a20 = 40% -> ~103% of the full-upgrade cost); MV-1672 (4.75 -> 3.75): target moved to a22 (a22 ~99%, a20 ~84%).</summary>
        public const float DefaultWorld5PartsMultiplier = 0.76f;   // MV-1677: 3.75 -> 0.76, a15 ~27%, a30 ~70% of the full-upgrade cost

        /// <summary>MV-1359: World 5's idle-destroy cradle Parts payout (was 10 for every world).</summary>
        public const int DefaultWorld5CradlePayoutParts = 7;

        /// <summary>MV-1455: the City's flat Parts per large kill (<see cref="MaxWorlds.Arena.WorldDefinition.PartsPerLargeKill"/>).
        /// Calibrated (MV-1455) against <see cref="WorldEconomyModel"/>; re-run after MV-1477's garrison cut (2.3 -> 2.9, a30 = 105% of the full-upgrade cost); MV-1492 re-run after s_rkt grew to 8 levels (2.9 -> 3.13); MV-1663 (3.13 -> 4.65): a20 = 76% -> ~103%; MV-1672 (4.65 -> 4.12): target moved to a22 (a22 ~99%, a20 ~90%).</summary>
        public const float DefaultCityPartsPerLargeKill = 1.36f;   // MV-1677: 4.12 -> 1.36, a15 ~29%, a30 ~68%

        /// <summary>MV-1462: the Reef's flat Parts per large kill (<see cref="MaxWorlds.Arena.WorldDefinition.PartsPerLargeKill"/>). MV-1477: re-run after the garrison cut (0.57 -> 0.83, a30 = 105% of the full-upgrade cost); MV-1492 re-run after s_rkt grew to 8 levels (0.83 -> 0.92); MV-1604 re-run after ZERO POINT's three ENERGY tracks (e_zpp/e_zpr/e_zpc) joined the board (0.92 -> 1.09, a30 = 94.4% -> ~105% of the full-upgrade cost); MV-1654 re-run after the Undertow CAPACITY node (p_cap) joined the board (1.09 -> 1.19, a30 = 96.5% -> ~105%); MV-1663 (1.19 -> 4.0): a20 = 43% -> ~103%; MV-1672 (4.0 -> 3.2): target moved to a22 (a22 ~98.5%, a20 ~82%).</summary>
        public const float DefaultReefPartsPerLargeKill = 0.84f;   // MV-1677: 3.2 -> 0.84, a15 ~22-23%, a30 ~73%

        /// <summary>MV-1677: the Reef's Parts Cache amount for 1-based <paramref name="area"/> (an area with robots) - a rising line, a15 ~27%, a30 ~70% of the full-upgrade cost.</summary>
        public static float ReefKillBudget(int area) => Mathf.Max(0f, ReefKillBudgetStart + ReefKillBudgetSlope * (area - 1));
        public const float ReefKillBudgetStart = 13.7f, ReefKillBudgetSlope = 1.58f;

        /// <summary>MV-1462: the Reef's rockets per large kill.</summary>
        public const float DefaultReefRocketsPerLargeKill = 0.8f;

        /// <summary>MV-1455: the City's rockets per large kill (<see cref="MaxWorlds.Arena.WorldDefinition.RocketsPerLargeKill"/>);
        /// Lee tunes after playing.</summary>
        public const float DefaultCityRocketsPerLargeKill = 0.8f;

        /// <summary>MV-1587: World 2's kill budget for 1-based <paramref name="area"/> - a gentle ramp DOWN from
        /// <see cref="World2KillBudgetStart"/> by <see cref="World2KillBudgetSlope"/> per area through a21 (the shed/cradle/vault
        /// sources are back-loaded, so the kills carry the early world), then flat at a21's value (no a22+ area pays more than a21). Calibrated against <see cref="WorldEconomyModel"/>.</summary>
        public static float World2KillBudget(int area)
        {
            int a = Mathf.Clamp(area, 1, 21);
            return World2KillBudgetStart + World2KillBudgetSlope * (a - 1);
        }

        /// <summary>MV-1663: 40 -> 72.4 and -0.4 -> -0.724 (x1.81), so cumulative Parts through a20 = ~103% of the full-upgrade cost (was 68%).</summary>
        public const float World2KillBudgetStart = 9.4f;   // MV-1677: 65.9 -> 9.4, rising to ~29 by a21 (a15 ~30%, a30 ~70%)
        public const float World2KillBudgetSlope = 0.71f;

        /// <summary>The per-area cell budget's world-scale multiplier (MV-1029) — read off
        /// <see cref="MaxWorlds.Arena.WorldCatalog"/>'s own row (MV-1142): 1.0 for World 1 and World 2
        /// (untouched: "Worlds 1 and 2 must not change"), <see cref="DefaultReefPartsMultiplier"/> (or
        /// its dev-tuning override) for the Reef's row. <paramref name="worldIndex"/> is 0-based, the
        /// same convention <see cref="MaxWorlds.Enemies.AreaAccumulationDirector.ActiveWorldIndex"/>
        /// reports (World 1 = 0, World 2 = 1, World 3 = 2).</summary>
        public static float WorldPartsMultiplier(int worldIndex) => WorldCatalog.Get(worldIndex).PartsMultiplier();
    }
}
