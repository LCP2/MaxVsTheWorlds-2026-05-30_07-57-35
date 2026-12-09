using NUnit.Framework;
using UnityEngine;
using MaxWorlds.CameraRig;
using MaxWorlds.Core;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1566: Worlds 2-5 rest 7% further out than World 1 (phone class).</summary>
    public sealed class MV1566WorldCameraZoomTests
    {
        private GameObject _go;
        private bool? _savedPhone;

        [SetUp] public void SetUp() { _savedPhone = FixedAngleCameraRig.SimulatePhoneClass; DevTuning.WorldZoomScale = null; }

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
            FixedAngleCameraRig.SimulatePhoneClass = _savedPhone;
            DevTuning.WorldZoomScale = null;
        }

        [Test]
        public void RestingDistanceIsScaledPerWorldAndSurvivesATeleportZoomCycle()
        {
            FixedAngleCameraRig.SimulatePhoneClass = true;
            _go = new GameObject("CameraRig");
            var rig = _go.AddComponent<FixedAngleCameraRig>();
            rig.ApplyDeviceDefault();

            rig.SetWorld(0);
            Assert.That(rig.Distance, Is.EqualTo(FixedAngleCameraRig.PhoneDistance).Within(0.01f), "World 1 unchanged");

            for (int w = 1; w <= 4; w++)
            {
                rig.SetWorld(w);
                Assert.That(rig.Distance, Is.EqualTo(FixedAngleCameraRig.PhoneDistance * 1.07f).Within(0.01f),
                    $"World {w + 1} rests at 107% of PhoneDistance");
            }

            // Teleport zoom cycle in World 2: TeleportZoomController captures rig.Distance as its rest
            // distance, zooms out, then SetDistance(rest) on release.
            rig.SetWorld(1);
            float rest = rig.Distance;
            rig.SetDistance(rest * 1.5f);
            rig.SetDistance(rest);
            Assert.That(rig.Distance, Is.EqualTo(FixedAngleCameraRig.PhoneDistance * 1.07f).Within(0.01f));
            Assert.That(rig.Distance, Is.InRange(FixedAngleCameraRig.MinDistance, FixedAngleCameraRig.MaxDistance));
        }
    }
}
