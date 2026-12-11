using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1598: ONE ammo readout (beside CAPACITY) for both secondaries; no under-RIG counter.</summary>
    public sealed class MV1598AmmoReadoutTests
    {
        [TearDown] public void TearDown() { WeaponSystemState.Reset(); PickupWallet.Reset(); }

        private static void Invoke(Object c, string m) =>
            c.GetType().GetMethod(m, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(c, null);

        [Test]
        public void SecondaryReadoutIsTheOnlyAmmoCounter_MV1598()
        {
            var safe = new GameObject("Safe", typeof(RectTransform)).transform as RectTransform;
            var full = new GameObject("Full", typeof(RectTransform)).transform as RectTransform;
            var hudGo = new GameObject("HUD");
            try
            {
                WeaponSystemState.Reset(); PickupWallet.Reset();
                PickupWallet.SetRocketCapacity(20);
                PickupWallet.SetPowerCellSecondary(12);
                var bars = new MaxStatusBars(safe, full);
                foreach (var kind in new[] { SecondaryKind.WaterBalloon, SecondaryKind.ShoulderRack })
                {
                    WeaponSystemState.SecondaryKind = kind;
                    foreach (var (ammo, want) in new[] { (12, "12/20"), (0, "EMPTY") })
                    {
                        PickupWallet.SetPowerCellSecondary(ammo);
                        var st = SecondaryHudResolver.Resolve(null, null);
                        st.Owned = true;
                        bars.SetSecondary(st);
                        bars.Tick(0.016f, 0f, null, 1f, Color.cyan);
                        Assert.That(bars.SecondaryAmmoText.text, Is.EqualTo(want), $"{kind} with {ammo} ammo");
                    }
                }
                Assert.That(bars.SecondaryRect.rect.width, Is.GreaterThanOrEqualTo(88f), "ring width, ref px");
                Assert.That(bars.SecondaryRect.rect.height, Is.GreaterThanOrEqualTo(88f), "ring height, ref px");

                var hud = hudGo.AddComponent<HudController>();
                Invoke(hud, "Awake"); Invoke(hud, "OnEnable");
                try
                {
                    var under = hudGo.GetComponentsInChildren<RectTransform>(true)
                        .Where(r => r.name == "Power Cells" || r.name == "Power Cell Icon").Select(r => r.name).ToArray();
                    Assert.That(under, Is.Empty, "no ammo counter under the RIG hex");
                }
                finally { Invoke(hud, "OnDisable"); }
            }
            finally
            {
                Object.DestroyImmediate(hudGo);
                Object.DestroyImmediate(safe.gameObject); Object.DestroyImmediate(full.gameObject);
            }
        }
    }
}
