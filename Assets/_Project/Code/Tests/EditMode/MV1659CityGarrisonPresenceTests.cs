using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1659: City robots stopped appearing from a19 on. Guards that every City area's authored
    /// garrison is present, alive and unparked when Max walks in, whatever order the gates opened in
    /// (CurrentArea was a high-water mark, so a higher gate opening early left lower areas unfilled).</summary>
    public sealed class MV1659CityGarrisonPresenceTests
    {
        private GameObject _directorGo, _playerGo;
        private Camera[] _suppressed;

        [SetUp]
        public void SetUp()
        {
            DevTuning.Reset();
            RobotEnemy.ResetRegistry();
            _suppressed = CameraTestUtil.SuppressAmbientMainCameras();
        }

        [TearDown]
        public void TearDown()
        {
            GameObject bodies = GameObject.Find("Area Robots");
            if (bodies != null) Object.DestroyImmediate(bodies);
            if (_directorGo != null) Object.DestroyImmediate(_directorGo);
            if (_playerGo != null) Object.DestroyImmediate(_playerGo);
            CameraTestUtil.RestoreAmbientMainCameras(_suppressed);
            RobotEnemy.ResetRegistry();
            DevTuning.Reset();
        }

        private string Walk(bool openNextGateFirst)
        {
            WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsTrue(WorldMapLoader.TryLoad(city, out MapData map, out string why), why);

            _directorGo = new GameObject("Area Accumulation");
            var director = _directorGo.AddComponent<AreaAccumulationDirector>();
            director.ConfigureWorld(city);
            director.Configure(map, System.Array.Empty<CoverPiece>());

            _playerGo = new GameObject("Max");
            typeof(AreaAccumulationDirector).GetField("_target", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(director, _playerGo.transform);
            MethodInfo update = typeof(AreaAccumulationDirector).GetMethod("Update", BindingFlags.NonPublic | BindingFlags.Instance);

            var sb = new StringBuilder();
            // Variant: every gate ahead (stray fire) is opened, farthest first, BEFORE Max crosses anywhere.
            if (openNextGateFirst)
                for (int g = 30; g >= 3; g--) director.EnterArea(g);
            for (int k = 2; k <= 30; k++)
            {
                director.EnterArea(k);   // gate g(k) Opened (a no-op if it already was)
                MapZone z = map.Zone($"area{k}");
                _playerGo.transform.position = new Vector3(z.x, 0f, z.z);
                update.Invoke(director, null);

                int expected = city.AreaByIndex(k).garrison?.Length ?? 0;
                int found = 0, parked = 0;
                foreach (RobotEnemy r in RobotEnemy.All)
                {
                    if (r == null || !r.IsAlive || r.AreaIndex != k) continue;
                    if (r.gameObject.activeSelf) found++; else parked++;
                }
                if (found < expected) sb.Append($"a{k}: expected {expected}, found {found}, parked {parked}\n");
            }
            return sb.ToString();
        }

        [Test]
        public void CityGarrisons_ArePresentOnArrival_InOrderAndWithEachNextGateOpenedFirst()
        {
            string inOrder = Walk(false);
            Assert.IsEmpty(inOrder, "in-order walk:\n" + inOrder);
            TearDown(); SetUp();
            string early = Walk(true);
            Assert.IsEmpty(early, "next-gate-first walk:\n" + early);
        }
    }
}
