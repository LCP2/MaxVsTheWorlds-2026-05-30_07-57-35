using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Combat;
using MaxWorlds.Core;
using MaxWorlds.Pickups;
using MaxWorlds.Player;
using MaxWorlds.VFX;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1644 (the one new test): the water bomb model is inactive until the Water Bomb is acquired,
    /// then active. Tier 2: resolved GameObject.activeSelf.</summary>
    public sealed class MV1644SecondaryModelOwnershipTests
    {
        private static readonly BindingFlags NonPublicInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private GameObject _playerGo, _rigGo;

        [TearDown]
        public void TearDown()
        {
            if (_rigGo != null) Object.DestroyImmediate(_rigGo);
            if (_playerGo != null) Object.DestroyImmediate(_playerGo);
            RigBoard.ResetForTests();
            WeaponSystemState.Reset();
            PickupWallet.Reset();
        }

        [Test]
        public void WaterBombModelIsHiddenUntilAcquired()
        {
            PickupWallet.Reset();
            WeaponSystemState.Reset();
            WeaponSystemState.ApplyLoadout(0, WeaponCatalog.PrimaryKind.Rcda, SecondaryKind.WaterBalloon);

            _playerGo = new GameObject("Player-MV1644", typeof(CharacterController)) { tag = "Player" };
            var player = _playerGo.AddComponent<PlayerController>();
            typeof(PlayerController).GetMethod("Awake", NonPublicInstance).Invoke(player, null);
            _playerGo.AddComponent<WaterBlaster>();
            _playerGo.AddComponent<ShoulderRack>();
            var abilities = _playerGo.AddComponent<PlayerAbilities>();
            typeof(PlayerAbilities).GetMethod("Awake", NonPublicInstance).Invoke(abilities, null);

            _rigGo = new GameObject("MaxRig-MV1644");
            var rig = _rigGo.AddComponent<MaxRig>();
            typeof(MaxRig).GetMethod("Awake", NonPublicInstance).Invoke(rig, null);

            Assert.That(WeaponSystemState.SecondaryKind, Is.EqualTo(SecondaryKind.WaterBalloon));
            Assert.That(WeaponSystemState.IsAcquired(AbilityKind.WaterBalloon), Is.False, "precondition: not acquired");
            Assert.That(rig.WaterBombModel.gameObject.activeSelf, Is.False, "water bomb shown before pickup");

            RigState.UnlockCategory("SECONDARY");
            WeaponSystemState.AcquireEquippedSecondaryDefaults();   // the real secondary-unlock path
            Assert.That(WeaponSystemState.IsAcquired(AbilityKind.WaterBalloon), Is.True, "precondition: acquired");
            Assert.That(rig.WaterBombModel.gameObject.activeSelf, Is.True, "water bomb not shown after pickup");
        }
    }
}
