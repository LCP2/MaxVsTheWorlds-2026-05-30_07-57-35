using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1533: FORGE is off in every shipped world (World 1's row now reads FusionsEnabled = false), but
    /// the dormant fusion code is kept and its own suites still exercise it. A fixture that needs to
    /// forge calls <see cref="Enable"/> in SetUp (flips World 1's row on) and <see cref="Restore"/> in
    /// TearDown (rebuilds the shipped rows).
    /// </summary>
    internal static class ForgeTestWorld
    {
        public static void Enable() => WorldCatalog.Get(0).FusionsEnabled = true;
        public static void Restore() => WorldCatalog.ResetForTests();
    }
}
