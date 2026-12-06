using NUnit.Framework;
using MaxWorlds.Pickups;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1526: boosters are HELD (max 3 per kind) and used on demand.</summary>
    public sealed class MV1526HeldBoosterTests
    {
        [TearDown]
        public void TearDown() => BoosterState.Clear();

        [Test]
        public void BoostersAreHeldAndUsedOnDemand()
        {
            BoosterState.Clear();
            int activated = 0;
            void OnActivated(BoosterKind k) => activated++;
            BoosterState.Activated += OnActivated;
            try
            {
                BoosterState.Collect(BoosterKind.Overshield);
                BoosterState.Collect(BoosterKind.Overshield);
                BoosterState.Collect(BoosterKind.EmpPulse);
                Assert.That(BoosterState.Held(BoosterKind.Overshield), Is.EqualTo(2));
                Assert.That(BoosterState.Held(BoosterKind.EmpPulse), Is.EqualTo(1));
                Assert.That(BoosterState.Active.HasValue, Is.False);
                Assert.That(activated, Is.EqualTo(0), "Activated must not fire on Collect");

                Assert.That(BoosterState.Use(BoosterKind.EmpPulse), Is.True);
                Assert.That(BoosterState.Active, Is.EqualTo(BoosterKind.EmpPulse));
                Assert.That(BoosterState.Held(BoosterKind.EmpPulse), Is.EqualTo(0));

                Assert.That(BoosterState.Use(BoosterKind.Overshield), Is.False);
                Assert.That(BoosterState.Held(BoosterKind.Overshield), Is.EqualTo(2));

                BoosterState.Tick(31f);
                Assert.That(BoosterState.Use(BoosterKind.Overshield), Is.True);
                Assert.That(activated, Is.EqualTo(2), "Activated fires exactly once per successful Use");

                BoosterState.Tick(31f);
                BoosterState.Collect(BoosterKind.Overdrive);
                BoosterState.Collect(BoosterKind.Overdrive);
                BoosterState.Collect(BoosterKind.Overdrive);
                Assert.That(BoosterState.Collect(BoosterKind.Overdrive), Is.False, "at the cap of 3 the pickup is refused");

                BoosterState.Clear();
                foreach (BoosterKind k in System.Enum.GetValues(typeof(BoosterKind)))
                    Assert.That(BoosterState.Held(k), Is.EqualTo(0));
            }
            finally { BoosterState.Activated -= OnActivated; }
        }
    }
}
