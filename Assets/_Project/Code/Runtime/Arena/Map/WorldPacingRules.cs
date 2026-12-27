using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MaxWorlds.Arena
{
    /// <summary>MV-1686: World 1 pacing gates, all read from <see cref="WorldDials"/> (config, never constants).
    /// A dial of 0 means the gate is off.</summary>
    public static class WorldPacingRules
    {
        /// <summary>The 1-based number in an area id ("a12" = 12); 0 when the id carries none.</summary>
        public static int AreaNumber(string areaId)
        {
            Match m = Regex.Match(areaId ?? "", @"\d+");
            return m.Success ? int.Parse(m.Value, CultureInfo.InvariantCulture) : 0;
        }

        /// <summary>The guns a pylon in <paramref name="areaNumber"/> must carry: null = no rule (dial off), empty before
        /// <see cref="WorldDials.pylonGunsFromArea"/>, else one gun - Missile from <see cref="WorldDials.pylonMissileFromArea"/>,
        /// Laser from <see cref="WorldDials.pylonLaserFromArea"/>, otherwise Spiker.</summary>
        public static string[] PylonGunsFor(WorldDials dials, int areaNumber)
        {
            if (dials == null || dials.pylonGunsFromArea <= 0) return null;
            if (areaNumber < dials.pylonGunsFromArea) return Array.Empty<string>();
            if (dials.pylonMissileFromArea > 0 && areaNumber >= dials.pylonMissileFromArea) return new[] { "missile" };
            if (dials.pylonLaserFromArea > 0 && areaNumber >= dials.pylonLaserFromArea) return new[] { "laser" };
            return new[] { "spiker" };
        }

        /// <summary>False for a shed in an area before <see cref="WorldDials.mobileShedsFromArea"/>; true when the gate is off.</summary>
        public static bool ShedMayBeMobile(WorldDials dials, int areaNumber) =>
            dials == null || dials.mobileShedsFromArea <= 0 || areaNumber >= dials.mobileShedsFromArea;
    }
}
