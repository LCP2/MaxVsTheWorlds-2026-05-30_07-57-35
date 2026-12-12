namespace MaxWorlds.Core
{
    /// <summary>MV-1604: a boss's authored/resolved maximum HP, so a percent-of-max ability (ZERO POINT)
    /// can size its hit without knowing which boss it landed on. Bosses are <see cref="IDamageable"/>s,
    /// never <c>RobotEnemy</c>s.</summary>
    public interface IBossMaxHealth
    {
        float MaxHealthPoints { get; }
    }
}
