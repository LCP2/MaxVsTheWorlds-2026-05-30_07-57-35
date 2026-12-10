using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Factories;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1573 (the one new test): destroying World 1's a3 shed through its real damage path - in that same frame a Device
    /// (NEW ABILITY) exists within ScatterRadius + 0.5 m of the shed, the a3 tethered BOOSTER is Released and collectable,
    /// and no booster spawned at the shed; before the kill the booster refused collection; after release a zone-visibility
    /// refresh of the area leaves no shield renderer visible. Tier 2: resolved positions, kinds, enabled state.
    /// </summary>
    public sealed class MV1573DeviceAtShedBoosterTetheredTests
    {
        private GameObject _root, _max;
        private PickupDirector _director;

        [SetUp]
        public void SetUp()
        {
            RigBoard.UseWorld(0);
            RigState.Reset(); DeathRunState.Reset(); FactoryCensus.Reset();
            foreach (var d in UnityEngine.Object.FindObjectsByType<PickupDirector>(FindObjectsSortMode.None))
                UnityEngine.Object.DestroyImmediate(d.gameObject);
        }

        [TearDown]
        public void TearDown()
        {
            ShedDeviceTethers.Reset();
            foreach (var p in UnityEngine.Object.FindObjectsByType<Pickup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                UnityEngine.Object.DestroyImmediate(p.gameObject);
            if (_director != null) UnityEngine.Object.DestroyImmediate(_director.gameObject);
            if (_max != null) UnityEngine.Object.DestroyImmediate(_max);
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            RigBoard.UseWorld(0); RigBoard.ResetForTests();
            RigState.Reset(); DeathRunState.Reset(); FactoryCensus.Reset();
        }

        private static float Planar(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));

        [Test]
        public void World1_A3Shed_DropsDeviceAtShed_ReleasesTetheredBooster_AndShieldStaysGone()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World1);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
            _root = new GameObject("MV1573 root");
            MapBuild built = MapRuntime.Build(map, _root.transform);
            foreach (MowerHutch h in built.Factories) h.Build();
            _director = PickupDirector.EnsureInstalled();
            _max = new GameObject("Max") { tag = "Player" };

            MapEntity shed = map.entities.First(e => e != null && e.Kind == EntityKind.Factory && map.ZoneAt(e.x, e.z).AreaIndex == 3);
            MowerHutch hutch = built.Factories.First(h => h.name == shed.id);
            ShedDeviceTether tether = ShedDeviceTethers.All.FirstOrDefault(t => t.ShedId == shed.id);
            Assert.IsNotNull(tether, "fixture: the a3 shed must own a tether");
            Assert.IsNotNull(tether.Device, "fixture: the tether holds a pre-placed pickup");
            Vector3 pos = hutch.transform.position;

            // Before the kill the tethered pickup refuses collection.
            Pickup pre = tether.Device;
            _max.transform.position = pre.transform.position;
            _director.Tick(0.1f);
            Assert.IsTrue(pre.gameObject.activeSelf, "the sealed tethered pickup must refuse a walk-over");

            var live = (List<Pickup>)typeof(PickupDirector).GetField("_live", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_director);
            Action<Vector3> handler = (Action<Vector3>)Delegate.CreateDelegate(typeof(Action<Vector3>), _director,
                typeof(PickupDirector).GetMethod("OnFactoryDestroyed", BindingFlags.NonPublic | BindingFlags.Instance));
            HudSignals.FactoryDestroyed += handler;
            try
            {
                for (int hit = 0; hit < 40 && hutch.IsAlive; hit++)   // MV-1548: fittings shield the body
                    hutch.TakeDamage(new DamageInfo(99999f, pos, Vector3.forward, Team.Player));
                Assert.IsFalse(hutch.IsAlive, "setup: the a3 shed must die through its damage path");
            }
            finally { HudSignals.FactoryDestroyed -= handler; }

            float reach = ShedDeviceTethers.ShedScatterRadius + 0.5f;
            Assert.AreEqual(1, live.Count(p => p != null && p.gameObject.activeSelf && p.Kind == PickupKind.Device && Planar(p.transform.position, pos) <= reach),
                "a Device (NEW ABILITY) must drop at the shed in the frame it dies");
            Assert.IsTrue(tether.Released, "the tethered booster must be Released in the frame the shed dies");
            Assert.IsFalse(pre.IsSealed, "the tethered booster must be collectable in that same frame");
            Assert.AreEqual(PickupKind.Booster, pre.Kind, "the tethered pickup is a booster");
            Assert.AreEqual(0, live.Count(p => p != null && p.gameObject.activeSelf && p.Kind == PickupKind.Booster && p != pre
                && Planar(p.transform.position, pos) <= reach), "no booster may spawn at the shed position");

            // The shield must not come back on a zone-visibility refresh of the area.
            MapStaticBatchRoot gate = _root.GetComponentInChildren<MapStaticBatchRoot>(true);
            if (gate != null) gate.ApplyAreaGate("area3");
            int shieldsOn = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Count(r => r != null && r.gameObject.name == "ShieldDome" && r.enabled && r.gameObject.activeInHierarchy);
            Assert.AreEqual(0, shieldsOn, "after release no shield renderer may be visible");
        }
    }
}
