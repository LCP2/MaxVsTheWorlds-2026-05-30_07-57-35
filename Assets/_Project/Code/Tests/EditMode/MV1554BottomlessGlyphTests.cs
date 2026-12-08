using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Pickups;
using MaxWorlds.UI;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1554: the Bottomless "infinity" must be a drawn sprite, never U+221E in a Text (the built-in HUD font has no such glyph on device, so the slot rendered empty).</summary>
    public sealed class MV1554BottomlessGlyphTests
    {
        [TearDown]
        public void TearDown() => BoosterState.Clear();

        [Test]
        public void BottomlessSlotDrawsInfinityAsSprite_AndNoTextCarriesU221E()
        {
            BoosterState.Clear();
            var hudGo = new GameObject("HUD");
            try
            {
                var hud = hudGo.AddComponent<HudController>();
                Invoke(hud, "Awake");
                Invoke(hud, "OnEnable");
                BoosterState.Collect(BoosterKind.Bottomless);
                hud.BoosterTrayView.Tick(0f);

                Transform slot = hud.BoosterTrayView.SlotRect(BoosterKind.Bottomless);
                Image icon = slot.GetComponentsInChildren<Image>(true).FirstOrDefault(i => i.name == "Glyph Icon");
                Assert.That(icon, Is.Not.Null, "Bottomless slot has a drawn glyph Image");
                Assert.That(icon.sprite, Is.Not.Null, "the glyph Image carries a sprite");

                foreach (Text t in hudGo.GetComponentsInChildren<Text>(true))
                    Assert.That(t.text.Contains("\u221E"), Is.False, "no HUD Text may carry U+221E: " + t.name);
                foreach (BoosterKind k in System.Enum.GetValues(typeof(BoosterKind)))
                    Assert.That(BoosterState.GlyphOf(k).Contains("\u221E"), Is.False, "pickup text for " + k);
            }
            finally
            {
                Invoke(hudGo.GetComponent<HudController>(), "OnDisable");
                Object.DestroyImmediate(hudGo);
                BoosterState.Clear();
            }
        }

        private static void Invoke(object o, string method) =>
            o.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)?.Invoke(o, null);
    }
}
