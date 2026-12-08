using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Intro;
using MaxWorlds.Player;
using MaxWorlds.Rendering;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1558: arriving in World 2 through the World 1 -> World 2 corridor, Max stood in the arrival
    /// shell with no walkable opening into the entry stub. Boots World 2 through the production path,
    /// runs the arrival setup from World 1, then measures the opening: no non-trigger collider may sit
    /// in the door-mouth box, and a CharacterController-sized capsule cast from the arrival start
    /// toward the stub centre must be unobstructed.
    /// </summary>
    public sealed class MV1558ArrivalOpeningTests
    {
        private GameObject _hostGo, _camGo, _playerGo;
        private WorldJoinSequence _sequence;

        [SetUp]
        public void SetUp()
        {
            foreach (var s in Object.FindObjectsByType<WorldJoinSequence>(FindObjectsSortMode.None)) Object.DestroyImmediate(s.gameObject);
            foreach (var s in Object.FindObjectsByType<BackyardLighting>(FindObjectsSortMode.None)) Object.DestroyImmediate(s.gameObject);
            _camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            _camGo.AddComponent<Camera>();
            _hostGo = new GameObject("MV1558 host");
        }

        [TearDown]
        public void TearDown()
        {
            if (_sequence != null) Object.DestroyImmediate(_sequence.gameObject);
            if (_playerGo != null) Object.DestroyImmediate(_playerGo);
            if (_camGo != null) Object.DestroyImmediate(_camGo);
            if (_hostGo != null) Object.DestroyImmediate(_hostGo);
            foreach (var s in Object.FindObjectsByType<BackyardLighting>(FindObjectsSortMode.None)) Object.DestroyImmediate(s.gameObject);
            RenderSettings.fog = false;
            WorldJoinDressing.Clear();
            StormdrainKit.Clear();
            MaterialLibrary.Clear();
        }

        [Test]
        public void World2Arrival_OpensAWalkableGapIntoTheEntryStub()
        {
            WorldConfig toCfg = WorldLibrary.Load(WorldLibrary.World2);
            Assert.IsNotNull(toCfg);
            Assert.IsTrue(WorldMapLoader.TryLoad(toCfg, out MapData map, out string reason), reason);
            WorldTransitionEntry entry = WorldTransitions.For(0);
            Vector2 mouth = entry.ArrivalDoorMouth(toCfg);

            MapBuild build = MapRuntime.Build(map, _hostGo.transform);
            StormdrainDressing.Dress(_hostGo.transform, map, build.Cover);
            foreach (AreaGate gate in Object.FindObjectsByType<AreaGate>(FindObjectsSortMode.None))
                gate.ApplyStormdrainGateSkin();

            _playerGo = new GameObject("Max");
            _playerGo.AddComponent<CharacterController>();
            PlayerController player = _playerGo.AddComponent<PlayerController>();
            _sequence = new GameObject("WorldJoinSequence (Arrival)").AddComponent<WorldJoinSequence>();
            _sequence.InitializeArrival(toCfg, map, entry, 0, player, () => { });
            // This EditMode harness never fires Awake on AddComponent (production does), so ForceOpen()
            // inside InitializeArrival was a no-op: run Awake, open the door for real, finish its swing.
            typeof(AreaGate).GetMethod("Awake", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(_sequence.DoorGate, null);
            _sequence.DoorGate.ForceOpen();
            _sequence.DoorGate.Tick(10f);
            Physics.SyncTransforms();

            bool alongX = entry.ArrivalWall == Wall.N || entry.ArrivalWall == Wall.S;
            Vector3 outward = entry.ArrivalWall switch
            {
                Wall.N => Vector3.forward, Wall.S => Vector3.back, Wall.E => Vector3.right, _ => Vector3.left,
            };
            float half = 0.12f + 0.05f;   // wall thickness plus a hair
            // Box: corridor wide across the wall, spanning the wall thickness along it, 0.2..1.8 m high.
            Vector3 center = new Vector3(mouth.x, 1.0f, mouth.y);
            Vector3 halfExt = alongX
                ? new Vector3(WorldTransitionEntry.CorridorWidth * 0.5f - 0.1f, 0.8f, half)
                : new Vector3(half, 0.8f, WorldTransitionEntry.CorridorWidth * 0.5f - 0.1f);
            var blockers = Physics.OverlapBox(center, halfExt, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)
                .Where(c => !c.transform.IsChildOf(_playerGo.transform))
                .Select(c => $"{c.name} ({c.GetType().Name}) under '{c.transform.root.name}' bounds {c.bounds}")
                .ToList();
            Assert.IsEmpty(blockers, "colliders in the arrival door-mouth opening at " + mouth + ": " + string.Join(" | ", blockers));

            Vector3 start = _playerGo.transform.position;
            Vector3 toStub = new Vector3(mouth.x, start.y, mouth.y) - outward * 3f;
            Vector3 dir = (toStub - start).normalized;
            float dist = Vector3.Distance(start, toStub);
            const float r = 0.35f;
            bool hit = Physics.CapsuleCast(start + Vector3.up * r, start + Vector3.up * (1.8f - r), r, dir, out RaycastHit h, dist,
                ~0, QueryTriggerInteraction.Ignore);
            Assert.IsFalse(hit, hit ? $"capsule cast from the arrival start hit '{h.collider.name}' at {h.distance:F2} m" : "");
        }
    }
}
