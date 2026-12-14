using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using MaxWorlds.Arena;
using MaxWorlds.Combat;
using MaxWorlds.Player;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1577 (supersedes the MV-1537 capacity-proportional lengths): the top-HUD bars' LENGTH goes by
    /// upgrade LEVEL, not raw capacity. Asserts the resolved frame widths of the real
    /// <see cref="MaxStatusBars"/>: health and weapon both draw 0.25 W at level 0 (MV-1628; was 0.625), 0.625 W at half the
    /// levels and W at the top level, for RCDA, LPPE and Ricochet; and no MV-1537 outline Image is active.
    ///
    /// Fails on base (this test updated alone): the RCDA weapon frame at level 0 is ~0.2 W and health ~0.67 W,
    /// the outline Images still exist, and HudBarScale.LiveHealthFrameRatio does not exist (CS0117).
    /// </summary>
    public sealed class MV1537BarLengthTests
    {
        [SetUp]
        [TearDown]
        public void Clear()
        {
            WeaponSystemState.Reset();   // also resets RigState and RigBoard to World 1
            RigState.Reset();
            RigBoard.ResetForTests();
        }

        private static void RaiseTo(string id, int level)
        {
            if (RigState.Level(id) == 0) Assert.That(RigState.AcquireCap(id), Is.True, $"sanity: {id} acquirable");
            while (RigState.Level(id) < level) Assert.That(RigState.RaiseLevel(id), Is.True, $"sanity: {id} raise");
        }

        private static (float health, float weapon) Widths(MaxStatusBars bars)
        {
            bars.SetBarRatios(HudBarScale.LiveHealthFrameRatio(), HudBarScale.LiveWeaponFrameRatio());
            bars.Tick(10f, 0f, null, 1f, Color.cyan);   // 10 s: any growth has finished
            return (bars.HealthRect.sizeDelta.x, bars.WeaponRect.sizeDelta.x);
        }

        [TestCase(WorldIds.Backyard, WeaponCatalog.PrimaryKind.Rcda, "p_flw")]
        [TestCase(WorldIds.Stormdrain, WeaponCatalog.PrimaryKind.Lppe, "p_cap")]
        [TestCase(WorldIds.City, WeaponCatalog.PrimaryKind.Ricochet, "p_cap")]
        public void BothBarsStartEqualAndGrowLinearlyByLevel(string world, WeaponCatalog.PrimaryKind kind, string capId)
        {
            int idx = WorldCatalog.IndexOf(world);
            RigBoard.UseWorld(idx);
            if (kind != WeaponCatalog.PrimaryKind.Rcda) WeaponSystemState.ApplyWeaponCoreMorph(idx);
            WeaponSystemState.ActivePrimary = kind;
            RigState.UnlockCategory("PRIMARY");
            RigState.UnlockCategory("ENERGY");

            var root = new GameObject("MV-1577 root", typeof(RectTransform));
            try
            {
                var bars = new MaxStatusBars((RectTransform)root.transform, (RectTransform)root.transform);
                const float W = MaxStatusBars.BarWidth;
                int wTop = HudBarScale.CapacityTopLevel(kind);
                int hTop = RigBoard.MaxLevel("e_hp");
                Assert.That(wTop, Is.GreaterThan(1), "sanity: the primary has a capacity track");
                Assert.That(hTop, Is.GreaterThan(1), "sanity: e_hp has levels");

                var w = Widths(bars);
                Assert.That(w.health, Is.EqualTo(0.25f * W).Within(1f), "health at level 0");
                Assert.That(w.weapon, Is.EqualTo(0.25f * W).Within(1f), "weapon at level 0");

                RaiseTo(capId, wTop / 2); RaiseTo("e_hp", hTop / 2);
                w = Widths(bars);
                float wHalf = (0.25f + 0.75f * (wTop / 2) / wTop) * W, hHalf = (0.25f + 0.75f * (hTop / 2) / hTop) * W;
                Assert.That(w.weapon, Is.EqualTo(wHalf).Within(1f), "weapon at half the levels");
                Assert.That(w.health, Is.EqualTo(hHalf).Within(1f), "health at half the levels");

                RaiseTo(capId, wTop); RaiseTo("e_hp", hTop);
                w = Widths(bars);
                Assert.That(w.weapon, Is.EqualTo(W).Within(1f), "weapon at the top level");
                Assert.That(w.health, Is.EqualTo(W).Within(1f), "health at the top level");

                foreach (var img in root.GetComponentsInChildren<Image>(false))
                    Assert.That(img.gameObject.name, Does.Not.Contain("Capacity Outline"), "MV-1537 outline");
                foreach (var t in root.GetComponentsInChildren<RectTransform>(false))
                    if (t.name.Contains("Capacity Outline"))
                        Assert.That(t.GetComponentsInChildren<Image>(false), Is.Empty, "no outline Image under " + t.name);
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
