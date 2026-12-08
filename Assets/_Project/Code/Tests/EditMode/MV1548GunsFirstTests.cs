using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1548 "guns first": while any fitting on a shed / cradle is alive the body takes no
    /// damage and the nearest live fitting takes the full hit; once all are dead the body takes it.
    /// Tier 2 (resolved HP values).</summary>
    public sealed class MV1548GunsFirstTests
    {
        private GameObject _host;
        private GameObject _a, _b;

        [TearDown]
        public void TearDown()
        {
            if (_host != null) Object.DestroyImmediate(_host);
            if (_a != null) Object.DestroyImmediate(_a);
            if (_b != null) Object.DestroyImmediate(_b);
            FactoryCensus.Reset();
        }

        private static ShedFitting MakeFitting(ref GameObject go, Vector3 pos, IDamageable host, ShedFittingKind kind)
        {
            go = new GameObject("fitting");
            go.transform.position = pos;
            var f = go.AddComponent<ShedFitting>();
            f.Bind(host, kind, buildVisual: false);
            return f;
        }

        [Test]
        public void ShedAndCradle_BodyTakesNoDamageWhileAnyFittingLives_NearestFittingTakesTheHit()
        {
            // --- World 1 shed with 2 Laser fittings ---
            _host = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var hutch = _host.AddComponent<MowerHutch>();
            hutch.Build();
            var fa = MakeFitting(ref _a, new Vector3(2f, 0f, 0f), hutch, ShedFittingKind.Laser);
            var fb = MakeFitting(ref _b, new Vector3(-2f, 0f, 0f), hutch, ShedFittingKind.Laser);

            float bodyMax = hutch.AuthoredMax;
            float fHp = ShedFitting.StatsFor(ShedFittingKind.Laser).Hp;
            var hit = new DamageInfo(100f, new Vector3(1.8f, 0f, 0f), Vector3.right, Team.Player);

            hutch.TakeDamage(hit);
            Assert.That(hutch.Normalized * bodyMax, Is.EqualTo(bodyMax).Within(0.01f), "body must lose 0 HP while fittings live");
            Assert.That(fa.Normalized * fHp, Is.EqualTo(fHp - 100f).Within(0.01f), "nearest fitting loses the full 100");
            Assert.That(fb.Normalized, Is.EqualTo(1f).Within(0.0001f), "the far fitting is untouched");

            fa.TakeDamage(new DamageInfo(9999f, fa.transform.position, Vector3.right, Team.Player));
            fb.TakeDamage(new DamageInfo(9999f, fb.transform.position, Vector3.right, Team.Player));
            hutch.TakeDamage(hit);
            Assert.That(hutch.Normalized * bodyMax, Is.EqualTo(bodyMax - 100f).Within(0.01f), "once every fitting is dead the same hit removes 100 body HP");

            // --- Assembly cradle with turrets ---
            var cradleGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var cradle = cradleGo.AddComponent<AssemblyCradle>();
                cradle.Build();
                cradle.SetTurretKind(ShedFittingKind.Laser);
                float cBefore = cradle.HealthCurrent;
                var chit = new DamageInfo(100f, cradle.TurretHousings[0].position, Vector3.right, Team.Player);

                cradle.TakeDamage(chit);
                Assert.That(cradle.HealthCurrent, Is.EqualTo(cBefore).Within(0.01f), "cradle body shielded while turrets live");

                cradle.TakeDamage(new DamageInfo(999999f, cradle.TurretHousings[0].position, Vector3.right, Team.Player));
                cradle.TakeDamage(new DamageInfo(999999f, cradle.TurretHousings[1].position, Vector3.right, Team.Player));
                cradle.TakeDamage(chit);
                Assert.That(cradle.HealthCurrent, Is.EqualTo(cBefore - 100f).Within(0.01f), "after both turrets die the cradle takes the hit");
            }
            finally { Object.DestroyImmediate(cradleGo); }
        }
    }
}
