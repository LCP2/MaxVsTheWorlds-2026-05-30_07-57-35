using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Player;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1509 — Max's status moved from a floating bar to two fixed HUD bars. For health fractions
    /// 0.5 / 0.3 / 0.1 the state the HUD actually draws from (<see cref="HudController.MaxStatus"/>,
    /// set by the same Tick the frame loop runs) must be Normal / Low / Critical, and the critical
    /// vignette Image must be enabled only for Critical.
    /// </summary>
    public sealed class MV1509MaxStatusBarsTests
    {
        private GameObject _maxGo, _hudGo;

        [TearDown]
        public void TearDown()
        {
            if (_hudGo != null)
            {
                typeof(HudController).GetMethod("OnDisable", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(_hudGo.GetComponent<HudController>(), null);
                Object.DestroyImmediate(_hudGo);
            }
            if (_maxGo != null) Object.DestroyImmediate(_maxGo);
            WeaponSystemState.Reset();
        }

        [TestCase(0.5f, MaxStatusState.Normal, false)]
        [TestCase(0.3f, MaxStatusState.Low, false)]
        [TestCase(0.1f, MaxStatusState.Critical, true)]
        public void StatusStateAndVignetteFollowHealth(float fraction, MaxStatusState expected, bool vignette)
        {
            WeaponSystemState.Reset();
            _maxGo = new GameObject("Max", typeof(CharacterController), typeof(PlayerController));
            var health = _maxGo.AddComponent<PlayerHealth>();
            health.Initialize();
            health.TakeDamage(new DamageInfo(health.Max * (1f - fraction), _maxGo.transform.position,
                                             Vector3.forward, Team.Enemy));
            Assert.That(health.Normalized, Is.EqualTo(fraction).Within(0.001f), "fixture: Max's real HP fraction");

            _hudGo = new GameObject("HUD");
            var hud = _hudGo.AddComponent<HudController>();
            typeof(HudController).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(hud, null);

            hud.TickMaxStatus(0.016f, 1f);

            Assert.That(hud.MaxStatus, Is.EqualTo(expected));
            Assert.That(hud.CriticalVignetteEnabled, Is.EqualTo(vignette));
        }
    }
}
