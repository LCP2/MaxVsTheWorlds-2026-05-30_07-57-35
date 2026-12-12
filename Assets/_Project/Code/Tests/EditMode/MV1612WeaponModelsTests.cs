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
    /// <summary>
    /// MV-1612 (the one new test): every row of the weapon model table is mounted under its named socket
    /// (PrimarySocket, SecondarySocket, or HipSocket for the ZERO POINT canister while idle and PrimarySocket
    /// while it runs), has a Muzzle, and its world-space longest dimension is inside the row's size range.
    /// Tier 2: resolved hierarchy relationships and lengths computed from mesh bounds through the live scale.
    ///
    /// Fail-first on 7eed45c: this file does not compile there (WeaponModelCatalog missing).
    /// </summary>
    public sealed class MV1612WeaponModelsTests
    {
        private const float Dt = 1f / 60f;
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

        private static void AssertRow(WeaponModelEntry e, Transform model, Transform socket)
        {
            Assert.That(model, Is.Not.Null, e.Name + ": no model mounted");
            Assert.That(model.IsChildOf(socket), Is.True, e.Name + ": not under " + socket.name);
            Assert.That(WeaponModelCatalog.MuzzleOf(model), Is.Not.Null, e.Name + ": no Muzzle");
            float len = WeaponModelCatalog.WorldLength(model);
            Assert.That(len, Is.InRange(e.MinLength, e.MaxLength), e.Name + ": world length " + len);
        }

        [Test]
        public void EveryWeaponModelIsMountedOnItsSocketWithAMuzzleAndTheRightSize()
        {
            PickupWallet.Reset();
            WeaponSystemState.Reset();
            WeaponSystemState.ApplyWeaponCoreMorph(WorldCatalog.IndexOf(WorldIds.Reef));
            RigState.UnlockCategory("ENERGY");
            Assert.That(RigState.AcquireCap("e_zp"), Is.True);

            _playerGo = new GameObject("Player-MV1612", typeof(CharacterController)) { tag = "Player" };
            var player = _playerGo.AddComponent<PlayerController>();
            typeof(PlayerController).GetMethod("Awake", NonPublicInstance).Invoke(player, null);
            _playerGo.AddComponent<WaterBlaster>();
            _playerGo.AddComponent<ShoulderRack>();
            var abilities = _playerGo.AddComponent<PlayerAbilities>();
            typeof(PlayerAbilities).GetMethod("Awake", NonPublicInstance).Invoke(abilities, null);

            _rigGo = new GameObject("MaxRig-MV1612");
            var rig = _rigGo.AddComponent<MaxRig>();
            typeof(MaxRig).GetMethod("Awake", NonPublicInstance).Invoke(rig, null);
            MaxSockets s = MaxSockets.Active;
            Assert.That(s, Is.Not.Null);
            Assert.That(s.HipSocket, Is.Not.Null, "no HipSocket on mixamorig:Hips");

            AssertRow(WeaponModelCatalog.Rcda, rig.PrimaryModel(WeaponCatalog.PrimaryKind.Rcda), s.PrimarySocket);
            AssertRow(WeaponModelCatalog.PulseEmitter, rig.PrimaryModel(WeaponCatalog.PrimaryKind.Lppe), s.PrimarySocket);
            AssertRow(WeaponModelCatalog.Ricochet, rig.PrimaryModel(WeaponCatalog.PrimaryKind.Ricochet), s.PrimarySocket);
            AssertRow(WeaponModelCatalog.Undertow, rig.PrimaryModel(WeaponCatalog.PrimaryKind.Undertow), s.PrimarySocket);
            AssertRow(WeaponModelCatalog.LightMissile, rig.PrimaryModel(WeaponCatalog.PrimaryKind.LightMissile), s.PrimarySocket);
            AssertRow(WeaponModelCatalog.WaterBomb, rig.WaterBombModel, s.SecondarySocket);
            AssertRow(WeaponModelCatalog.ShoulderRack, rig.RackModel, s.SecondarySocket);
            AssertRow(WeaponModelCatalog.Orbitals, rig.OrbitalsModel, s.SecondarySocket);

            // ZERO POINT: on the hip until RAISE starts, in the hand (PrimarySocket) while it runs.
            abilities.Tick(Dt);
            ZeroPointVfx vfx = _playerGo.GetComponent<ZeroPointVfx>();
            Assert.That(vfx, Is.Not.Null);
            AssertRow(WeaponModelCatalog.ZeroPoint, vfx.CanisterModel, s.HipSocket);
            Assert.That(abilities.TryZeroPoint(), Is.True);
            abilities.Tick(Dt);
            AssertRow(WeaponModelCatalog.ZeroPoint, vfx.CanisterModel, s.PrimarySocket);
        }
    }
}
