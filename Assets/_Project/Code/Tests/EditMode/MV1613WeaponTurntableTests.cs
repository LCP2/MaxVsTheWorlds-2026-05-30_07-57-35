using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.VFX;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1613 (the one new test): opening THE RIG on PRIMARY in each world mounts that world's primary model
    /// under the stage camera's pivot; closing the RIG destroys the model and releases the RenderTexture. On the
    /// phone canvas (852x393) the close-up is hidden and no RenderTexture is ever created.
    /// Tier 2: resolved hierarchy relationships and RenderTexture state, no authored constant asserted.
    ///
    /// Fail-first on a1cb9b3: this file does not compile there
    /// (WeaponsScreen.Turntable / WeaponTurntableStage missing).
    /// </summary>
    public sealed class MV1613WeaponTurntableTests
    {
        private GameObject _go;

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            if (_go != null) Object.DestroyImmediate(_go);
            RigBoard.ResetForTests();
            WeaponSystemState.Reset();
            PickupWallet.Reset();
        }

        private WeaponsScreen NewScreen()
        {
            if (_go != null) Object.DestroyImmediate(_go);
            _go = new GameObject("WeaponsScreen-MV1613");
            return _go.AddComponent<WeaponsScreen>();
        }

        [Test]
        public void RigOpenedOnPrimaryMountsTheWorldsModelAndCloseReleasesIt()
        {
            string[] expected = { "W1_RCDA", "W2_PulseEmitter", "W3_Ricochet", "W4_Undertow", "W5_LightMissile" };
            for (int world = 0; world < expected.Length; world++)
            {
                WeaponSystemState.Reset();
                PickupWallet.Reset();
                RigBoard.ResetForTests();
                WeaponSystemState.ApplyWeaponCoreMorph(world);

                WeaponsScreen screen = NewScreen();
                screen.Open();
                screen.ApplyBoardScale(16f / 9f, 1080);   // a 16:9 canvas has the room; Open() used the ambient (headless) aspect
                Assert.That(screen.SelectedCategoryId, Is.EqualTo("PRIMARY"), "world " + (world + 1));

                WeaponTurntableStage stage = screen.Turntable;
                Assert.That(stage, Is.Not.Null, "world " + (world + 1) + ": no turntable stage");
                Assert.That(stage.Model, Is.Not.Null, "world " + (world + 1) + ": no model mounted");
                Assert.That(stage.Model.name, Is.EqualTo("Weapon_" + expected[world]), "world " + (world + 1));
                Assert.That(stage.Model.IsChildOf(stage.StageCamera.transform.parent), Is.True,
                    "world " + (world + 1) + ": model is not under the stage camera's pivot");
                RenderTexture rt = stage.Texture;
                Assert.That(rt, Is.Not.Null);
                Assert.That(rt.IsCreated(), Is.True);

                screen.Close();
                Assert.That(stage.Model, Is.Null, "world " + (world + 1) + ": model survived Close()");
                Assert.That(stage.Texture, Is.Null, "world " + (world + 1) + ": RenderTexture survived Close()");
                Assert.That(rt == null || !rt.IsCreated(), Is.True, "world " + (world + 1) + ": RenderTexture not released");
            }

            // Phone canvas (852x393): the band is too short - hidden, and no stage / RenderTexture is created.
            WeaponSystemState.Reset();
            RigBoard.ResetForTests();
            WeaponSystemState.ApplyWeaponCoreMorph(0);
            WeaponsScreen phone = NewScreen();
            phone.Open();
            phone.ApplyBoardScale(852f / 393f, 393);
            Assert.That(phone.TurntableImage, Is.Null, "phone layout must not build the turntable image");
            Assert.That(phone.Turntable == null || phone.Turntable.Texture == null, Is.True, "phone layout must not create a RenderTexture");
        }
    }
}
