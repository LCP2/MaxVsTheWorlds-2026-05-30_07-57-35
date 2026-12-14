using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.VFX;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Factories;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1631 (the one new test): in the real World 2 map, after the real door install (FactoryDoorway.Install, which a live boot runs at
    /// AfterSceneLoad, after the map and its tether cables exist), every booster-carrying machine's cable is still drawn - CableRoot
    /// active, the neon line and its under-stroke enabled with >= 2 positions, starting at its own tower and ending at its own shed's
    /// footprint - and the visible cables per area equal that area's booster count. Tier 2: resolved renderer state.
    /// Guards MV-1631 (sole guard on a known defect - exempt from culling): FactoryDoorway.SuppressConflictingDressing switched the
    /// long cable renderers off whenever they crossed a replicator's entry-ramp footprint.
    /// </summary>
    public sealed class MV1631World2TetherCablesVisibleTests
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
            foreach (FactoryDoorway d in new List<FactoryDoorway>(FactoryDoorway.AllDoors))
                if (d != null) Object.DestroyImmediate(d.gameObject);
            ShedDeviceTethers.Reset();
            foreach (var p in Object.FindObjectsByType<Pickup>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Object.DestroyImmediate(p.gameObject);
            foreach (var d in Object.FindObjectsByType<PickupDirector>(FindObjectsSortMode.None)) Object.DestroyImmediate(d.gameObject);
            if (_root != null) Object.DestroyImmediate(_root);
            RigBoard.UseWorld(0); RigBoard.ResetForTests();
            RigState.Reset(); PendingMorphingModule.Reset();
            MapRuntime.WorldStartLockedFamilies = -1; MapRuntime.WorldStartBoosterThinning = null;
        }

        [Test]
        public void World2_EveryBoosterTether_KeepsItsCableDrawnAfterDoorsInstall()
        {
            LogAssert.ignoreFailingMessages = true;
            int world2 = WorldCatalog.IndexOf(WorldIds.Stormdrain);
            BackyardPath.PrepareDeviceBudget(world2);
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.KeyForIndex(world2));
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
            _root = new GameObject("MV1631 root");
            MapBuild built = MapRuntime.Build(map, _root.transform);
            foreach (Replicator r in built.Replicators) r.Build();
            foreach (ShedDeviceTether t in ShedDeviceTethers.All)
                if (t.Line != null) ShedDeviceTethers.EnableSurfaceDrape(t, syncTransforms: true);
            FactoryDoorway.Install();   // a live boot builds the doors after the map (and its cables) exist

            var problems = new List<string>();
            var visibleByArea = new SortedDictionary<int, int>();
            var boostersByArea = new SortedDictionary<int, int>();
            foreach (ShedDeviceTether t in ShedDeviceTethers.All)
            {
                if (t.Line == null) continue;   // a machine without a booster correctly has no cable
                boostersByArea[t.Area] = boostersByArea.TryGetValue(t.Area, out int b) ? b + 1 : 1;
                bool drawn = t.CableRoot != null && t.CableRoot.gameObject.activeInHierarchy && t.Line.enabled
                             && t.LineUnder != null && t.LineUnder.enabled && t.Line.positionCount >= 2;
                foreach (Transform dot in t.Dots) if (dot.GetComponent<Renderer>() is Renderer dr && !dr.enabled) drawn = false;
                if (!drawn) { problems.Add(t.ShedId + ": cable not drawn (line.enabled=" + t.Line.enabled + ", under.enabled=" + (t.LineUnder != null && t.LineUnder.enabled) + ")"); continue; }
                visibleByArea[t.Area] = visibleByArea.TryGetValue(t.Area, out int v) ? v + 1 : 1;

                Vector3 first = t.Line.GetPosition(0), last = t.Line.GetPosition(t.Line.positionCount - 1);
                float toTower = Vector2.Distance(new Vector2(first.x, first.z), new Vector2(t.Root.transform.position.x, t.Root.transform.position.z));
                Bounds fp = default; bool any = false;
                foreach (Renderer r in t.Shed.GetComponentsInChildren<Renderer>(false))
                { if (r is LineRenderer) continue; if (!any) { fp = r.bounds; any = true; } else fp.Encapsulate(r.bounds); }
                float toShed = any ? Mathf.Sqrt(fp.SqrDistance(new Vector3(last.x, fp.center.y, last.z))) : Vector3.Distance(last, t.Shed.position);
                if (toTower > 0.5f) problems.Add(t.ShedId + ": cable starts " + toTower.ToString("0.00") + " m from its tower");
                if (toShed > 1.5f) problems.Add(t.ShedId + ": cable ends " + toShed.ToString("0.00") + " m from its own shed");
            }

            Assert.IsEmpty(problems, string.Join("\n", problems.Take(40)));
            var expected = new Dictionary<int, int> { { 6, 1 }, { 11, 2 }, { 12, 2 }, { 13, 3 }, { 14, 3 }, { 18, 2 }, { 19, 3 }, { 21, 3 }, { 27, 2 } };
            foreach (var kv in expected)
            {
                boostersByArea.TryGetValue(kv.Key, out int have); visibleByArea.TryGetValue(kv.Key, out int vis);
                Assert.AreEqual(kv.Value, have, "a" + kv.Key + " booster count");
                Assert.AreEqual(kv.Value, vis, "a" + kv.Key + " visible cables");
            }
            foreach (var kv in boostersByArea)
                Assert.AreEqual(kv.Value, visibleByArea.TryGetValue(kv.Key, out int vv) ? vv : 0, "a" + kv.Key + " visible cables equal its booster count");
        }
    }
}
