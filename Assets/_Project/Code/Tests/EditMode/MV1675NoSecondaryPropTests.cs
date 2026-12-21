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
    /// <summary>MV-1675 (the one new test): in every world, with that world's secondary acquired, Max's hierarchy
    /// holds no active secondary prop renderer, while the secondary still launches from a muzzle at his shoulder.
    /// Tier 2: resolved renderer state under the live rig and the resolved muzzle world position.</summary>
    public sealed class MV1675NoSecondaryPropTests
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
        public void MaxCarriesNoSecondaryPropInAnyWorldButStillLaunchesFromHisShoulder()
        {
            for (int w = 0; w < WorldCatalog.Count; w++)
            {
                TearDown();
                PickupWallet.Reset();
                WeaponSystemState.Reset();
                WeaponSystemState.ApplyWorldLoadout(w);
                RigState.UnlockCategory("SECONDARY");
                WeaponSystemState.AcquireEquippedSecondaryDefaults();

                _playerGo = new GameObject("Player-MV1675", typeof(CharacterController)) { tag = "Player" };
                var player = _playerGo.AddComponent<PlayerController>();
                typeof(PlayerController).GetMethod("Awake", NonPublicInstance).Invoke(player, null);
                _playerGo.AddComponent<WaterBlaster>();
                _playerGo.AddComponent<ShoulderRack>();
                var abilities = _playerGo.AddComponent<PlayerAbilities>();
                typeof(PlayerAbilities).GetMethod("Awake", NonPublicInstance).Invoke(abilities, null);

                _rigGo = new GameObject("MaxRig-MV1675");
                var rig = _rigGo.AddComponent<MaxRig>();
                typeof(MaxRig).GetMethod("Awake", NonPublicInstance).Invoke(rig, null);

                MaxSockets s = MaxSockets.Active;
                Assert.That(s, Is.Not.Null, "world " + w + ": no sockets");
                int props = 0;
                foreach (var r in s.SecondarySocket.GetComponentsInChildren<Renderer>(false))
                    if (r.enabled && r.gameObject.activeInHierarchy) props++;
                Assert.That(props, Is.EqualTo(0), "world " + w + ": active renderers on the secondary socket");

                Vector3 origin = MaxSockets.SecondaryOrigin(player, Vector3.positiveInfinity);
                Assert.That(float.IsInfinity(origin.x), Is.False, "world " + w + ": no secondary muzzle");
                Vector3 rel = origin - _rigGo.transform.position;
                Assert.That(rel.y, Is.InRange(0.7f, 2.0f), "world " + w + ": muzzle not at shoulder height");
                Assert.That(new Vector2(rel.x, rel.z).magnitude, Is.LessThan(0.7f), "world " + w + ": muzzle not on Max");
            }
        }
    }
}
