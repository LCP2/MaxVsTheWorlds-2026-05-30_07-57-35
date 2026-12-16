using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Combat;
using MaxWorlds.Core;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1654, Lee: the UNDERTOW had no CAPACITY upgrade, so the tank was stuck at 140 whenever it was
    /// equipped. Asserts the RESOLVED tank max of a live <see cref="Undertow"/> (read off its private
    /// tank after a Tick) with the Reef board's p_cap at level 2: 140*(1+0.25*2) = 210.
    ///
    /// Fails on base commit bf47336: the Reef board carries no p_cap node (AcquireCap returns false,
    /// Level stays 0) and Undertow builds a flat 140 tank, so the tank reads 140.
    /// </summary>
    public sealed class MV1654UndertowCapacityTests
    {
        private static readonly BindingFlags NonPublicInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly MethodInfo Awake = typeof(Undertow).GetMethod("Awake", NonPublicInstance);
        private static readonly MethodInfo Tick = typeof(Undertow).GetMethod("Tick", NonPublicInstance);
        private static readonly FieldInfo TankField = typeof(Undertow).GetField("_tank", NonPublicInstance);

        private GameObject _go;

        [SetUp]
        [TearDown]
        public void Clear()
        {
            WeaponSystemState.Reset();
            RigState.Reset();
            RigBoard.ResetForTests();
            if (_go != null) Object.DestroyImmediate(_go);
            _go = null;
        }

        [Test]
        public void CapacityAtL2ResolvesTheUndertowTankTo210()
        {
            RigBoard.UseWorld(WorldCatalog.IndexOf(WorldIds.Reef)); // rig_board.reef.json
            WeaponSystemState.ApplyWeaponCoreMorph(WorldCatalog.IndexOf(WorldIds.Reef));
            Assert.AreEqual(WeaponCatalog.PrimaryKind.Undertow, WeaponSystemState.ActivePrimary,
                "test precondition: the Reef morph must make UNDERTOW the active primary");

            RigState.AcquireCap("p_cap");
            RigState.RaiseLevel("p_cap");
            Assert.AreEqual(2, RigState.Level("p_cap"), "test precondition: Reef p_cap must reach level 2");

            _go = new GameObject("MV1654 Undertow");
            Undertow weapon = _go.AddComponent<Undertow>();
            Awake.Invoke(weapon, null);
            Tick.Invoke(weapon, new object[] { 0f });

            var tank = (EnergyPool)TankField.GetValue(weapon);
            Assert.That(tank.Max, Is.EqualTo(210f).Within(0.01f),
                "Reef p_cap at L2 must resolve the Undertow tank max to 140*(1+0.25*2) = 210");
        }
    }
}
