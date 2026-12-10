using System.IO;
using NUnit.Framework;
using MaxWorlds.Pickups;
using MaxWorlds.Save;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1581: held boosters survive death, the menu, and a save/load; a new slot starts with none.</summary>
    public sealed class MV1581HeldBoostersPersistTests
    {
        private string _dir;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "mv1581_" + System.Guid.NewGuid().ToString("N"));
            SaveSystem.DirectoryOverride = _dir;
            BoosterState.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            BoosterState.Clear();
            SaveSystem.ResetForTests();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        [Test]
        public void HeldBoostersSurviveDeathMenuAndSaveLoad_NewSlotStartsEmpty()
        {
            BoosterState.Collect(BoosterKind.Overshield);
            BoosterState.Collect(BoosterKind.Overshield);
            BoosterState.Collect(BoosterKind.EmpPulse);
            BoosterState.Collect(BoosterKind.Overdrive);
            Assert.That(BoosterState.Use(BoosterKind.Overdrive), Is.True);

            BoosterState.ClearActive();   // what BoosterDirector now does on death
            Assert.That(BoosterState.Active.HasValue, Is.False);
            Assert.That(BoosterState.Held(BoosterKind.Overshield), Is.EqualTo(2));
            Assert.That(BoosterState.Held(BoosterKind.EmpPulse), Is.EqualTo(1));

            BoosterState.ClearActive();   // return to the main menu: same call
            Assert.That(BoosterState.Held(BoosterKind.Overshield), Is.EqualTo(2));

            SaveSystem.SaveHeldBoosters(0);
            BoosterState.Clear();   // a fresh state
            SaveSystem.LoadHeldBoosters(0);
            Assert.That(BoosterState.Held(BoosterKind.Overshield), Is.EqualTo(2));
            Assert.That(BoosterState.Held(BoosterKind.EmpPulse), Is.EqualTo(1));

            SaveSystem.LoadHeldBoosters(1);   // a different, never-played slot
            foreach (BoosterKind k in System.Enum.GetValues(typeof(BoosterKind)))
                Assert.That(BoosterState.Held(k), Is.EqualTo(0), "new slot holds nothing: " + k);
        }
    }
}
