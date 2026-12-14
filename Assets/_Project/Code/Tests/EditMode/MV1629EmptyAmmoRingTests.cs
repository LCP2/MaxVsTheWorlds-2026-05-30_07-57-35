using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1629: at zero secondary ammo the HUD ring must not animate the rack's reload.</summary>
    public sealed class MV1629EmptyAmmoRingTests
    {
        [SetUp] public void SetUp() { Reset(); RigBoard.UseWorld(WorldCatalog.IndexOf(WorldIds.Stormdrain)); }
        [TearDown] public void TearDown() { Reset(); RigBoard.ResetForTests(); }

        private static void Reset() { WeaponSystemState.Reset(); RigState.Reset(); PickupWallet.Reset(); }

        [Test]
        public void ZeroAmmoHoldsRingAtZero_MidReload_MV1629()
        {
            var go = new GameObject("Max");
            try
            {
                WeaponSystemState.SecondaryKind = SecondaryKind.ShoulderRack;
                RigState.RestoreSnapshot(new Dictionary<string, int> { { "s_rkt", 1 }, { "s_sal", 1 } }, new[] { "SECONDARY" });
                var rack = go.AddComponent<ShoulderRack>();
                rack.Tick(AbilityTuning.DefaultShoulderRackBaseReloadSeconds * 0.5f);
                Assert.That(rack.ReloadFraction01, Is.GreaterThan(0.3f), "precondition: rack is mid-reload");

                PickupWallet.SetPowerCellSecondary(0);
                Assert.That(SecondaryHudResolver.Resolve(null, rack).Fraction, Is.EqualTo(0f), "empty store: ring held at 0");

                PickupWallet.SetPowerCellSecondary(3);
                Assert.That(SecondaryHudResolver.Resolve(null, rack).Fraction, Is.EqualTo(rack.ReloadFraction01).Within(1e-4f));
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
