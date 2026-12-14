using System.Linq;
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
    /// MV-1571 (the one new test): World 1's a3 shed's tethered booster is drawn as a mini tower under a shield that HUGS the
    /// tower + booster (resolved renderer bounds), the shield is see-through (material alpha), and its cable runs tower ->
    /// shed with travelling dots. Tier 2: resolved bounds, material alpha, resolved line points.
    /// </summary>
    public sealed class MV1571ShieldedBoosterTowerTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp()
        {
            RigBoard.UseWorld(0);
            RigState.Reset(); DeathRunState.Reset(); FactoryCensus.Reset();
            foreach (var d in Object.FindObjectsByType<PickupDirector>(FindObjectsSortMode.None))
                Object.DestroyImmediate(d.gameObject);
        }

        [TearDown]
        public void TearDown()
        {
            ShedDeviceTethers.Reset();
            foreach (var p in Object.FindObjectsByType<Pickup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(p.gameObject);
            foreach (var d in Object.FindObjectsByType<PickupDirector>(FindObjectsSortMode.None))
                Object.DestroyImmediate(d.gameObject);
            if (_root != null) Object.DestroyImmediate(_root);
            RigBoard.UseWorld(0); RigBoard.ResetForTests();
            RigState.Reset(); DeathRunState.Reset(); FactoryCensus.Reset();
        }

        [Test]
        public void World1_SealedBooster_StandsOnTower_UnderHuggingGlassShield_WithCableToShed()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World1);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
            _root = new GameObject("MV1571 root");
            MapBuild built = MapRuntime.Build(map, _root.transform);
            foreach (MowerHutch h in built.Factories) h.Build();

            MapEntity shed = map.entities.First(e => e != null && e.Kind == EntityKind.Factory && map.ZoneAt(e.x, e.z).AreaIndex == 3);
            ShedDeviceTether t = ShedDeviceTethers.All.First(x => x.ShedId == shed.id);
            Assert.IsNotNull(t.Device, "fixture: the a3 shed carries a sealed booster");
            Assert.IsNotNull(t.Dome, "fixture: the booster is under a shield");

            // Tower + booster: every enabled mesh under the tether root (minus the shield and cable dots) plus the booster's own art.
            var parts = t.Root.GetComponentsInChildren<MeshRenderer>(true)
                .Where(r => r.enabled && r != t.Dome && !r.gameObject.name.StartsWith("Dot"))
                .Concat(t.Device.GetComponentsInChildren<MeshRenderer>(false).Where(r => r.enabled)).ToList();
            Bounds inner = parts[0].bounds;
            foreach (MeshRenderer r in parts) inner.Encapsulate(r.bounds);
            Bounds shield = t.Dome.bounds;
            Vector3 over = shield.size - inner.size;
            Assert.That(over.x, Is.LessThanOrEqualTo(0.6f), "shield wider (x) than tower+booster by more than 0.6 m: " + shield.size + " vs " + inner.size);
            Assert.That(over.y, Is.LessThanOrEqualTo(0.6f), "shield taller than tower+booster by more than 0.6 m: " + shield.size + " vs " + inner.size);
            Assert.That(over.z, Is.LessThanOrEqualTo(0.6f), "shield deeper (z) than tower+booster by more than 0.6 m: " + shield.size + " vs " + inner.size);
            Assert.That(inner.size.y, Is.GreaterThan(1.8f), "the booster must stand on a tower, not sit at its old 0.6 m hover");

            float alpha = t.Dome.sharedMaterial.GetColor("_BaseColor").a;
            Assert.That(alpha, Is.LessThanOrEqualTo(0.2f), "the shield must be see-through");

            Vector3 first = t.Line.GetPosition(0), last = t.Line.GetPosition(t.Line.positionCount - 1);
            Assert.That(Vector2.Distance(new Vector2(first.x, first.z), new Vector2(t.Root.transform.position.x, t.Root.transform.position.z)), Is.LessThanOrEqualTo(0.1f),
                "cable's first point must be at the tower");
            Assert.That(Vector2.Distance(new Vector2(last.x, last.z), new Vector2(t.Shed.position.x, t.Shed.position.z)), Is.LessThanOrEqualTo(1.5f),
                "cable's last point must be at the shed's edge (MV-1624: it ends at the visible footprint, no longer under the body)");
            int dots = t.Root.GetComponentsInChildren<Transform>(true).Count(x => x.name.StartsWith("Dot"));
            Assert.That(dots, Is.GreaterThanOrEqualTo(3), "cable needs >= 3 travelling dots");
        }
    }
}
