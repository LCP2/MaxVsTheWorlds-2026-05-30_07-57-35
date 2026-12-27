using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1685 (Mothership linked pylons): once the first pylon of a device falls, every pylon of that device must fall within
    /// the window or the fallen ones rebuild at full HP. Resolved values only (IsAlive, LiveFeedersOf, current/max HP).
    /// </summary>
    public sealed class MV1685LinkedPylonWindowTests
    {
        private GameObject _g1, _g2;

        [SetUp]
        public void SetUp() { Pylon.ResetRegistry(); LinkedPylonWindow.Seconds = 6f; }

        [TearDown]
        public void TearDown()
        {
            if (_g1 != null) Object.DestroyImmediate(_g1);
            if (_g2 != null) Object.DestroyImmediate(_g2);
            Pylon.ResetRegistry();
        }

        private static Pylon Make(ref GameObject go, string id)
        {
            go = new GameObject(id);
            var p = go.AddComponent<Pylon>();
            p.Build();
            p.SetId(id);
            p.Configure("c1");
            return p;
        }

        [Test]
        public void FallenPylonsRebuildWhenTheWindowEndsWithAPylonStanding_AndStayDownWhenTheLastFallsInTime_MV1685()
        {
            Pylon p1 = Make(ref _g1, "p1");
            Pylon p2 = Make(ref _g2, "p2");
            var kill = new DamageInfo(p1.MaxHealth + 1f, Vector3.zero, Vector3.down, Team.Player);

            p1.TakeDamage(kill);
            LinkedPylonWindow.Tick(5.9f);
            p2.TakeDamage(kill);
            LinkedPylonWindow.Tick(1f);
            Assert.AreEqual(0, Pylon.LiveFeedersOf("c1"), "the last pylon fell inside the window: nothing rebuilds, the device detonates");

            // reset: both stand again, then only p1 falls and p2 outlasts the window
            p1.Heal(1f); p2.Heal(1f);
            Assert.AreEqual(2, Pylon.LiveFeedersOf("c1"));
            p1.TakeDamage(kill);
            LinkedPylonWindow.Tick(6.1f);
            Assert.IsTrue(p1.IsAlive, "the window ended with p2 standing: p1 rebuilds");
            Assert.AreEqual(p1.MaxHealth, p1.HealthCurrent, 1e-4f, "p1 rebuilds at full health");
        }
    }
}
