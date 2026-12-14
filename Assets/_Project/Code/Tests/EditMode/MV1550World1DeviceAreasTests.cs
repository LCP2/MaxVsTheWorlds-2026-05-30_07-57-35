using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Factories;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1550 (the one new test): World 1 authors deviceAreas a3, a11, a16, a24. Destroying one shed per area through
    /// the live path (tethered Device released on shed death) opens a Device at a3, a11, a16 and a24 only; a18 yields
    /// a cell cache; SUPPORT stays locked after a18 and unlocks only via the a24 Device.
    /// </summary>
    public sealed class MV1550World1DeviceAreasTests
    {
        private GameObject _root, _max;
        private PickupDirector _director;

        [SetUp]
        public void SetUp()
        {
            RigBoard.UseWorld(0);
            RigState.Reset(); DeathRunState.Reset(); FactoryCensus.Reset();
            foreach (var d in Object.FindObjectsByType<PickupDirector>(FindObjectsSortMode.None)) Object.DestroyImmediate(d.gameObject);
        }

        [TearDown]
        public void TearDown()
        {
            ShedDeviceTethers.Reset();
            foreach (var p in Object.FindObjectsByType<Pickup>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Object.DestroyImmediate(p.gameObject);
            if (_director != null) Object.DestroyImmediate(_director.gameObject);
            if (_max != null) Object.DestroyImmediate(_max);
            if (_root != null) Object.DestroyImmediate(_root);
            RigBoard.UseWorld(0); RigBoard.ResetForTests();
            RigState.Reset(); DeathRunState.Reset(); FactoryCensus.Reset();
        }

        [Test]
        public void World1_DevicesOnlyAtAreas3_11_16_24_SentinelFromArea24()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World1);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
            _root = new GameObject("MV1550 root");
            MapBuild built = MapRuntime.Build(map, _root.transform);
            foreach (MowerHutch h in built.Factories) h.Build();
            _director = PickupDirector.EnsureInstalled();
            _max = new GameObject("Max") { tag = "Player" };

            var live = (List<Pickup>)typeof(PickupDirector).GetField("_live", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_director);
            var onDestroyed = typeof(PickupDirector).GetMethod("OnFactoryDestroyed", BindingFlags.NonPublic | BindingFlags.Instance);

            var devicesAt = new List<int>();
            bool supportLockedAfterA18 = false;
            foreach (int area in new[] { 3, 7, 11, 12, 15, 16, 18, 19, 20, 24 })
            {
                MapEntity shed = map.entities.Where(e => e != null && e.Kind == EntityKind.Factory && map.ZoneAt(e.x, e.z).AreaIndex == area).First();
                MowerHutch hutch = built.Factories.First(h => h.name == shed.id);
                Vector3 pos = hutch.transform.position;
                                // MV-1548: fittings shield the body, so keep hitting until the shed itself dies.
                for (int hit = 0; hit < 40 && hutch.IsAlive; hit++)
                    hutch.TakeDamage(new DamageInfo(99999f, pos, Vector3.forward, Team.Player));
                Assert.IsFalse(hutch.IsAlive, $"setup: a{area} shed must die");
                onDestroyed.Invoke(_director, new object[] { pos });

                // MV-1573: the Device (NEW ABILITY) drops AT the shed again.
                Pickup dev = live.FirstOrDefault(p => p != null && p.gameObject.activeSelf && p.Kind == PickupKind.Device
                    && Vector2.Distance(new Vector2(p.transform.position.x, p.transform.position.z), new Vector2(pos.x, pos.z)) < 2f);
                bool opened = dev != null;
                if (opened)
                {
                    devicesAt.Add(area);
                    _max.transform.position = dev.transform.position;
                    _director.Tick(0.1f);
                    foreach (string c in RigDraft.DrawCandidateCategories()) { RigState.UnlockCategory(c); break; }
                }
                else Assert.Greater(live.Count(p => p != null && p.gameObject.activeSelf && p.Kind == PickupKind.PowerCell && Vector2.Distance(new Vector2(p.transform.position.x, p.transform.position.z), new Vector2(pos.x, pos.z)) < 2f), 0, $"a{area}: no Device, so a cell cache must drop at the shed");
                if (area == 18) supportLockedAfterA18 = RigState.LockedCategoryIds().Contains("SUPPORT");
            }

            Assert.AreEqual(new[] { 3, 11, 16, 24 }, devicesAt.ToArray(), "Devices open at a3, a11, a16, a24 only");
            Assert.IsTrue(supportLockedAfterA18, "SUPPORT must still be locked after the a18 shed");
            Assert.IsFalse(RigState.LockedCategoryIds().Contains("SUPPORT"), "SUPPORT unlocked via the a24 Device");

            // A rebuild before RESUME still sees the abandoned run's unlocks: the plan must not shrink and lose a24.
            Assert.AreEqual(new[] { 3, 11, 16, 24 }, ShedDeviceTethers.Plan(map, 2).Select(a => a.Area).ToArray(),
                "authored Device areas must not depend on how many categories are still locked");
        }
    }
}
