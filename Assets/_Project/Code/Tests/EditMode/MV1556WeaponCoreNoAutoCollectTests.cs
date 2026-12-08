using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Pickups;
using MaxWorlds.Save;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1556 (the one new test): a dropped finale Weapon Core must NEVER auto-collect. Base commit
    /// c5edddf auto-collected 60 s of unscaled time after the drop (RunTracker.Update, MV-698), banking
    /// the core and firing WeaponCoreCollected (which opens the corridor) with the core still on the
    /// ground. Only a real pickup may do that.
    /// </summary>
    public sealed class MV1556WeaponCoreNoAutoCollectTests
    {
        private string _dir;
        private GameObject _root;
        private int _collectedSignals;

        private void OnCollected() => _collectedSignals++;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ytgame-mv1556-tests");
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
            SaveSystem.DirectoryOverride = _dir;
            SaveSystem.ActiveSlot = 0;
            SaveSystem.Save(0, new SaveSlotData { HasData = true, DisplayName = "TEST", WorldIndex = 0 });
            Pickup.ResetRegistry();
            PendingMorphingModule.Reset();
            WeaponSystemState.Reset();
            _collectedSignals = 0;
            _root = new GameObject("MV-1556 Probe Root");
        }

        [TearDown]
        public void TearDown()
        {
            HudSignals.WeaponCoreCollected -= OnCollected;
            foreach (var t in Object.FindObjectsByType<RunTracker>(FindObjectsSortMode.None))
                Object.DestroyImmediate(t.gameObject);
            foreach (var rs in Object.FindObjectsByType<ResultScreen>(FindObjectsSortMode.None))
                Object.DestroyImmediate(rs.gameObject);
            Object.DestroyImmediate(_root);
            Pickup.ResetRegistry();
            PendingMorphingModule.Reset();
            WeaponSystemState.Reset();
            SaveSystem.ResetForTests();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }

        private static void Invoke(object o, string name) =>
            o.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(o, null);

        private static Pickup[] Cores() =>
            Object.FindObjectsByType<Pickup>(FindObjectsSortMode.None).Where(p => p.Kind == PickupKind.WeaponCore).ToArray();

        [Test]
        public void UncollectedCore_NeverAutoCollects_AndOnlyARealPickupBanksItAndOpensTheCorridor()
        {
            var pickupDirector = _root.AddComponent<PickupDirector>();
            var tracker = new GameObject("RunTracker Test").AddComponent<RunTracker>();
            Invoke(tracker, "OnEnable");
            HudSignals.WeaponCoreCollected += OnCollected;

            pickupDirector.SpawnWeaponCore(Vector3.zero);

            // 120 s of unscaled time passes after the drop (the timeout the base commit used was 60 s).
            // EditMode's clock does not advance, so back-date the drop stamp where base kept one.
            FieldInfo stamp = typeof(RunTracker).GetField("_weaponCoreDropRealtime", BindingFlags.NonPublic | BindingFlags.Instance);
            if (stamp != null) stamp.SetValue(tracker, Time.unscaledTime - 120f);
            Invoke(tracker, "Update");

            Assert.IsFalse(PendingMorphingModule.WeaponCorePending, "an uncollected core must not be banked");
            Assert.AreEqual(0, _collectedSignals, "WeaponCoreCollected (opens the corridor) must not fire without a pickup");
            Assert.AreEqual(1, Cores().Length, "the core must still be on the ground");

            int world = RigBoard.ActiveWorldIndex;
            WeaponSystemState.OpenWeaponCoreMorphIfPending(world + 1);
            Assert.AreEqual(world, RigBoard.ActiveWorldIndex, "THE RIG must not morph while the core is uncollected");

            pickupDirector.CollectGroundedWeaponCore();
            Assert.IsTrue(PendingMorphingModule.WeaponCorePending, "a real pickup banks the core");
            Assert.AreEqual(1, _collectedSignals, "a real pickup fires WeaponCoreCollected once");
        }
    }
}
