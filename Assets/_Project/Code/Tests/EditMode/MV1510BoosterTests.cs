using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Pickups;
using MaxWorlds.Player;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1510 - booster state + drop cycle + OVERSHIELD through the real PlayerHealth damage path.
    /// Resolved behaviour only: Remaining / Active / health after a hit.
    /// </summary>
    public sealed class MV1510BoosterTests
    {
        private GameObject _maxGo;

        [TearDown]
        public void TearDown()
        {
            BoosterState.Clear();
            BoosterState.ResetCycle();
            if (_maxGo != null) Object.DestroyImmediate(_maxGo);
        }

        [Test]
        public void BoosterTimerCycleAndOvershieldBlock()
        {
            BoosterState.Clear();
            BoosterState.ResetCycle();

            BoosterState.Collect(BoosterKind.Overshield); BoosterState.Use(BoosterKind.Overshield);
            Assert.That(BoosterState.Active, Is.EqualTo(BoosterKind.Overshield));
            Assert.That(BoosterState.Remaining, Is.EqualTo(30f).Within(0.001f));

            // a 50-damage hit through the real PlayerHealth path leaves health unchanged while shielded
            _maxGo = new GameObject("Max", typeof(CharacterController), typeof(PlayerController));
            var health = _maxGo.AddComponent<PlayerHealth>();
            health.Initialize();
            float before = health.Current;
            health.TakeDamage(new DamageInfo(50f, _maxGo.transform.position, Vector3.forward, Team.Enemy));
            Assert.That(health.Current, Is.EqualTo(before).Within(0.0001f), "OVERSHIELD must block all damage");

            // MV-1526: a second booster mid-run cannot be used - the timer is untouched
            BoosterState.Tick(12f);
            Assert.That(BoosterState.Remaining, Is.EqualTo(18f).Within(0.001f));
            BoosterState.Collect(BoosterKind.Overshield);
            Assert.That(BoosterState.Use(BoosterKind.Overshield), Is.False);
            Assert.That(BoosterState.Remaining, Is.EqualTo(18f).Within(0.001f));

            // it expires
            BoosterState.Tick(31f);
            Assert.That(BoosterState.Active.HasValue, Is.False);

            // and damage lands again
            health.TakeDamage(new DamageInfo(50f, _maxGo.transform.position, Vector3.forward, Team.Enemy));
            Assert.That(health.Current, Is.LessThan(before));

            // MV-1513: all four boosters are implemented, so the cycle runs S -> E -> O -> inf
            BoosterState.ResetCycle();
            Assert.That(BoosterState.NextDropKind(), Is.EqualTo(BoosterKind.Overshield));
            Assert.That(BoosterState.NextDropKind(), Is.EqualTo(BoosterKind.EmpPulse));
            Assert.That(BoosterState.NextDropKind(), Is.EqualTo(BoosterKind.Overdrive));   // MV-1512
            Assert.That(BoosterState.NextDropKind(), Is.EqualTo(BoosterKind.Bottomless));   // MV-1513
            Assert.That(BoosterState.NextDropKind(), Is.EqualTo(BoosterKind.Overshield));
        }
    }
}
