using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1699: a destroyed pylon is a flat wreck plate Max walks over (resolved renderer bounds), and a rebuild restores it.</summary>
    public sealed class MV1699DestroyedPylonIsFlatTests
    {
        private GameObject _go;

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
            Pylon.ResetRegistry();
        }

        [Test]
        public void DestroyedPylon_EveryVisibleRendererIsWithin6cmOfTheFloor_AndRebuildRestoresBody_MV1699()
        {
            Pylon.ResetRegistry();
            _go = new GameObject("MV1699Pylon");
            var pylon = _go.AddComponent<Pylon>();
            pylon.SetWorldIndex(WorldCatalog.IndexOf(WorldIds.City));
            pylon.Build();
            pylon.SetListedGuns(new[] { ShedFittingKind.Spiker, ShedFittingKind.Laser });
            PylonVisual v = pylon.Visual;
            Assert.IsNotNull(v);

            v.SetHealth01(0f);
            float floor = v.transform.position.y, worst = 0f;
            foreach (Renderer r in v.GetComponentsInChildren<Renderer>(false))
                worst = Mathf.Max(worst, r.bounds.max.y - floor);
            Assert.LessOrEqual(worst, 0.06f, "highest visible wreck renderer above the floor (m)");

            v.SetHealth01(1f);
            Assert.AreEqual(1f, v.body.localScale.y, 0.0001f, "body scale after rebuild");
            float tall = 0f;
            foreach (Renderer r in v.GetComponentsInChildren<Renderer>(false)) tall = Mathf.Max(tall, r.bounds.max.y - floor);
            Assert.Greater(tall, 0.5f, "pylon stands tall again");
        }
    }
}
