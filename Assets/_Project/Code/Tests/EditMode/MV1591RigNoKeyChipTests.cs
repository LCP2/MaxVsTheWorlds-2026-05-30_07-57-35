using NUnit.Framework;
using UnityEngine;
using TMPro;
using MaxWorlds.Arena;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1591 - the RIG screen shows no KEY chip (tree or detail panel) and no "a top upgrade" legend.</summary>
    public sealed class MV1591RigNoKeyChipTests
    {
        [SetUp]
        public void SetUp() { WeaponSystemState.Reset(); RigState.Reset(); PickupWallet.Reset(); Time.timeScale = 1f; }

        [TearDown]
        public void TearDown()
        {
            WeaponSystemState.Reset(); RigState.Reset(); PickupWallet.Reset(); Time.timeScale = 1f;
            RigBoard.UseWorld(0); RigBoardLayout.UseWorld(0); RigBoardLayout.ResetForTests(); CrispUi.Resolution = 1;
        }

        [Test]
        public void RigScreen_HasNoKeyChipAndNoKeyText()
        {
            int city = WorldCatalog.IndexOf(WorldIds.City);
            WorldDefinition row = WorldCatalog.Get(city);
            RigBoard.UseWorld(city); RigBoardLayout.UseWorld(city);
            WeaponSystemState.ActivePrimary = row.PrimaryWeapon;
            WeaponSystemState.SecondaryKind = row.SecondaryWeapon;
            Assert.That(RigDescriptions.IsKey(WeaponSystemState.ActivePrimary, WeaponSystemState.SecondaryKind, "p_ric"), Is.True, "fixture: p_ric is a KEY node");

            var go = new GameObject("WeaponsScreen");
            try
            {
                var screen = go.AddComponent<WeaponsScreen>();
                PickupWallet.SetPowerCells(500);
                screen.Open();
                screen.SelectNode("p_ric");

                int chips = 0;
                foreach (var t in go.GetComponentsInChildren<Transform>(true)) if (t.name == "Key Chip") chips++;
                Assert.That(chips, Is.EqualTo(0), "Key Chip objects under the RIG screen");

                foreach (var tmp in go.GetComponentsInChildren<TMP_Text>(true))
                {
                    Assert.That(tmp.text, Does.Not.Contain("KEY"), $"text on '{tmp.name}'");
                    Assert.That(tmp.text, Does.Not.Contain("a top upgrade"), $"text on '{tmp.name}'");
                }
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
