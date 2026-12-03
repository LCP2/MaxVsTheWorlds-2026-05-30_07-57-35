using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Arena;
using MaxWorlds.Pickups;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1491 (the one new test): no world caps the Shoulder Rack. Tier 2 - reads the live
    /// wallet and a placed crate's resolved collected state. Guards the City crate from going dim.</summary>
    public sealed class MV1491NoRocketCapTests
    {
        private GameObject _player;

        [SetUp]
        public void SetUp()
        {
            LogAssert.ignoreFailingMessages = true;
            WorldCatalog.ResetForTests();
            PickupWallet.Reset();
            RocketCrateCensus.Reset();
            Pickup.ResetRegistry();
        }

        [TearDown]
        public void TearDown()
        {
            if (_player != null) Object.DestroyImmediate(_player);
            foreach (PickupDirector d in Object.FindObjectsByType<PickupDirector>(FindObjectsInactive.Include))
                Object.DestroyImmediate(d.gameObject);
            WorldCatalog.ResetForTests();
            PickupWallet.Reset();
            RocketCrateCensus.Reset();
            Pickup.ResetRegistry();
        }

        [Test]
        public void EveryWorld_HoldsFiveHundredRockets_AndACityCrateStillAddsTen()
        {
            PickupDirector director = PickupDirector.EnsureInstalled();
            _player = new GameObject("Player") { tag = "Player" };
            _player.transform.position = Vector3.zero;

            for (int w = 0; w < WorldCatalog.Count; w++)
            {
                PickupWallet.SetPowerCellSecondary(0);
                WorldCatalog.ApplyWorldStartLevelling(w);
                int floor = PickupWallet.PowerCellsSecondary;
                int need = 500 - floor;
                for (int i = 0; i < need; i++)
                {
                    director.PlacePickupAt(PickupKind.PowerCellSecondary, Vector3.zero);
                    director.Tick(0.016f);
                }
                Assert.AreEqual(500, PickupWallet.PowerCellsSecondary, $"world {w} holds 500 rockets");
            }

            WorldCatalog.ApplyWorldStartLevelling(WorldCatalog.IndexOf(WorldIds.City));
            PickupWallet.SetPowerCellSecondary(500);
            Pickup crate = director.PlaceRocketCrate(Vector3.zero, "mv1491_city");
            director.Tick(0.016f);
            Assert.AreEqual(510, PickupWallet.PowerCellsSecondary, "a City crate adds 10 on top of 500");
            Assert.IsFalse(crate.gameObject.activeSelf, "the crate was collected");
        }
    }
}
