namespace MaxWorlds.Weapons
{
    /// <summary>
    /// UNDERTOW's own PRIMARY-family tracks with no legacy <see cref="WeaponTrackKind"/> equivalent
    /// (MV-1654). POWER/RANGE/SPLIT are shared via <see cref="WeaponTrackKind"/>; CAPACITY lives here
    /// because it resolves a different curve from RCDA's p_flw.
    /// </summary>
    public enum UndertowTrackKind
    {
        /// <summary>MV-1654 CAPACITY (<c>p_cap</c>): the tank's own max right now - 140 at level 0,
        /// 315 at this board's level-5 cap (140*(1+0.25*L)).</summary>
        Capacity,
    }
}
