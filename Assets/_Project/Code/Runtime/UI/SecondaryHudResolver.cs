using UnityEngine;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.UI
{
    /// <summary>
    /// MV-1575: reads the equipped secondary weapon's own auto-fire timer into the state the HUD's
    /// round countdown icon draws. Pure reads, no side effects.
    /// </summary>
    public static class SecondaryHudResolver
    {
        private static readonly Color WaterBlue = new Color(0.35f, 0.72f, 1f);
        private static readonly Color RocketOrange = new Color(1f, 0.58f, 0.15f);
        private static readonly Color OrbGold = new Color(1f, 0.82f, 0.25f);

        /// <summary>Capture fixtures only: when set, drawn instead of the live weapon state.</summary>
        public static MaxStatusBars.SecondaryState? CaptureOverride;

        public static MaxStatusBars.SecondaryState Resolve(PlayerAbilities abilities, ShoulderRack rack)
        {
            if (CaptureOverride.HasValue) return CaptureOverride.Value;
            var s = new MaxStatusBars.SecondaryState { Ammo = -1, Fraction = 1f };
            switch (WeaponSystemState.SecondaryKind)
            {
                case SecondaryKind.WaterBalloon:
                    s.Owned = abilities != null && WeaponSystemState.IsAcquired(AbilityKind.WaterBalloon);
                    s.Fraction = abilities != null ? abilities.WaterBalloonCharge01 : 0f;
                    s.Color = WaterBlue; s.Glyph = "WB";
                    s.Ammo = PickupWallet.PowerCellsSecondary;   // MV-1598: the balloon spends it too
                    break;
                case SecondaryKind.ShoulderRack:
                    s.Owned = rack != null && rack.IsBought;
                    s.Fraction = rack != null ? rack.ReloadFraction01 : 0f;
                    s.Color = RocketOrange; s.Glyph = "R";
                    s.Ammo = PickupWallet.PowerCellsSecondary;
                    break;
                case SecondaryKind.Orbitals:
                    // No discrete shot cycle: a continuous effect, so the ring sits full and steady.
                    s.Owned = WeaponSystemState.OrbitalsTrackLevel(OrbitalsTrackKind.OrbCount) >= 1;
                    s.Color = OrbGold; s.Glyph = "O";
                    break;
            }
            // MV-1629: nothing to rearm - an empty store holds the ring at zero for every kind.
            if (s.Ammo == 0) s.Fraction = 0f;
            return s;
        }
    }
}
