using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Factories;
using MaxWorlds.Player;
using MaxWorlds.VFX;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1698 (the one new test): the Repair Bay pad draws BEFORE Max, never over him, and its ready disc is a
    /// brightish green. Tier 2 - the resolved material renderQueue of every pad renderer is lower than that of
    /// every one of Max's body renderers, and the resolved ready-disc tint is (0.25, 0.80, 0.40).
    /// </summary>
    public sealed class MV1698RepairBayPadBehindMaxTests
    {
        private GameObject _bayGo, _rigGo, _playerGo;

        [TearDown]
        public void TearDown()
        {
            if (_bayGo != null) Object.DestroyImmediate(_bayGo);
            if (_rigGo != null) Object.DestroyImmediate(_rigGo);
            if (_playerGo != null) Object.DestroyImmediate(_playerGo);
            RepairBay.ResetRegistry();
        }

        [Test]
        public void PadDrawsBeforeMax_AndReadyDiscIsBrightGreen()
        {
            RepairBay.ResetRegistry();
            _bayGo = new GameObject("Bay-MV1698");
            var bay = _bayGo.AddComponent<RepairBay>();
            bay.Build();

            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            _playerGo = new GameObject("Player-MV1698", typeof(CharacterController)) { tag = "Player" };
            var player = _playerGo.AddComponent<PlayerController>();
            typeof(PlayerController).GetMethod("Awake", flags).Invoke(player, null);

            _rigGo = new GameObject("MaxRig-MV1698");
            var rig = _rigGo.AddComponent<MaxRig>();
            typeof(MaxRig).GetMethod("Awake", flags).Invoke(rig, null);

            var pad = bay.PadRenderers().ToList();
            Assert.That(pad.Count, Is.GreaterThan(0));
            int padMax = pad.Max(r => r.sharedMaterial.renderQueue);

            var all = _rigGo.GetComponentsInChildren<Renderer>(true).ToList();
            var bodyMats = all.SelectMany(r => r.sharedMaterials).Where(m => m != null && m.name.StartsWith("Max_B_Bright")).ToList();
            Assert.That(bodyMats.Count, Is.GreaterThan(0), $"Max's body model did not attach ({all.Count} renderers: {string.Join(",", all.Select(r => r.name).Take(8))})");
            int bodyMin = bodyMats.Min(m => m.renderQueue);
            string bodyDump = string.Join(";", bodyMats.Select(m => m.name + "@" + m.renderQueue + "/" + m.shader.name));

            Assert.That(padMax, Is.LessThan(bodyMin), $"pad draws at queue {padMax}, Max at {bodyMin} [{bodyDump}]: the pad would composite over him");

            var mpb = new MaterialPropertyBlock();
            pad[0].GetPropertyBlock(mpb);   // PadRenderers()[0] is the filled disc (_ringOuter)
            Color c = mpb.GetColor("_BaseColor");
            Assert.That(c.r, Is.EqualTo(0.25f).Within(0.02f));
            Assert.That(c.g, Is.EqualTo(0.80f).Within(0.02f));
            Assert.That(c.b, Is.EqualTo(0.40f).Within(0.02f));
        }
    }
}
