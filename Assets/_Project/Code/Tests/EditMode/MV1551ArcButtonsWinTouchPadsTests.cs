using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Pickups;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1551 (the one new test): every ability-arc button must be the top-most raycast hit over its
    /// whole disc, and the fire stick's own pad must still own its centre. Fails on the base commit: the
    /// "Aim Touch" pad is a later sibling than the arc buttons and its square corner swallows the
    /// Sentinel button (slot 2). The top-most hit is resolved in draw order (depth-first hierarchy order,
    /// last wins) over every active raycastTarget Graphic whose rect contains the point.
    /// </summary>
    public sealed class MV1551ArcButtonsWinTouchPadsTests
    {
        [SetUp]
        public void SetUp()
        {
            WeaponSystemState.Reset();
            RigState.Reset();
            PickupWallet.Reset();
            RigBoard.ResetForTests();
            foreach (string id in RigBoard.AllCategoryIds) RigState.UnlockCategory(id);
        }

        [TearDown]
        public void TearDown()
        {
            WeaponSystemState.Reset();
            RigState.Reset();
            PickupWallet.Reset();
            RigBoard.ResetForTests();
        }

        [Test]
        public void ArcButtonsWinTapsOverTheirWholeDiscAndFireStickKeepsItsCentre_MV1551()
        {
            Assert.That(WeaponSystemState.Acquire(AbilityKind.ForceField), Is.True, "fixture: FF");
            Assert.That(WeaponSystemState.Acquire(AbilityKind.Teleport), Is.True, "fixture: TP");
            Assert.That(WeaponSystemState.Acquire(AbilityKind.Sentinels), Is.True, "fixture: S");
            RigBoard.UseWorld(WorldCatalog.IndexOf(WorldIds.Reef));   // World 3 carries p_trp
            RigState.AcquireCap("p_trp");
            Assert.That(RigState.IsOwned("p_trp"), Is.True, "fixture: Trap");

            var hudGo = new GameObject("HUD");
            HudController hud = null;
            try
            {
                hud = hudGo.AddComponent<HudController>();
                Invoke(hud, "Awake");
                Invoke(hud, "OnEnable");
                Canvas.ForceUpdateCanvases();

                foreach (string name in new[] { "Force Field Button", "Teleport Button", "Sentinel Button", "Trap Button" })
                {
                    var b = FindRect(hudGo, name);
                    Assert.That(b, Is.Not.Null, name);
                    Assert.That(b.gameObject.activeInHierarchy, Is.True, name + " must be visible (fixture)");
                    Vector3 c = Centre(b);
                    float d = 30f * b.lossyScale.x;
                    foreach (Vector3 off in new[] { Vector3.zero, new Vector3(d, 0, 0), new Vector3(-d, 0, 0), new Vector3(0, d, 0), new Vector3(0, -d, 0) })
                    {
                        var top = TopHit(hudGo, c + off);
                        Assert.That(top, Is.Not.Null, $"{name} at offset {off}: nothing hit");
                        Assert.That(top.transform.IsChildOf(b), Is.True,
                            $"{name} at offset {off}: top-most hit is '{top.name}' (parent '{top.transform.parent.name}'), not the button");
                    }
                }

                var aim = FindRect(hudGo, "Aim Joystick");
                var centreHit = TopHit(hudGo, Centre(aim));
                Assert.That(centreHit, Is.Not.Null, "fire-stick centre: nothing hit");
                Assert.That(centreHit.name, Is.EqualTo("Aim Touch"), "fire-stick centre must still hit the Aim Touch pad");
            }
            finally
            {
                if (hud != null) Invoke(hud, "OnDisable");
                Object.DestroyImmediate(hudGo);
            }
        }

        private static Vector3 Centre(RectTransform r)
        {
            var c = new Vector3[4];
            r.GetWorldCorners(c);
            return (c[0] + c[2]) * 0.5f;
        }

        private static Graphic TopHit(GameObject root, Vector3 world)
        {
            Graphic top = null;
            foreach (var g in root.GetComponentsInChildren<Graphic>(false))
            {
                if (!g.raycastTarget || !g.gameObject.activeInHierarchy) continue;
                var c = new Vector3[4];
                g.rectTransform.GetWorldCorners(c);
                if (world.x >= c[0].x && world.x <= c[2].x && world.y >= c[0].y && world.y <= c[2].y) top = g;
            }
            return top;
        }

        private static RectTransform FindRect(GameObject go, string name)
        {
            foreach (var t in go.GetComponentsInChildren<RectTransform>(true))
                if (t.name == name) return t;
            return null;
        }

        private static void Invoke(Object component, string methodName) =>
            component.GetType().GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(component, null);
    }
}
