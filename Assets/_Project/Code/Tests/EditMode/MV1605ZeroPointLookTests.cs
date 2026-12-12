using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Pickups;
using MaxWorlds.VFX;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1605 (the one new test): ZERO POINT's look. With <c>e_zp</c> owned, Max carries the canister (a barrel
    /// 0.6 m long x 0.22 m across, measured from its mesh) whose seam material is orange x intensity: ~1.0 at the
    /// end of DRAW and 0.15 once the run is over and the recharge starts. At WAVE progress 0.5 with R = 6 the
    /// molten ring's DRAWN outer edge (the edge line's radius + half its width) is 3 m +/- 0.1. A robot the ring
    /// stunned reports the fried look and wears an ORANGE zigzag (EMP's is blue).
    ///
    /// Fail-first: ZeroPointVfx / RobotEnemy.IsFriedLookActive do not exist on the base commit, so this fixture
    /// does not compile there - see the fix comment for the recorded output.
    /// </summary>
    public sealed class MV1605ZeroPointLookTests
    {
        private const float Dt = 1f / 60f;
        private static readonly BindingFlags NonPublicInstance = BindingFlags.NonPublic | BindingFlags.Instance;

        private GameObject _maxGo, _robotGo;

        [SetUp]
        public void SetUp()
        {
            PickupWallet.Reset();
            WeaponSystemState.Reset();
            DevTuning.Reset();
            RobotEnemy.ResetRegistry();
        }

        [TearDown]
        public void TearDown()
        {
            if (_maxGo != null) Object.DestroyImmediate(_maxGo);
            if (_robotGo != null) Object.DestroyImmediate(_robotGo);
            foreach (var z in Object.FindObjectsByType<ShockZigzagVfx>(FindObjectsSortMode.None)) Object.DestroyImmediate(z.gameObject);
            RobotEnemy.ResetRegistry();
            DevTuning.Reset();
            RigBoard.ResetForTests();
            WeaponSystemState.Reset();
            PickupWallet.Reset();
        }

        [Test]
        public void CanisterSeamsRingFrontAndFriedRobotLookAreRight()
        {
            WeaponSystemState.ApplyWeaponCoreMorph(WorldCatalog.IndexOf(WorldIds.Reef));
            RigState.UnlockCategory("ENERGY");
            Assert.That(RigState.AcquireCap("e_zp"), Is.True);

            _maxGo = new GameObject("MV1605-Max");
            var abilities = _maxGo.AddComponent<PlayerAbilities>();
            typeof(PlayerAbilities).GetMethod("Awake", NonPublicInstance).Invoke(abilities, null);

            _robotGo = new GameObject("MV1605-Robot") { transform = { position = new Vector3(2f, 0f, 0f) } };
            _robotGo.AddComponent<CharacterController>();
            RobotEnemy robot = _robotGo.AddComponent<RobotEnemy>();
            robot.Apply(EnemyArchetype.Rusher);
            typeof(RobotEnemy).GetMethod("OnEnable", NonPublicInstance).Invoke(robot, null);

            abilities.Tick(Dt);
            ZeroPointVfx vfx = _maxGo.GetComponent<ZeroPointVfx>();
            Assert.That(vfx, Is.Not.Null, "owning e_zp gives Max the canister");

            // The barrel's measured size: mesh bounds x world scale.
            Transform barrel = vfx.Canister.Find("Barrel");
            Bounds mesh = barrel.GetComponent<MeshFilter>().sharedMesh.bounds;
            Assert.That(mesh.size.y * barrel.lossyScale.y, Is.EqualTo(0.6f).Within(0.01f), "barrel length");
            Assert.That(mesh.size.x * barrel.lossyScale.x, Is.EqualTo(0.22f).Within(0.01f), "barrel diameter");

            Assert.That(abilities.TryZeroPoint(), Is.True);
            float t = 0f, frontAtHalf = -1f, seamAtDrawEnd = -1f;
            bool fried = false, zigzagOrange = false;
            while (t < 2.2f)
            {
                abilities.Tick(Dt);
                t += Dt;
                if (Mathf.Abs(t - 0.99f) < Dt * 0.5f) seamAtDrawEnd = vfx.SeamColor.r;
                if (Mathf.Abs(t - (1.12f + 0.35f)) < Dt * 0.5f) frontAtHalf = vfx.WaveFrontRadius;
                if (!fried && robot.IsFriedLookActive)
                {
                    fried = true;
                    var zig = Object.FindFirstObjectByType<ShockZigzagVfx>();   // it follows the robot, it is not its child
                    Color c = zig.GetComponent<LineRenderer>().startColor;
                    zigzagOrange = c.r > 0.9f && c.g > 0.45f && c.g < 0.65f && c.b < 0.25f;
                }
            }

            Assert.That(seamAtDrawEnd, Is.EqualTo(1f).Within(0.05f), "seams are full at the end of DRAW");
            Assert.That(frontAtHalf, Is.EqualTo(3f).Within(0.1f), "ring radius at WAVE progress 0.5, R = 6");
            Assert.That(fried, Is.True, "a robot the ring stunned wears the fried look");
            Assert.That(zigzagOrange, Is.True, "its zigzag is orange, not EMP blue");
            Assert.That(vfx.SeamColor.r, Is.EqualTo(0.15f).Within(0.03f), "seams drop to 0.15 once recharging starts");
        }
    }
}
