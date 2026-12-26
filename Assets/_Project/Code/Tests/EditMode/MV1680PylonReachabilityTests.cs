using NUnit.Framework;
using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1680: a pylon-fed device dies only when its pylons do, so a pylon must never sit behind a
    /// gate that opens only once its own device is destroyed. Entry stub -> a1 (replicator r1) -> a2
    /// (pylon p1 feeding r1). With the a1->a2 gate on 'replicators-destroyed:a1' the world is a
    /// deadlock and the validator must refuse it naming both ids; on 'primary' it must pass.
    /// </summary>
    public sealed class MV1680PylonReachabilityTests
    {
        private static WorldConfig World(string a2GateOpensWith) => new WorldConfig
        {
            world = "Test World",
            dials = new WorldDials { areaCount = 2 },
            areas = new[]
            {
                new WorldArea
                {
                    id = "stub", role = "entry",
                    origin = new WorldAreaOrigin { x = -2f, z = -6f },
                    size = new WorldAreaSize { w = 4f, d = 6f },
                },
                new WorldArea
                {
                    id = "a1", role = "normal", index = 1,
                    origin = new WorldAreaOrigin { x = -20f, z = 0f },
                    size = new WorldAreaSize { w = 40f, d = 20f },
                    replicators = new[] { new WorldReplicator { id = "r1", x = 0f, z = 10f, capacity = 4 } },
                },
                new WorldArea
                {
                    id = "a2", role = "normal", index = 2,
                    origin = new WorldAreaOrigin { x = -20f, z = 20f },
                    size = new WorldAreaSize { w = 40f, d = 40f },
                    pylons = new[] { new WorldPylon { id = "p1", x = 0f, z = 40f, feeds = "r1" } },
                },
            },
            gates = new[]
            {
                new WorldGate
                {
                    id = "g0", width = 3f, opensWith = "start",
                    from = new WorldGateEndpoint { area = "stub", wall = "N", pos = 0.5f },
                    to = new WorldGateEndpoint { area = "a1", wall = "S", pos = 0.5f },
                },
                new WorldGate
                {
                    id = "g1", width = 3f, opensWith = a2GateOpensWith,
                    from = new WorldGateEndpoint { area = "a1", wall = "N", pos = 0.5f },
                    to = new WorldGateEndpoint { area = "a2", wall = "S", pos = 0.5f },
                },
            },
        };

        [Test]
        public void PylonBehindItsOwnDevicesGate_IsRefused_AndPassesOnceGateIsCombatOnly()
        {
            bool locked = MapValidation.ValidateWorldConfig(World("replicators-destroyed:a1"), out string reason);
            Assert.IsFalse(locked, "a pylon behind a gate that waits on its own replicator is a deadlock");
            StringAssert.Contains("r1", reason);
            StringAssert.Contains("p1", reason);

            bool open = MapValidation.ValidateWorldConfig(World("primary"), out string openReason);
            Assert.IsTrue(open, openReason);
        }
    }
}
