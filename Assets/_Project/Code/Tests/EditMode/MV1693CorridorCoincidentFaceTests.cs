using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Intro;
using MaxWorlds.Player;
using MaxWorlds.Rendering;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1693 (Lee, device): walking the World 1 -> World 2 transition the box-shaped wall structures
    /// beside Max shimmer. Builds the real W1 exit corridor and the real W2 arrival shell, then measures
    /// every pair of wall/floor renderers where at least one belongs to the join sequence: two renderers
    /// whose bounds have a face facing the same way within 1 cm of each other while overlapping in area
    /// z-fight. Guards MV-1693.
    /// </summary>
    public sealed class MV1693CorridorCoincidentFaceTests
    {
        private const float FaceTol = 0.01f;
        private const float MinOverlap = 0.01f;

        [SetUp]
        public void SetUp() => Cleanup();

        [TearDown]
        public void TearDown() => Cleanup();

        private static void Cleanup()
        {
            foreach (var s in Object.FindObjectsByType<WorldJoinSequence>(FindObjectsSortMode.None)) Object.DestroyImmediate(s.gameObject);
            foreach (var s in Object.FindObjectsByType<BackyardLighting>(FindObjectsSortMode.None)) Object.DestroyImmediate(s.gameObject);
            WorldJoinDressing.Clear();
            StormdrainKit.Clear();
            MaterialLibrary.Clear();
        }

        [Test]
        public void World1ToWorld2Corridor_HasNoCoincidentWallOrFloorFaces()
        {
            var failures = new List<string>();
            CheckExit(failures);
            CheckArrival(failures);
            Assert.IsEmpty(failures, "coincident wall/floor faces:\n" + string.Join("\n", failures));
        }

        private static void CheckExit(List<string> failures)
        {
            GameObject root = null, playerGo = null;
            try
            {
                WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World1);
                Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
                WorldTransitionEntry entry = WorldTransitions.For(0);
                WorldTransitions.ApplyExitDoorway(map, cfg, 0);
                root = new GameObject("MV1693 Exit Root");
                MapBuild built = MapRuntime.Build(map, root.transform);
                Physics.SyncTransforms();
                playerGo = new GameObject("MV1693 Max");
                playerGo.AddComponent<CharacterController>();
                playerGo.AddComponent<PlayerController>();
                playerGo.transform.position = new Vector3(-5000f, 0f, -5000f);

                WorldJoinSequence.OpenExitDoor(cfg, map, entry, 0, built.ExitGate);
                var seq = Object.FindFirstObjectByType<WorldJoinSequence>();
                Assert.IsNotNull(seq);
                Measure(seq.transform, "exit", failures);
            }
            finally
            {
                foreach (var s in Object.FindObjectsByType<WorldJoinSequence>(FindObjectsSortMode.None)) Object.DestroyImmediate(s.gameObject);
                if (playerGo != null) Object.DestroyImmediate(playerGo);
                if (root != null) Object.DestroyImmediate(root);
                foreach (var s in Object.FindObjectsByType<BackyardLighting>(FindObjectsSortMode.None)) Object.DestroyImmediate(s.gameObject);
                WorldJoinDressing.Clear();
            }
        }

        private static void CheckArrival(List<string> failures)
        {
            GameObject root = null, playerGo = null;
            WorldJoinSequence seq = null;
            try
            {
                WorldConfig toCfg = WorldLibrary.Load(WorldLibrary.World2);
                Assert.IsTrue(WorldMapLoader.TryLoad(toCfg, out MapData map, out string reason), reason);
                WorldTransitionEntry entry = WorldTransitions.For(0);
                root = new GameObject("MV1693 Arrival Root");
                MapBuild build = MapRuntime.Build(map, root.transform);
                StormdrainDressing.Dress(root.transform, map, build.Cover);
                Physics.SyncTransforms();
                playerGo = new GameObject("MV1693 Max");
                playerGo.AddComponent<CharacterController>();
                PlayerController player = playerGo.AddComponent<PlayerController>();

                seq = new GameObject("WorldJoinSequence (Arrival) MV1693").AddComponent<WorldJoinSequence>();
                seq.InitializeArrival(toCfg, map, entry, 0, player, null);
                Measure(seq.transform, "arrival", failures);
            }
            finally
            {
                if (seq != null) Object.DestroyImmediate(seq.gameObject);
                if (playerGo != null) Object.DestroyImmediate(playerGo);
                if (root != null) Object.DestroyImmediate(root);
                foreach (var s in Object.FindObjectsByType<BackyardLighting>(FindObjectsSortMode.None)) Object.DestroyImmediate(s.gameObject);
                WorldJoinDressing.Clear();
            }
        }

        private static void Measure(Transform seqRoot, string label, List<string> failures)
        {
            var own = new List<Renderer>();
            var others = new List<Renderer>();
            foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (!r.enabled) continue;
                string n = r.name;
                bool ownR = r.transform.IsChildOf(seqRoot);
                bool structural = r.GetComponentInParent<StructuralWall>() != null || r.GetComponent<StructuralFloor>() != null;
                if (ownR && (n.Contains("Floor") || n.Contains("Wall") || n.Contains("Bank") || n.Contains("Skirt"))) own.Add(r);
                else if (!ownR && structural) others.Add(r);
            }
            Assert.Greater(own.Count, 4, label + ": the sequence built no wall/floor renderers");

            for (int i = 0; i < own.Count; i++)
            {
                for (int j = i + 1; j < own.Count; j++) Compare(own[i], own[j], label, failures);
                foreach (var o in others) Compare(own[i], o, label, failures);
            }
        }

        private static void Compare(Renderer a, Renderer b, string label, List<string> failures)
        {
            Bounds A = a.bounds, B = b.bounds;
            for (int axis = 0; axis < 3; axis++)
            {
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                float ou = Mathf.Min(A.max[u], B.max[u]) - Mathf.Max(A.min[u], B.min[u]);
                float ov = Mathf.Min(A.max[v], B.max[v]) - Mathf.Max(A.min[v], B.min[v]);
                if (ou < MinOverlap || ov < MinOverlap) continue;
                if (Mathf.Abs(A.min[axis] - B.min[axis]) < FaceTol)
                    failures.Add($"{label}: '{a.name}' and '{b.name}' share a -{"XYZ"[axis]} face at {A.min[axis]:F3}/{B.min[axis]:F3} (overlap {ou:F2} x {ov:F2})");
                if (Mathf.Abs(A.max[axis] - B.max[axis]) < FaceTol)
                    failures.Add($"{label}: '{a.name}' and '{b.name}' share a +{"XYZ"[axis]} face at {A.max[axis]:F3}/{B.max[axis]:F3} (overlap {ou:F2} x {ov:F2})");
            }
        }
    }
}
