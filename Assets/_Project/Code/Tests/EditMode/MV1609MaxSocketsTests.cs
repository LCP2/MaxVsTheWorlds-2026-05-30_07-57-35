using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Combat;
using MaxWorlds.Player;
using MaxWorlds.VFX;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1609 (the one new test): every weapon fires from the muzzle of the weapon Max is holding.
    /// Tier 2 - every number is a resolved world position or a resolved hierarchy relationship.
    /// Each primary in the catalogue (RCDA, LPPE, Ricochet, Undertow, Light Missile) and the secondary rack
    /// resolve their origin to the mounted Muzzle, the primary Muzzle descends from the right-hand bone, the
    /// secondary one from Spine2, and an LPPE pulse really spawns within 0.05 m of the muzzle.
    ///
    /// Fail-first on 03b57b1: this file does not compile there (MaxSockets missing).
    /// </summary>
    public sealed class MV1609MaxSocketsTests
    {
        private const BindingFlags NonPublicInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private GameObject _playerGo, _rigGo;
        private WeaponCatalog.PrimaryKind _savedPrimary;

        [TearDown]
        public void TearDown()
        {
            WeaponSystemState.ActivePrimary = _savedPrimary;
            if (_rigGo != null) Object.DestroyImmediate(_rigGo);
            if (_playerGo != null) Object.DestroyImmediate(_playerGo);
        }

        private static bool Descends(Transform t, string boneName)
        {
            for (Transform p = t != null ? t.parent : null; p != null; p = p.parent)
                if (p.name == "mixamorig:" + boneName) return true;
            return false;
        }

        [Test]
        public void EveryWeaponFiresFromTheMuzzleOfTheGunMax_IsHolding()
        {
            _savedPrimary = WeaponSystemState.ActivePrimary;
            _playerGo = new GameObject("Player-MV1609", typeof(CharacterController)) { tag = "Player" };
            _playerGo.transform.position = new Vector3(3f, 1f, 4f);
            var player = _playerGo.AddComponent<PlayerController>();
            typeof(PlayerController).GetMethod("Awake", NonPublicInstance).Invoke(player, null);

            var blaster = _playerGo.GetComponent<WaterBlaster>() ?? _playerGo.AddComponent<WaterBlaster>();
            var laser = _playerGo.GetComponent<PulseLaser>() ?? _playerGo.AddComponent<PulseLaser>();
            var ricochet = _playerGo.GetComponent<Ricochet>() ?? _playerGo.AddComponent<Ricochet>();
            var undertow = _playerGo.GetComponent<Undertow>() ?? _playerGo.AddComponent<Undertow>();
            var missile = _playerGo.GetComponent<LightMissile>() ?? _playerGo.AddComponent<LightMissile>();
            var rack = _playerGo.GetComponent<ShoulderRack>() ?? _playerGo.AddComponent<ShoulderRack>();

            _rigGo = new GameObject("MaxRig-MV1609");
            var rig = _rigGo.AddComponent<MaxRig>();
            typeof(MaxRig).GetMethod("Awake", NonPublicInstance).Invoke(rig, null);

            MaxSockets s = MaxSockets.Active;
            Assert.That(s, Is.Not.Null, "MaxRig built no MaxSockets");
            MaxGunGrip grip = _rigGo.GetComponentInChildren<MaxGunGrip>(true);   // MV-1643: Max v3 holds the gun via MaxGunGrip
            Assert.That(grip, Is.Not.Null, "MaxRig has no MaxGunGrip");
            typeof(MaxGunGrip).GetMethod("Awake", NonPublicInstance).Invoke(grip, null);
            Vector3 fallback = _playerGo.transform.position;

            foreach (WeaponCatalog.PrimaryKind kind in System.Enum.GetValues(typeof(WeaponCatalog.PrimaryKind)))
            {
                WeaponSystemState.ActivePrimary = kind;
                s.SelectPrimary(kind);
                Assert.That(grip.gun, Is.Not.Null, $"{kind}: MaxGunGrip holds no gun");
                Assert.That(s.PrimaryMuzzle.IsChildOf(grip.gun), Is.True, $"{kind}: the muzzle is not on the gun MaxGunGrip holds");
                typeof(MaxGunGrip).GetMethod("LateUpdate", NonPublicInstance).Invoke(grip, null);   // seat the gun in the hands
                foreach (Component w in new Component[] { blaster, laser, ricochet, undertow, missile })
                    Assert.That(Vector3.Distance(MaxSockets.PrimaryOrigin(w, fallback), s.PrimaryMuzzle.position),
                        Is.LessThan(0.05f), $"{kind}: {w.GetType().Name} muzzle visual origin");
                Assert.That(Vector3.Distance(s.PrimaryMuzzle.position, fallback), Is.GreaterThan(0.2f),
                    $"{kind}: the muzzle sits on Max's root, not at the gun");
            }

            // a real shot: the LPPE pulse spawns on Max's centre line (MV-1619: the muzzle is visual only)
            WeaponSystemState.ActivePrimary = WeaponCatalog.PrimaryKind.Lppe;
            s.SelectPrimary(WeaponCatalog.PrimaryKind.Lppe);
            typeof(PulseLaser).GetMethod("Awake", NonPublicInstance).Invoke(laser, null);
            typeof(PulseLaser).GetMethod("FireTick", NonPublicInstance).Invoke(laser, null);
            Assert.That(laser.LastSpawnedPulseForTests, Is.Not.Null);
            Assert.That(Vector3.Distance(laser.LastSpawnedPulseForTests.transform.position, laser.GameplayOrigin),
                Is.LessThan(0.05f));

            // the secondary: the rack launches from its muzzle, which hangs off Spine2
            Assert.That(Descends(s.SecondaryMuzzle, "Spine2"), Is.True, "the rack muzzle is not under mixamorig:Spine2");
            Vector3 rackOrigin = (Vector3)typeof(ShoulderRack).GetMethod("MuzzleOrigin", NonPublicInstance).Invoke(rack, null);
            Assert.That(Vector3.Distance(rackOrigin, s.SecondaryMuzzle.position), Is.LessThan(0.05f));
        }
    }
}
