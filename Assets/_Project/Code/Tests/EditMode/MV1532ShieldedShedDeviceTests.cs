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
    /// MV-1532 (the one new test): World 2's sheds at play-order positions 1 and 3 each own a tethered, sealed Device
    /// inside their own area 5-8 m from the shed; the Device refuses collection while the shed lives; once shed 1 dies
    /// its Device is collectable and NO Device spawned at the shed itself.
    ///
    /// Tier 2: every assertion reads a resolved value - the placed Device's measured distance and zone, whether the
    /// pickup survived a walk-over, the pickups actually sitting at the shed after its death. The destroy signal is
    /// invoked on the director by reflection (OnEnable never runs under AddComponent outside Play Mode - same
    /// constraint MV948ShedUnlockCadenceTests documents).
    /// </summary>
    public sealed class MV1532ShieldedShedDeviceTests
    {
        private GameObject _root;
        private GameObject _max;
        private PickupDirector _director;

        [SetUp]
        public void SetUp()
        {
            RigState.Reset();
            DeathRunState.Reset();
            FactoryCensus.Reset();
            foreach (var d in Object.FindObjectsByType<PickupDirector>(FindObjectsSortMode.None))
                Object.DestroyImmediate(d.gameObject);
        }

        [TearDown]
        public void TearDown()
        {
            ShedDeviceTethers.Reset();
            foreach (var p in Object.FindObjectsByType<Pickup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(p.gameObject);
            if (_director != null) Object.DestroyImmediate(_director.gameObject);
            if (_max != null) Object.DestroyImmediate(_max);
            if (_root != null) Object.DestroyImmediate(_root);
            RigState.Reset();
            DeathRunState.Reset();
            FactoryCensus.Reset();
        }

        private static List<Pickup> LiveList(PickupDirector director) =>
            (List<Pickup>)typeof(PickupDirector).GetField("_live", BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(director);

        private static float Planar(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));

        [Test]
        public void World2_ShedsOneAndThree_OwnSealedDevices_ThatOpenOnlyWhenTheirShedDies()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World2);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);

            _root = new GameObject("MV1532 World2 root");
            MapBuild built = MapRuntime.Build(map, _root.transform);
            foreach (Replicator r in built.Replicators) r.Build();
            _director = PickupDirector.EnsureInstalled();

            // Independent expectation: replicators in area play order (area index, then authored order).
            var ordered = map.entities
                .Where(e => e != null && e.Kind == EntityKind.Replicator)
                .Select((e, i) => (e, area: map.ZoneAt(e.x, e.z).AreaIndex, i))
                .OrderBy(t => t.area).ThenBy(t => t.i)
                .Select(t => t.e)
                .ToList();
            int locked = RigState.LockedCategoryIds().Count();
            Assert.GreaterOrEqual(locked, 2, "fixture: a fresh run must leave at least two categories locked");

            IReadOnlyList<ShedDeviceTether> tethers = ShedDeviceTethers.All;
            Assert.AreEqual(locked, tethers.Count, "one tethered Device per locked category at world start");

            for (int k = 0; k < 2; k++)
            {
                ShedDeviceTether t = tethers[k];
                MapEntity shed = ordered[k * 2];   // play-order positions 1 and 3
                Assert.AreEqual(shed.id, t.ShedId, $"tether {k}: must belong to the shed at play-order position {k * 2 + 1}");
                Assert.IsNotNull(t.Device, $"tether {k}: a Device must be pre-placed");
                Assert.IsTrue(t.Device.IsSealed, $"tether {k}: sealed while its shed lives");

                float d = Planar(t.Device.transform.position, new Vector3(shed.x, 0f, shed.z));
                if (!t.UsedFallback) Assert.That(d, Is.InRange(5f, 8f), $"tether {k}: Device must stand 5-8 m from its shed");
                else Assert.GreaterOrEqual(d, PickupDirectorScatter + 1.5f, $"tether {k}: fallback must clear the shed's own drops");
                Assert.AreEqual(map.ZoneAt(shed.x, shed.z).id,
                    map.ZoneAt(t.Device.transform.position.x, t.Device.transform.position.z).id,
                    $"tether {k}: Device must stand inside its shed's own area");
            }

            // Walking over a sealed Device does nothing.
            ShedDeviceTether first = tethers[0];
            Pickup device = first.Device;
            _max = new GameObject("Max") { tag = "Player" };
            _max.transform.position = device.transform.position;
            _director.Tick(0.1f);
            Assert.IsTrue(device.gameObject.activeSelf, "a sealed Device must survive a walk-over");

            // Destroy shed 1 and deliver its destroy signal.
            Replicator victim = built.Replicators.First(r => r.name == ordered[0].id);
            victim.TakeDamage(new DamageInfo(99999f, victim.transform.position, Vector3.forward, Team.Player));
            Assert.IsFalse(victim.IsAlive, "setup: shed 1 must actually die");
            typeof(PickupDirector).GetMethod("OnFactoryDestroyed", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(_director, new object[] { victim.transform.position });

            int devicesAtShed = LiveList(_director).Count(p => p != null && p.Kind == PickupKind.Device && p != device
                && Planar(p.transform.position, victim.transform.position) < 3f);
            Assert.AreEqual(0, devicesAtShed, "a tethered shed must drop no Device of its own at its position");
            Assert.IsFalse(device.IsSealed, "shed 1's death must open its Device");

            _director.Tick(0.1f);
            Assert.IsFalse(device.gameObject.activeSelf, "once open, walking over the Device collects it");
        }

        private const float PickupDirectorScatter = ShedDeviceTethers.ShedScatterRadius;
    }
}
