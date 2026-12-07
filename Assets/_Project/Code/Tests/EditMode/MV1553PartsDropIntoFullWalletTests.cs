using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Pickups;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1553: Parts always drop, even into a full wallet; they wait on the ground (not collected, not
    /// pulled) and bank as soon as there is room. A Parts Cache burst opened at full wallet keeps its Parts.</summary>
    public sealed class MV1553PartsDropIntoFullWalletTests
    {
        private GameObject _directorGo;
        private PickupDirector _director;
        private GameObject _maxGo;

        [SetUp]
        public void SetUp()
        {
            PickupWallet.Reset();
            DevTuning.Reset();
            RigState.Reset();
            foreach (var d in Object.FindObjectsByType<PickupDirector>(FindObjectsSortMode.None))
                Object.DestroyImmediate(d.gameObject);
            _directorGo = new GameObject("PickupDirector");
            _director = _directorGo.AddComponent<PickupDirector>();
            _maxGo = new GameObject("Max");
            _maxGo.tag = "Player";
            _maxGo.transform.position = new Vector3(1000f, 0f, 1000f);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var p in Object.FindObjectsByType<Pickup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(p.gameObject);
            if (_directorGo != null) Object.DestroyImmediate(_directorGo);
            if (_maxGo != null) Object.DestroyImmediate(_maxGo);
            PickupWallet.Reset();
            DevTuning.Reset();
            RigState.Reset();
        }

        private static List<Pickup> LiveList(PickupDirector d) =>
            (List<Pickup>)typeof(PickupDirector).GetField("_live", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(d);

        [Test]
        public void PartsSpawnAndWaitOnTheGroundWhileTheWalletIsFull_ThenBankWhenThereIsRoom()
        {
            while (PickupWallet.PowerCells < PickupWallet.Capacity) PickupWallet.AddPowerCell();

            DevTuning.CellsPerLargeKill = 1f;
            typeof(PickupDirector).GetMethod("OnRobotDied", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(_director, new object[] { Vector3.zero, EnemyKind.Heavy });
            var parts = LiveList(_director).Where(p => p.Kind == PickupKind.PowerCell).ToList();
            Assert.That(parts.Count, Is.GreaterThanOrEqualTo(1), "a robot kill at a full wallet must leave a Part on the ground");

            _maxGo.transform.position = Vector3.zero;
            _director.Tick(0.1f);
            Assert.That(PickupWallet.PowerCells, Is.EqualTo(PickupWallet.Capacity), "a full wallet must not bank the Part");
            Assert.That(LiveList(_director), Has.Member(parts[0]), "the refused Part must stay live");

            for (int i = 0; i < 5; i++) PickupWallet.TrySpendPowerCell();
            int before = PickupWallet.PowerCells;
            _director.Tick(0.1f);
            Assert.That(PickupWallet.PowerCells, Is.EqualTo(before + 1), "with room, one Tick collects the waiting Part");

            // Parts Cache burst at a full wallet
            while (PickupWallet.PowerCells < PickupWallet.Capacity) PickupWallet.AddPowerCell();
            _maxGo.transform.position = new Vector3(1000f, 0f, 1000f);
            int liveBefore = LiveList(_director).Count(p => p.Kind == PickupKind.PowerCell);
            List<Pickup> burst = _director.PlacePartsCache(new Vector3(50f, 0f, 50f));
            Assert.That(burst.Count(p => p != null && p.Kind == PickupKind.PowerCell), Is.GreaterThanOrEqualTo(1));
            Assert.That(LiveList(_director).Count(p => p.Kind == PickupKind.PowerCell), Is.GreaterThan(liveBefore),
                "a Parts Cache opened at a full wallet must leave its Parts on the ground");
        }
    }
}
