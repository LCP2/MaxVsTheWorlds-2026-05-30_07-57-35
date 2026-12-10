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
    /// MV-1572 (the one new test): destroying World 1's a3 shed (which owns a tethered Device) through its real damage
    /// path, in the same frame: its tether is Released, the Device is open, the shed's normal cell cache (Supercell
    /// and/or power cells) has spawned within ScatterRadius + 0.5 m of the shed, and so has exactly one booster.
    /// Tier 2: resolved pickup positions and kinds. The director's handler is subscribed by hand because OnEnable
    /// never runs under AddComponent outside Play Mode.
    /// </summary>
    public sealed class MV1572TetheredShedDropsCacheTests
    {
        private GameObject _root;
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
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            RigBoard.UseWorld(0); RigBoard.ResetForTests();
            RigState.Reset(); DeathRunState.Reset(); FactoryCensus.Reset();
        }

        private static float Planar(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));

        [Test]
        public void World1_A3TetheredShed_ReleasesSameFrame_AndDropsCellCacheAndBooster()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World1);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
            _root = new GameObject("MV1572 root");
            MapBuild built = MapRuntime.Build(map, _root.transform);
            foreach (MowerHutch h in built.Factories) h.Build();
            _director = PickupDirector.EnsureInstalled();

            MapEntity shed = map.entities.First(e => e != null && e.Kind == EntityKind.Factory && map.ZoneAt(e.x, e.z).AreaIndex == 3);
            MowerHutch hutch = built.Factories.First(h => h.name == shed.id);
            ShedDeviceTether tether = ShedDeviceTethers.All.FirstOrDefault(t => t.ShedId == shed.id);
            Assert.IsNotNull(tether, "fixture: the a3 shed must own a tethered Device");
            Assert.IsTrue(tether.Device.IsSealed, "fixture: sealed while the shed lives");
            Vector3 pos = hutch.transform.position;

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

            Assert.IsTrue(tether.Released, "tether must be Released in the frame the shed dies");
            Assert.IsFalse(tether.Device.IsSealed, "the Device must be collectable in the same frame");

            float reach = ShedDeviceTethers.ShedScatterRadius + 0.5f;
            int cache = live.Count(p => p != null && p.gameObject.activeSelf && (p.Kind == PickupKind.Supercell || p.Kind == PickupKind.PowerCell)
                && Planar(p.transform.position, pos) <= reach);
            int boosters = live.Count(p => p != null && p.gameObject.activeSelf && p.Kind == PickupKind.Booster
                && Planar(p.transform.position, pos) <= reach);
            Assert.GreaterOrEqual(cache, 1, "the tethered shed must still drop its Supercell / power-cell cache at the shed");
            Assert.AreEqual(1, boosters, "exactly one booster at the shed");
        }
    }
}
