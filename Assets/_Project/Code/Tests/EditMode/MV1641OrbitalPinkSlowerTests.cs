using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Player;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1641 - ORBITAL missiles are always the pink orb (even with Bright set), 20% slower, one hit on Max costs 6%.</summary>
    public sealed class MV1641OrbitalPinkSlowerTests
    {
        private static readonly Vector3 RigOrigin = new Vector3(0f, 500f, 0f);
        private GameObject _max;

        [TearDown]
        public void TearDown()
        {
            DevTuning.Reset();
            OrbitalMissile.DestroyPoolForTests();
            if (_max != null) Object.DestroyImmediate(_max);
        }

        private static void InvokeAwake(Object c) =>
            c.GetType().GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(c, null);

        [Test]
        public void BrightBattery_FiresPinkOrb_AtSlowerSpeed_AndHitCostsSixPercent()
        {
            DevTuning.Reset();
            DevTuning.PlayerMaxHealth = 500f;
            OrbitalMissile.DestroyPoolForTests();
            _max = new GameObject("MV-1641 Max", typeof(CharacterController), typeof(PlayerController), typeof(PlayerHealth));
            _max.transform.position = RigOrigin;
            InvokeAwake(_max.GetComponent<PlayerController>());
            var health = _max.GetComponent<PlayerHealth>();
            InvokeAwake(health);
            Assert.AreEqual(500f, health.Max, 0.01f, "rig max health");
            Physics.SyncTransforms();

            var battery = new OrbitalBattery { Bright = true };
            Vector3 feet = RigOrigin + new Vector3(0f, 0f, 8f);
            for (int i = 0; i < 400 && battery.Launched == 0; i++) battery.Tick(0.05f, feet, _max.transform, 0);
            Assert.AreEqual(1, battery.Launched, "the battery launched a real missile");

            OrbitalMissile m = battery.Live[0];
            var body = (MeshRenderer)typeof(OrbitalMissile).GetField("_bodyR", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(m);
            Color c = HostileShotLook.MaterialColor(body.sharedMaterial);
            Assert.AreEqual(OrbitalMissile.BallColor.r, c.r, 0.01f, "body red");
            Assert.AreEqual(OrbitalMissile.BallColor.g, c.g, 0.01f, "body green");
            Assert.AreEqual(OrbitalMissile.BallColor.b, c.b, 0.01f, "body blue");
            Assert.AreEqual(5.2f, OrbitalTuning.MissileSpeed, 0.0001f, "missile speed");

            float before = health.Current;
            m.transform.position = RigOrigin + new Vector3(0.2f, 1.7f, 0f);
            m.Tick(0.01f);
            Assert.AreEqual(0.06f * 500f, before - health.Current, 0.01f * 500f, "one hit at 500 max health");
        }
    }
}
