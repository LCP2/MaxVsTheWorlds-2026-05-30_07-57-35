using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1681: a pylon-fed shed is completely immune while any feeding pylon stands; when the last pylon
    /// dies the shed detonates 1.0 s later through its ordinary destroyed path (census, gate, reward).
    /// Resolved values only (IsAlive, HP, census count).
    /// </summary>
    public sealed class MV1681DetonationTests
    {
        private GameObject _shed, _p1, _p2;

        [SetUp]
        public void SetUp() { FactoryCensus.Reset(); Pylon.ResetRegistry(); }

        [TearDown]
        public void TearDown()
        {
            if (_shed != null) Object.DestroyImmediate(_shed);
            if (_p1 != null) Object.DestroyImmediate(_p1);
            if (_p2 != null) Object.DestroyImmediate(_p2);
            Pylon.ResetRegistry(); FactoryCensus.Reset();
            LogAssert.ignoreFailingMessages = false;
        }

        private static Pylon MakePylon(ref GameObject go, string id, string feeds)
        {
            go = new GameObject(id);
            var p = go.AddComponent<Pylon>();
            p.Build();
            p.SetId(id);
            p.Configure(feeds);
            return p;
        }

        [Test]
        public void ShedIsImmuneWhilePylonsStand_AndDetonatesOneSecondAfterTheLastPylonDies_MV1681()
        {
            LogAssert.ignoreFailingMessages = true; // MowerHutch.BuildCore's edit-mode-illegal Destroy, as MV456ShedFaucetTests
            _shed = new GameObject("s1");
            var shed = _shed.AddComponent<MowerHutch>();
            typeof(MowerHutch).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(shed, null);
            shed.SetId("s1");
            Pylon p1 = MakePylon(ref _p1, "p1", "s1");
            Pylon p2 = MakePylon(ref _p2, "p2", "s1");

            float hp = shed.Normalized;
            shed.TakeDamage(new DamageInfo(shed.AuthoredMax + 1000f, Vector3.zero, Vector3.forward, Team.Player));
            Assert.IsTrue(shed.IsAlive, "pylons stand: a lethal hit must not kill the shed");
            Assert.AreEqual(hp, shed.Normalized, 1e-6f, "pylons stand: the shed's health must be unchanged");

            var kill = new DamageInfo(p1.MaxHealth + 1f, Vector3.zero, Vector3.down, Team.Player);
            p1.TakeDamage(kill);
            shed.TickDetonation(2f);
            Assert.IsTrue(shed.IsAlive, "one pylon still stands: no detonation");

            p2.TakeDamage(kill);
            shed.TickDetonation(0.5f);
            Assert.IsTrue(shed.IsAlive, "0.5 s into the fuse the shed is still alive");
            shed.TickDetonation(0.6f);
            Assert.IsFalse(shed.IsAlive, "1.1 s after the last pylon died the shed has detonated");
            Assert.AreEqual(1, FactoryCensus.Destroyed, "the census reports the shed destroyed through its existing path");
        }
    }
}
