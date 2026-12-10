using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1592: a pylon-shielded relay's guns are shielded too. Resolved values only (HP deltas).
    /// Fails on the base commit (e14201e): the body hit is redirected into a fitting and the direct
    /// fitting hit lands, so HP changes while a live pylon feeds the relay.
    /// // Guards MV-1592
    /// </summary>
    public sealed class MV1592PylonShieldCoversGunsTests
    {
        private const float OriginX = 98000f;
        private const float OriginZ = 113000f;
        private const string RelayId = "a1_relay";

        private GameObject _root;
        private GameObject _fa, _fb;
        private Camera[] _suppressed;

        [SetUp]
        public void SetUp() { DevTuning.Reset(); EnemyNavigation.Reset(); _suppressed = CameraTestUtil.SuppressAmbientMainCameras(); }

        [TearDown]
        public void TearDown()
        {
            if (_fa != null) Object.DestroyImmediate(_fa);
            if (_fb != null) Object.DestroyImmediate(_fb);
            if (_root != null) Object.DestroyImmediate(_root);
            CameraTestUtil.RestoreAmbientMainCameras(_suppressed);
            EnemyNavigation.Reset(); DevTuning.Reset();
        }

        /// <summary>Stub (entry, empty) -> "a1" (one relay, one pylon feeding it) — same minimal
        /// two-area skeleton <c>MV1294PylonLiveFeedersTests.BuildWorld</c> uses.</summary>
        private static WorldConfig BuildWorld() => new WorldConfig
        {
            world = "MV-1592 Test World",
            dials = new WorldDials
            {
                areaCount = 1, baseThreat = 0f, threatGrowth = 0f,
                pacingRhythm = new[] { 1f }, powerupCadence = 99,
            },
            areas = new[]
            {
                new WorldArea
                {
                    id = "stub", index = 0, role = "entry",
                    origin = new WorldAreaOrigin { x = OriginX - 2f, z = OriginZ - 6f },
                    size = new WorldAreaSize { w = 4f, d = 6f },
                },
                new WorldArea
                {
                    id = "a1", index = 1, role = "normal",
                    origin = new WorldAreaOrigin { x = OriginX - 10f, z = OriginZ },
                    size = new WorldAreaSize { w = 20f, d = 20f },
                    replicators = new[]
                    {
                        new WorldReplicator { id = RelayId, x = OriginX, z = OriginZ + 10f, capacity = 0 },
                    },
                    pylons = new[]
                    {
                        new WorldPylon { id = "a1_pylon1", x = OriginX - 4f, z = OriginZ + 6f, feeds = RelayId },
                    },
                },
            },
            gates = new[]
            {
                new WorldGate
                {
                    id = "g0", width = 3f, opensWith = "start",
                    from = new WorldGateEndpoint { area = "stub", wall = "N", pos = 0.5f },
                    to = new WorldGateEndpoint { area = "a1", wall = "S", pos = 0.5f },
                },
            },
        };

        private static ShedFitting MakeFitting(ref GameObject go, Vector3 pos, IDamageable host)
        {
            go = new GameObject("fitting");
            go.transform.position = pos;
            var f = go.AddComponent<ShedFitting>();
            f.Bind(host, ShedFittingKind.Spiker, buildVisual: false);
            return f;
        }

        [Test]
        public void ShieldedRelay_GunsAndBodyTakeNothing_ThenGunsFirstThenBody_MV1592()
        {
            Assert.IsTrue(WorldMapLoader.TryLoad(BuildWorld(), out MapData map, out string why), why);
            _root = new GameObject("MV-1592 Root");
            MapBuild built = MapRuntime.Build(map, _root.transform);
            Replicator relay = built.Replicators[0];
            relay.Build();
            relay.SetId(RelayId);
            Pylon pylon = built.Pylons[0];
            pylon.Build();
            Assert.AreEqual(1, Pylon.LiveFeedersOf(RelayId), "setup failure: one live feeder expected");

            Vector3 c = relay.transform.position;
            ShedFitting fa = MakeFitting(ref _fa, c + new Vector3(1.5f, 0f, 0f), relay);
            ShedFitting fb = MakeFitting(ref _fb, c + new Vector3(-1.5f, 0f, 0f), relay);
            Assert.AreEqual(2, relay.Fittings.Count, "setup failure: both fittings must register on the relay");

            float bodyHp = relay.HealthCurrent;
            var bodyHit = new DamageInfo(100f, fa.transform.position, Vector3.right, Team.Player);

            fa.TakeDamage(new DamageInfo(100f, fa.transform.position, Vector3.right, Team.Player));
            relay.TakeDamage(bodyHit);
            Assert.AreEqual(1f, fa.Normalized, 1e-4f, "shielded: a direct hit on a fitting must change no HP");
            Assert.AreEqual(1f, fb.Normalized, 1e-4f, "shielded: the other fitting is untouched");
            Assert.AreEqual(bodyHp, relay.HealthCurrent, 1e-3f, "shielded: the body hit must change no HP");

            pylon.TakeDamage(new DamageInfo(240f, pylon.transform.position, Vector3.down, Team.Player));
            Assert.AreEqual(0, Pylon.LiveFeedersOf(RelayId), "setup failure: pylon must be dead");

            relay.TakeDamage(bodyHit);
            float fHp = ShedFitting.StatsFor(ShedFittingKind.Spiker).Hp;
            Assert.AreEqual(fHp - 100f, fa.Normalized * fHp, 0.01f, "pylon dead: a body hit goes to the nearest fitting (MV-1548)");
            Assert.AreEqual(bodyHp, relay.HealthCurrent, 1e-3f, "pylon dead: body still shielded by live fittings");

            fa.TakeDamage(new DamageInfo(9999f, fa.transform.position, Vector3.right, Team.Player));
            fb.TakeDamage(new DamageInfo(9999f, fb.transform.position, Vector3.right, Team.Player));
            relay.TakeDamage(bodyHit);
            Assert.AreEqual(100f, bodyHp - relay.HealthCurrent, 1e-3f, "all guns dead: the body takes the hit");
        }
    }
}
