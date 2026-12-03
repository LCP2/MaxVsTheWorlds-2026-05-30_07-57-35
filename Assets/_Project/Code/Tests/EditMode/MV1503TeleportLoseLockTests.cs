using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.UI;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1503 — after Max teleports, ranged robots lose their lock for 1 s. ONE test (MV-465 Rule 1), Tier 2
    /// resolved state, driven through the weapons' own public Tick seams (Arc Striker battery, Marksman rifle,
    /// ORBITAL battery + its missiles) and the real <see cref="HudSignals.MaxTeleported"/> event. Fails on the
    /// base commit (no lose-lock exists there; the Arc Striker mark and the Marksman aim survive the teleport).
    /// </summary>
    public sealed class MV1503TeleportLoseLockTests
    {
        private sealed class StubMax : MonoBehaviour, IDamageable
        {
            public float Damage;
            public bool IsAlive => true;
            public Team Team => Team.Player;
            public void TakeDamage(in DamageInfo info) => Damage += info.Amount;
        }

        private const float Dt = 0.02f;
        private GameObject _maxGo;
        private readonly List<ArcStrikerBattery> _arcs = new List<ArcStrikerBattery>();
        private readonly List<MarksmanRifle> _rifles = new List<MarksmanRifle>();

        [TearDown]
        public void TearDown()
        {
            DevTuning.Reset();
            OrbitalMissile.DestroyPoolForTests();
            foreach (var a in _arcs) a.Dispose();
            foreach (var r in _rifles) r.Dispose();
            _arcs.Clear(); _rifles.Clear();
            if (_maxGo != null) Object.DestroyImmediate(_maxGo);
        }

        private sealed class Rig
        {
            public ArcStrikerBattery Arc = new ArcStrikerBattery();
            public MarksmanRifle Rifle = new MarksmanRifle();
            public OrbitalBattery Orbital = new OrbitalBattery();
            public BolterBolt Bolt;
        }

        private void Step(Rig r, bool arcAndRifleOn)
        {
            Transform max = _maxGo.transform;
            if (arcAndRifleOn)
            {
                r.Arc.Tick(Dt, Vector3.zero, max, true);
                if (r.Rifle.Tick(Dt, Vector3.zero, max, true, true, 0.5f)) r.Bolt = r.Rifle.LastBolt;
                else if (r.Bolt == null) r.Bolt = r.Rifle.LastBolt;
            }
            r.Orbital.Tick(Dt, Vector3.zero, max, 0);
            foreach (OrbitalMissile m in new List<OrbitalMissile>(r.Orbital.Live)) m.Tick(Dt);
            if (r.Bolt != null) r.Bolt.Tick(Dt);
        }

        [Test]
        public void Teleport_CancelsRangedTelegraphs_LocksNewOnesForOneSecond_ThenTheyReturn_MV1503()
        {
            LogAssert.ignoreFailingMessages = true;   // a fired bolt/missile's Destroy is edit-mode-illegal (MV-1105)
            try
            {
                _maxGo = new GameObject("MV1503 Max") { tag = "Player" };
                var max = _maxGo.AddComponent<StubMax>();
                _maxGo.transform.position = new Vector3(11f, 0f, 0f);

                var rig = new Rig();
                _arcs.Add(rig.Arc); _rifles.Add(rig.Rifle);

                // The ORBITAL spins up and is mid tube-glow; the Arc Striker and Marksman then start telegraphs.
                for (int i = 0; i < 83; i++) Step(rig, false);                 // t = 1.66 s
                for (int i = 0; i < 12; i++) Step(rig, true);                  // t = 1.90 s
                Assert.IsTrue(rig.Arc.IsMarking, "setup: the Arc Striker is mid-mark");
                Assert.IsTrue(rig.Rifle.IsAiming, "setup: the Marksman is mid-aim");
                Assert.Greater(rig.Orbital.GlowProgress, 0f, "setup: the ORBITAL's tube is mid-glow");
                int launchedBefore = rig.Orbital.Launched;
                Assert.AreEqual(0f, max.Damage, "setup: nothing has hit Max yet");

                // Max teleports to a point still inside all three ranges (11 m).
                Vector3 from = _maxGo.transform.position, to = new Vector3(0f, 0f, 11f);
                _maxGo.transform.position = to;
                HudSignals.EmitMaxTeleported(from, to);
                Step(rig, true);

                Assert.IsFalse(rig.Arc.IsMarking, "the Arc Striker's in-progress mark was cancelled");
                Assert.IsFalse(rig.Rifle.IsAiming, "the Marksman's in-progress aim was cancelled");
                Assert.AreEqual(0f, rig.Orbital.GlowProgress, "the ORBITAL's tube charge restarted from zero");

                // 0.94 s of lock: nothing starts, nothing launches, nothing hurts Max.
                for (int i = 0; i < 46; i++)
                {
                    Step(rig, true);
                    Assert.IsFalse(rig.Arc.IsMarking, $"tick {i}: no new Arc Striker mark");
                    Assert.IsFalse(rig.Rifle.IsAiming, $"tick {i}: no new Marksman aim");
                    Assert.AreEqual(launchedBefore, rig.Orbital.Launched, $"tick {i}: no new ORBITAL launch");
                    Assert.AreEqual(0f, max.Damage, $"tick {i}: nothing damaged Max inside the window");
                }

                // After the window they return, aimed at his new spot, and at least one hits within 4 s.
                bool hit = false;
                for (int i = 0; i < 200 && !hit; i++) { Step(rig, true); hit = max.Damage > 0f; }
                Assert.IsTrue(hit, "a ranged robot hits Max within 4 s of the window ending");

                // Slider at 0: the old instant behaviour returns (the telegraphs survive a teleport).
                DevTuning.TeleportLoseLockSeconds = 0f;
                _maxGo.transform.position = new Vector3(11f, 0f, 0f);
                var rig2 = new Rig();
                _arcs.Add(rig2.Arc); _rifles.Add(rig2.Rifle);
                for (int i = 0; i < 15; i++) Step(rig2, true);
                Assert.IsTrue(rig2.Arc.IsMarking && rig2.Rifle.IsAiming, "setup (slider 0): both mid-telegraph");
                _maxGo.transform.position = to;
                HudSignals.EmitMaxTeleported(from, to);
                Step(rig2, true);
                Assert.IsTrue(rig2.Arc.IsMarking, "slider 0: the Arc Striker keeps its mark");
                Assert.IsTrue(rig2.Rifle.IsAiming, "slider 0: the Marksman keeps its aim");
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }
        }
    }
}
