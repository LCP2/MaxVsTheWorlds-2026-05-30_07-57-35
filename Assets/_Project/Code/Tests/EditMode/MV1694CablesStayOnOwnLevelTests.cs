using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Factories;
using MaxWorlds.Pickups;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1694 (the one new test): a booster tether and a pylon cable whose sources stand on the y=0 floor stay on that floor even
    /// when a deck (collider + renderer, top y=1.5) spans their whole path - every resolved cable point is below y=0.5.
    /// Tier 2: resolved cable points. Guards MV-1694 (sole guard on a known defect - exempt from culling): the drape took the
    /// highest surface under the cable, lifting it onto the deck above Max's floor.
    /// </summary>
    public sealed class MV1694CablesStayOnOwnLevelTests
    {
        private readonly System.Collections.Generic.List<GameObject> _made = new System.Collections.Generic.List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            ShedDeviceTethers.Reset();
            Pylon.ResetRegistry();
            foreach (GameObject g in _made) if (g != null) Object.DestroyImmediate(g);
            _made.Clear();
        }

        private GameObject Box(string n, Vector3 pos, Vector3 size, bool renderer)
        {
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = n; g.transform.position = pos; g.transform.localScale = size;
            if (!renderer) Object.DestroyImmediate(g.GetComponent<MeshRenderer>());
            _made.Add(g);
            return g;
        }

        [Test]
        public void TetherAndPylonCable_OnTheGroundFloor_StayBelowADeckAbove_MV1694()
        {
            ShedDeviceTethers.Reset(); Pylon.ResetRegistry();
            Box("Floor", new Vector3(0f, -0.1f, 0f), new Vector3(40f, 0.2f, 20f), false);
            Box("Deck", new Vector3(4f, 1.5f, 0f), new Vector3(24f, 0.2f, 14f), true);
            GameObject shedGo = Box("Shed", new Vector3(8f, 0.4f, 0f), new Vector3(1.6f, 0.8f, 1.6f), true);

            var t = new ShedDeviceTether { ShedId = "S", Shed = shedGo.transform, Alive = () => true, DevicePos = new Vector3(0f, 0f, 3f) };
            ShedDeviceTethers.Register(t);
            ShedDeviceTethers.BuildVisuals(t);
            _made.Add(t.Root);
            ShedDeviceTethers.EnableSurfaceDrape(t, syncTransforms: true);

            var pylonGo = new GameObject("Pylon");
            _made.Add(pylonGo);
            pylonGo.transform.position = new Vector3(0f, WorldMapLoader.PylonHeight * 0.5f, -3f);
            var pylon = pylonGo.AddComponent<Pylon>();
            pylon.Build();
            pylon.SetFeedTarget(shedGo.transform);

            float tetherMax = float.MinValue, pylonMax = float.MinValue;
            foreach (Vector3 p in t.DrapedPoints) tetherMax = Mathf.Max(tetherMax, p.y);
            for (float d = 0f; d < 30f; d += 0.25f) pylonMax = Mathf.Max(pylonMax, pylon.PointAlongCable(d).y);
            Assert.Less(tetherMax, 0.5f, "tether cable rose onto the deck (max y)");
            Assert.Less(pylonMax, 0.5f, "pylon cable rose onto the deck (max y)");
        }
    }
}
