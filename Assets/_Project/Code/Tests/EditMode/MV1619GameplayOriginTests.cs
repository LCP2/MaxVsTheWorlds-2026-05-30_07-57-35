using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Combat;
using MaxWorlds.Player;
using MaxWorlds.VFX;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1619 (the one new test): with Max at the origin facing +Z and a rig whose muzzle sits in his right
    /// hand, every primary's GAMEPLAY origin stays on his centre line (x offset 0, the pre-MV-1609 value at
    /// 068b433^, where origin = transform.position). Tier 2: resolved world positions.
    /// Fail-first on bea34d5: does not compile (GameplayOrigin missing); the old expression resolved to the muzzle.
    /// </summary>
    public sealed class MV1619GameplayOriginTests
    {
        private GameObject _playerGo, _rigGo;

        [TearDown]
        public void TearDown()
        {
            if (_rigGo != null) Object.DestroyImmediate(_rigGo);
            if (_playerGo != null) Object.DestroyImmediate(_playerGo);
        }

        [Test]
        public void GameplayOriginStaysOnMaxsCentreLineWhileTheMuzzleIsOffset()
        {
            const BindingFlags f = BindingFlags.NonPublic | BindingFlags.Instance;
            _playerGo = new GameObject("Player-MV1619", typeof(CharacterController)) { tag = "Player" };
            _playerGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            typeof(PlayerController).GetMethod("Awake", f).Invoke(_playerGo.AddComponent<PlayerController>(), null);
            var blaster = _playerGo.GetComponent<WaterBlaster>() ?? _playerGo.AddComponent<WaterBlaster>();
            var laser = _playerGo.GetComponent<PulseLaser>() ?? _playerGo.AddComponent<PulseLaser>();
            var undertow = _playerGo.GetComponent<Undertow>() ?? _playerGo.AddComponent<Undertow>();
            var missile = _playerGo.GetComponent<LightMissile>() ?? _playerGo.AddComponent<LightMissile>();
            var ricochet = _playerGo.GetComponent<Ricochet>() ?? _playerGo.AddComponent<Ricochet>();

            _rigGo = new GameObject("MaxRig-MV1619");
            typeof(MaxRig).GetMethod("Awake", f).Invoke(_rigGo.AddComponent<MaxRig>(), null);
            MaxSockets s = MaxSockets.Active;
            Assert.That(s, Is.Not.Null);
            Assert.That(Mathf.Abs(s.PrimaryMuzzle.position.x), Is.GreaterThan(0.05f), "precondition: the muzzle is off the centre line");

            var origins = new[] { blaster.GameplayOrigin, laser.GameplayOrigin, undertow.GameplayOrigin,
                                  missile.GameplayOrigin, ricochet.GameplayOrigin };
            string[] names = { "WaterBlaster", "PulseLaser", "Undertow", "LightMissile", "Ricochet" };
            for (int i = 0; i < origins.Length; i++)
                Assert.That(origins[i].x, Is.EqualTo(0f).Within(0.01f), names[i] + " damage origin lateral offset");
        }
    }
}
