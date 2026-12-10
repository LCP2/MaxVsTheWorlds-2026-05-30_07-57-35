using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1584 (the one new test): after a World 1 run with every family unlocked, entering World 2 through the
    /// production run-start path (pending Weapon Core -> BackyardPath.ApplyPendingMorphAtRunStart -> MapRuntime.Build)
    /// must build a Device plan whose GrantsDevice machines number the families locked at World 2 start (>= 2), the
    /// first in a2, with SUPPORT still locked when the plan is made.
    /// </summary>
    public sealed class MV1584World2DeviceAssignmentTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp()
        {
            RigBoard.UseWorld(0);
            RigState.Reset(); PendingMorphingModule.Reset(); ShedDeviceTethers.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            ShedDeviceTethers.Reset();
            foreach (var d in Object.FindObjectsByType<PickupDirector>(FindObjectsSortMode.None)) Object.DestroyImmediate(d.gameObject);
            if (_root != null) Object.DestroyImmediate(_root);
            RigBoard.UseWorld(0); RigBoard.ResetForTests();
            RigState.Reset(); PendingMorphingModule.Reset();
        }

        [Test]
        public void World2Resume_OverStaleFullyUnlockedRig_PlansDevicesFromA2_SupportStillLocked()
        {
            // RESUME into World 2: BackyardPath.Awake builds the map BEFORE the checkpoint restores RigState, so the
            // rig still holds the previous World 1 run's every-family-unlocked state while the plan is made.
            foreach (string c in RigBoard.AllCategoryIds) RigState.UnlockCategory(c);
            int world2 = WorldCatalog.IndexOf(WorldIds.Stormdrain);

            BackyardPath.PrepareDeviceBudget(world2);   // the exact call BackyardPath.Awake makes before MapRuntime.Build
            try
            {
                WorldConfig cfg = WorldLibrary.Load(WorldLibrary.KeyForIndex(world2));
                Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
                _root = new GameObject("MV1584 root");
                MapRuntime.Build(map, _root.transform);

                var granting = ShedDeviceTethers.All.Where(t => t.GrantsDevice).ToList();
                Assert.GreaterOrEqual(granting.Count, 2, "World 2 re-locks at least SECONDARY and SUPPORT - one Device machine each");
                Assert.AreEqual(WeaponSystemState.FamiliesLockedAtWorldStart(world2), granting.Count);
                MapEntity first = map.entities.First(e => e != null && e.id == granting[0].ShedId);
                Assert.AreEqual(2, map.ZoneAt(first.x, first.z).AreaIndex, "the first Device machine is in a2");
            }
            finally { MapRuntime.WorldStartLockedFamilies = -1; }
        }
    }
}
