using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1687: the City pylon wears the signed-off Pylon_W3 prefab and PylonVisual shows its health state.
    /// Listing spiker + laser and taking 50% damage must read Health 0.5, the blown panel up, the intact panel
    /// down, the Spiker mount (A) shown, the Laser mount (B, the last listed) hidden, and the unlisted Missile (C) hidden.
    /// </summary>
    public sealed class MV1687PylonVisualStateTests
    {
        private GameObject _go;

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
            Pylon.ResetRegistry();
        }

        [Test]
        public void CityPylonAtHalfHealth_ShowsBlownPanel_AndHidesTheLastListedGun_MV1687()
        {
            Pylon.ResetRegistry();
            _go = new GameObject("MV1687Pylon");
            var pylon = _go.AddComponent<Pylon>();
            pylon.SetWorldIndex(WorldCatalog.IndexOf(WorldIds.City));
            pylon.Build();
            pylon.SetListedGuns(new[] { ShedFittingKind.Spiker, ShedFittingKind.Laser });

            pylon.TakeDamage(new DamageInfo(pylon.MaxHealth * 0.5f, pylon.transform.position, Vector3.down, Team.Player));

            PylonVisual v = pylon.Visual;
            Assert.IsNotNull(v, "the City prefab must load from Resources/Models/Pylon");
            Assert.AreEqual(0.5f, v.Health, 0.001f);
            Assert.IsTrue(v.blownPanel.activeSelf, "blown panel");
            Assert.IsFalse(v.intactPanel.activeSelf, "intact panel");
            Assert.IsTrue(FindDeep(v.transform, "GunA_Spiker").gameObject.activeSelf, "GunA_Spiker");
            Assert.IsFalse(FindDeep(v.transform, "GunB_Laser").gameObject.activeSelf, "GunB_Laser (last listed) lost to damage");
            Assert.IsFalse(FindDeep(v.transform, "GunC_Missile").gameObject.activeSelf, "GunC_Missile (not listed)");
        }

        private static Transform FindDeep(Transform t, string n)
        {
            if (t.name == n) return t;
            for (int i = 0; i < t.childCount; i++) { var r = FindDeep(t.GetChild(i), n); if (r != null) return r; }
            return null;
        }
    }
}
