using UnityEngine;
using MaxWorlds.Enemies;

namespace MaxWorlds.Arena
{
    /// <summary>Something that can slow a mover at a given world position (MV-692) — the hook
    /// <see cref="MaxWorlds.Player.PlayerController"/> and <see cref="RobotEnemy"/> both consult, kept
    /// as an interface so a future hazard is a second implementation rather than a fork of either
    /// mover's own movement code.</summary>
    public interface IMoveSpeedModifier
    {
        /// <summary>1 = no effect; below 1 = slowed. This hook only ever slows — a mover that should go
        /// faster is a different feature (<see cref="MaxWorlds.Upgrades.UpgradeState.MoveSpeedMultiplier"/>).</summary>
        float SpeedMultiplierAt(Vector3 worldPosition);
    }

    /// <summary>The single <see cref="IMoveSpeedModifier"/> every mover consults (MV-692) — reads
    /// whichever level <see cref="EnemyNavigation"/> already knows about, so a sludge rect authored
    /// anywhere in the map slows anything standing in it without Max or a robot needing to know the
    /// level's shape itself. Stateless; the one shared instance is enough.</summary>
    public sealed class MapSlowZones : IMoveSpeedModifier
    {
        public static readonly MapSlowZones Instance = new MapSlowZones();
        private MapSlowZones() { }

        /// <summary>MV-1653: the same lookup for a MOVER whose transform origin is its capsule CENTRE, not
        /// its feet (Max, every robot). <see cref="MapGeometry.SpeedMultiplierAt"/>'s MV-1087 crossing-deck
        /// gate (feet at/above 0.025 m = standing on a crossing) reads feet height, so a pivot read made
        /// every grounded mover look like it stood on a deck, in every world. Pass how far the pivot sits
        /// above the mover's resting feet.</summary>
        public float SpeedMultiplierAtMover(Vector3 pivotPosition, float pivotAboveFeet) =>
            SpeedMultiplierAt(new Vector3(pivotPosition.x, pivotPosition.y - pivotAboveFeet, pivotPosition.z));

        public float SpeedMultiplierAt(Vector3 worldPosition)
        {
            float mapMultiplier = MapGeometry.SpeedMultiplierAt(EnemyNavigation.Map, worldPosition.x, worldPosition.y, worldPosition.z);
            // MV-705: a Sludge Drone's death puddle is a temporary, runtime-spawned sludge zone rather
            // than a map-authored one — consulted here too so both movers slow inside it through this
            // one shared hook, same as every map-authored rect already does.
            float puddleMultiplier = SludgePuddle.SpeedMultiplierAt(worldPosition);
            return Mathf.Min(mapMultiplier, puddleMultiplier);
        }
    }
}
