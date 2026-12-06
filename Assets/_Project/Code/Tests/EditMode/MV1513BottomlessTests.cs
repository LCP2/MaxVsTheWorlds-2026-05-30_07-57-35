using NUnit.Framework;
using MaxWorlds.Core;
using MaxWorlds.Pickups;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1513 - BOTTOMLESS: a primary's tank never drops while active; other pools are untouched.</summary>
    public sealed class MV1513BottomlessTests
    {
        [TearDown]
        public void TearDown()
        {
            BoosterState.Clear();
            BoosterState.ResetCycle();
        }

        [Test]
        public void Bottomless_PrimaryTankNeverDrops_ThenDrainsAgain_OtherPoolUnaffected()
        {
            BoosterState.Clear();
            var primaryTank = new EnergyPool(100f, 0f, 0f);
            primaryTank.TrySpend(60f);   // part-drained when the booster is collected
            var otherPool = new EnergyPool(100f, 0f, 0f);

            BoosterState.Collect(BoosterKind.Bottomless); BoosterState.Use(BoosterKind.Bottomless);
            primaryTank.Bottomless = BoosterState.IsActive(BoosterKind.Bottomless);
            Assert.AreEqual(primaryTank.Max, primaryTank.Current, "activation refills the primary tank");

            for (int i = 0; i < 1000; i++) Assert.IsTrue(primaryTank.TrySpend(7f));
            Assert.AreEqual(primaryTank.Max, primaryTank.Current, "1000 spends leave the tank full");

            Assert.IsTrue(otherPool.TrySpend(30f));
            Assert.AreEqual(70f, otherPool.Current, 1e-4f, "a non-primary pool still depletes");

            BoosterState.Clear();
            primaryTank.Bottomless = BoosterState.IsActive(BoosterKind.Bottomless);
            Assert.IsTrue(primaryTank.TrySpend(7f));
            Assert.AreEqual(primaryTank.Max - 7f, primaryTank.Current, 1e-4f, "after the booster ends a spend reduces Current");

            // the drop cycle now reaches Bottomless as its 4th kind (S -> E -> O -> inf)
            BoosterState.ResetCycle();
            for (int i = 0; i < 3; i++) BoosterState.NextDropKind();
            Assert.AreEqual(BoosterKind.Bottomless, BoosterState.NextDropKind());
        }
    }
}
