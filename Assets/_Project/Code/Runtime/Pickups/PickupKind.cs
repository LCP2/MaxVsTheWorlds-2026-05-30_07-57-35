namespace MaxWorlds.Pickups
{
    /// <summary>
    /// What a dropped collectible is (YT-131). A <see cref="PickupKind.PowerCell"/> banks into the HUD's
    /// power-cell reserve; a <see cref="PickupKind.Supercell"/> (MV-515, renamed from "Part") banks a
    /// Supercell — a 10-cell top-up, cashed in explicitly via THE RIG's top-bar tray. A
    /// <see cref="PickupKind.Device"/> is a shed's drop (WV-229): walking over it grants the
    /// <see cref="Pickup.Ability"/> it carries outright. <see cref="PickupKind.PowerCellSecondary"/>
    /// (MV-672) is the new, separate "Power Cells" currency — named distinctly from
    /// <see cref="PickupKind.PowerCell"/> on purpose: that member is the one that, post Issue 1's
    /// rename, displays to the player as "Parts", so reusing its name for the actual new Power Cells
    /// currency would collide with the wrong C# identity. <see cref="PickupKind.WeaponCore"/> (MV-689)
    /// is the World 1 finale drop (MV-698 spawns it): walking over it banks
    /// <see cref="MaxWorlds.Weapons.PendingMorphingModule.SetWeaponCore"/>, the same "banks, doesn't
    /// force-open THE RIG" shape <see cref="Device"/> already uses. <see cref="PickupKind.RackModule"/>
    /// (MV-727) is World 2's Shoulder Rack pickup: the FIRST Replicator destroyed each run drops one in
    /// addition to its normal shed-equivalent drop; walking over it unlocks the SECONDARY category AND
    /// grants <c>s_rkt</c> at level 1 outright, for free — reversing MV-694's "buy it with cells the
    /// instant the Weapon Core morph lands" shape. <see cref="PickupKind.HelmKey"/> (MV-1239) is World
    /// 5's own finale drop: the Helmsman's death drop on the Bridge. What collecting it actually DOES
    /// (the viewport exit) is MV-1245's own ticket — this kind exists so it can drop and be told apart
    /// from every other pickup, not because this ticket wires the finale itself.
    /// <see cref="PickupKind.VaultKey"/> (MV-1321) is a vault's own KEY elite's death drop: walking over
    /// it (or Magneto pulling it in — unlike every other kind above, it IS pulled, see
    /// <see cref="PickupDirector.MagnetoShouldPull"/>) banks it into
    /// <see cref="MaxWorlds.Factories.VaultKeyState"/>, bound to the vault it opens.
    /// </summary>
    public enum PickupKind
    {
        PowerCell,
        Supercell,
        Device,
        PowerCellSecondary,
        WeaponCore,
        RackModule,
        HelmKey,
        VaultKey,
        /// <summary>MV-1448: a map-authored +10 rockets crate, lit only while all 10 fit the rack.</summary>
        RocketCrate,
        /// <summary>MV-1510: a timed booster (<see cref="Pickup.Booster"/> says which) dropped by a destroyed machine.</summary>
        Booster,
    }
}
