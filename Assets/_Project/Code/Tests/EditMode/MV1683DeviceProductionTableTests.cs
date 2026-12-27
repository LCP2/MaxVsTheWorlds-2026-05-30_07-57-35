using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1683 - the device production table. Tier 2: reads resolved values (the table's interpolated reads, and a
    /// built MowerHutch's resolved <see cref="EnemySpawner.CurrentInterval"/> with the Invasion clock forced to its
    /// ceiling). Fails on b0171c0 / 1e3f25b: DeviceProduction does not exist (compile failure), and the
    /// CurrentInterval read there returns 2.0 at full Invasion.
    /// </summary>
    public sealed class MV1683DeviceProductionTableTests
    {
        [TearDown]
        public void TearDown()
        {
            DifficultyDirector.Reset();
            DevTuning.Reset();
        }

        [Test]
        public void DefaultTable_ReadsTheApprovedValues_AndAShedFollowsItNotTheInvasionClock()
        {
            var p = new DeviceProduction();
            const int n = 30;

            Assert.AreEqual(5.0f, DeviceProduction.At(p.shedIntervalSeconds, 1, n), 1e-4f, "shed interval a1");
            Assert.AreEqual(4, DeviceProduction.AtInt(p.shedAliveCap, 1, n), "shed cap a1");
            Assert.AreEqual(4, DeviceProduction.AtInt(p.replicatorDoublings, 1, n), "replicator doublings a1");
            Assert.AreEqual(6, DeviceProduction.AtInt(p.relayDoublings, 1, n), "relay doublings a1");
            Assert.AreEqual(4.0f, DeviceProduction.At(p.cradleIntervalSeconds, 1, n), 1e-4f, "cradle interval a1");
            Assert.AreEqual(6, DeviceProduction.AtInt(p.cradleAliveCap, 1, n), "cradle cap a1");

            Assert.AreEqual(3.0f, DeviceProduction.At(p.shedIntervalSeconds, 30, n), 1e-4f, "shed interval a30");
            Assert.AreEqual(6, DeviceProduction.AtInt(p.shedAliveCap, 30, n), "shed cap a30");
            Assert.AreEqual(6, DeviceProduction.AtInt(p.replicatorDoublings, 30, n), "replicator doublings a30");
            Assert.AreEqual(6, DeviceProduction.AtInt(p.relayDoublings, 30, n), "relay doublings a30");
            Assert.AreEqual(3.0f, DeviceProduction.At(p.cradleIntervalSeconds, 30, n), 1e-4f, "cradle interval a30");
            Assert.AreEqual(8, DeviceProduction.AtInt(p.cradleAliveCap, 30, n), "cradle cap a30");

            Assert.AreEqual(3.966f, DeviceProduction.At(p.shedIntervalSeconds, 16, n), 0.01f, "shed interval a16 (5 - 2 x 15/29)");

            // Built-value read: the Invasion clock at its ceiling must not touch a shed's cadence.
            DifficultyDirector.RestoreClock(1e7f, 0f, 0);
            Assert.AreEqual(1f, DifficultyDirector.Normalized, 1e-4f, "setup: Invasion clock forced to 1.0");
            var go = new GameObject("MV1683-Hutch");
            try
            {
                var hutch = go.AddComponent<MowerHutch>();   // RequireComponent brings the EnemySpawner
                var spawner = go.GetComponent<EnemySpawner>();
                spawner.SetProduction(p, 1, n);
                Assert.IsNotNull(hutch);
                Assert.AreEqual(5.0f, spawner.CurrentInterval, 1e-4f,
                    "a shed in area 1 of a 30-area world reads the table (5.0 s), not the Invasion lerp (2.0 s)");
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
