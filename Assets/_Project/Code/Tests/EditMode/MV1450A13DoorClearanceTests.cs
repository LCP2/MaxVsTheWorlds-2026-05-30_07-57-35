using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1450: a13's west gate g12 swings its solid leaf 100 degrees into a 3 m corridor, which used to
    /// leave 0.05 m and block the route into Lee's nested maze. The maze was translated 2 m east (data
    /// only). This builds the City, breaks g12, finishes the hinge swing, and sweeps a Bruiser-sized
    /// capsule (r 0.55) up the corridor along x = 90.0. Guards MV-1450.
    /// </summary>
    public sealed class MV1450A13DoorClearanceTests
    {
        private static readonly (string, float, float)[] Expected =
        {
            ("a13_c28", 129.15f, 233.53f),
            ("a13_c33", 102.5f, 235.0f),
            ("a13_c34", 115.5f, 220.5f),
            ("a13_c35", 127.5f, 237.5f),
            ("a13_c36", 107.5f, 235.5f),
            ("a13_c37", 115.5f, 224.5f),
            ("a13_c38", 122.5f, 237.5f),
            ("a13_c39", 113.5f, 234.0f),
            ("a13_c40", 115.5f, 227.5f),
            ("a13_c41", 116.5f, 237.5f),
            ("a13_c42", 112.0f, 246.5f),
            ("a13_c43", 112.5f, 249.5f),
            ("a13_c44", 114.5f, 253.5f),
            ("a13_c45", 102.5f, 255.5f),
            ("a13_w2", 103.5f, 247.5f),
            ("a13_w3", 104.5f, 221.5f),
            ("a13_w4", 104.5f, 248.5f),
            ("a13_w5", 108.5f, 226.5f),
            ("a13_w6", 108.5f, 244.5f),
            ("a13_w7", 109.5f, 225.5f),
            ("a13_w8", 109.5f, 245.5f),
            ("a13_w9", 114.5f, 245.5f),
            ("a13_w10", 115.5f, 244.5f),
            ("a13_w11", 119.5f, 225.5f),
            ("a13_w12", 119.5f, 248.5f),
            ("a13_w13", 120.5f, 226.5f),
            ("a13_w14", 120.5f, 247.5f),
            ("a13_w15", 125.5f, 221.5f),
            ("a13_w16", 125.5f, 251.5f),
            ("a13_w19", 124.5f, 252.5f),
            ("a13_w20", 126.5f, 222.5f),
            ("a13_w21", 103.5f, 222.5f),
            ("a13_w18", 126.5f, 250.5f),
            ("a13_rep1_pylon2", 135.223f, 232.597f),
            ("a13_rep1_pylon1", 114.9f, 229.5f),
            ("a13_rep2_pylon1", 135.293f, 245.326f),
            ("a13_rep2_pylon2", 115.1f, 232.5f)
        };

        private static Transform FindById(Transform root, string id)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == id) return t;
            return null;
        }

        [Test]
        public void A13OpenedWestDoorLeavesTheCorridorIntoTheMazeWalkable()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsNotNull(cfg, "City config failed to load");
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
            Assert.IsTrue(MapValidation.Validate(map, out string vReason), vReason);

            var root = new GameObject("MV1450 Probe Root");
            try
            {
                MapBuild built = MapRuntime.Build(map, root.transform);
                Assert.IsTrue(built.Actors.TryGetValue("g12", out GameObject g12) && g12 != null, "g12 not built");
                var gate = g12.GetComponent<AreaGate>();
                gate.ForceOpen();
                gate.Tick(10f); // run the hinge swing to completion
                Physics.SyncTransforms(); // autoSyncTransforms is off project-wide

                int blocked = 0;
                float firstBlockedZ = float.NaN;
                for (float z = 205f; z <= 220f; z += 0.1f)
                {
                    Vector3 p1 = new Vector3(90f, 0.65f, z), p2 = new Vector3(90f, 1.45f, z);
                    if (Physics.CheckCapsule(p1, p2, 0.55f, ~0, QueryTriggerInteraction.Ignore))
                    {
                        if (blocked == 0) firstBlockedZ = z;
                        blocked++;
                    }
                }
                Assert.AreEqual(0, blocked,
                    $"capsule r0.55 along x=90 blocked at {blocked} steps, first at z={firstBlockedZ:F1}");

                // Built a13 cover and pylons sit within 0.05 m of the data file's positions.
                foreach (var (id, x, z) in Expected)
                {
                    Transform t = FindById(root.transform, id);
                    Assert.IsNotNull(t, $"{id} not built");
                    Vector3 pos = t.position;
                    Assert.LessOrEqual(Mathf.Abs(pos.x - x), 0.05f, $"{id} x {pos.x} vs {x}");
                    Assert.LessOrEqual(Mathf.Abs(pos.z - z), 0.05f, $"{id} z {pos.z} vs {z}");
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

    }
}
