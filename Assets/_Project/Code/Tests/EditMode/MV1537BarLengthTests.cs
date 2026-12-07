using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Combat;
using MaxWorlds.Player;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1537: the top-HUD bars' LENGTH shows capacity bought. Asserts the resolved rect widths of the
    /// real <see cref="MaxStatusBars"/>: in World 1 the weapon frame is capacity(level)/capacity(top) of
    /// W at p_flw 0 and at its max, spending the same 20 energy moves the fill the same pixels at both
    /// levels, and the health frame is 500/750 of W at e_hp 0 and all of W at 8.
    ///
    /// Fails on base (this test added alone): HudBarScale / SetBarRatios do not exist (CS0117/CS1061).
    /// </summary>
    public sealed class MV1537BarLengthTests
    {
        [SetUp]
        [TearDown]
        public void Clear() => WeaponSystemState.Reset();   // also resets RigState and RigBoard to World 1

        private static void RaiseTo(string id, int level)
        {
            while (RigState.Level(id) < level) Assert.That(RigState.RaiseLevel(id), Is.True, $"sanity: {id} raise");
        }

        private static (float frame, float fill) Draw(MaxStatusBars bars, float ratioHealth, float ratioWeapon, float tank)
        {
            bars.SetBarRatios(ratioHealth, ratioWeapon);
            bars.Tick(10f, 0f, null, tank, Color.cyan);   // 10 s: any growth has finished
            return (bars.WeaponRect.sizeDelta.x, bars.WeaponFill.rectTransform.sizeDelta.x);
        }

        [Test]
        public void BarLengthsFollowCapacity_AndEnergyDrainsTheSameDistanceAtAnyLevel()
        {
            RigBoard.UseWorld(WorldCatalog.IndexOf(WorldIds.Backyard));
            RigState.UnlockCategory("PRIMARY");
            RigState.UnlockCategory("ENERGY");

            var root = new GameObject("MV-1537 root", typeof(RectTransform));
            try
            {
                var bars = new MaxStatusBars((RectTransform)root.transform, (RectTransform)root.transform);
                const float W = MaxStatusBars.BarWidth;
                var rcda = WeaponCatalog.PrimaryKind.Rcda;
                int top = WeaponCatalog.MaxLevel(WeaponTrackKind.Capacity);
                float drop0, drop8;

                // ---- level 0
                float hp0 = HudBarScale.HealthFrameRatio(500f, 750f);
                Assert.That(RigState.Level("p_flw"), Is.EqualTo(0), "sanity: fresh world is at capacity 0");
                float w0 = HudBarScale.LiveWeaponFrameRatio();
                Assert.That(w0, Is.EqualTo(HudBarScale.WeaponCapacity(rcda, 0) / HudBarScale.WeaponCapacity(rcda, top)).Within(1e-4f));
                var full0 = Draw(bars, hp0, w0, 1f);
                Assert.That(bars.HealthRect.sizeDelta.x, Is.EqualTo(W * 500f / 750f).Within(0.01f), "health frame at e_hp 0");
                Assert.That(full0.frame, Is.EqualTo(W * w0).Within(0.01f), "weapon frame at capacity 0");
                // spend 20 energy (base-drain units): the tank falls 20 x drainFactor / MaxEnergy
                drop0 = full0.fill - Draw(bars, hp0, w0, 1f - 20f * HudBarScale.RcdaDrainFactor(0) / BlasterTuning.MaxEnergy).fill;

                // ---- level 8 (max)
                Assert.That(RigState.AcquireCap("p_flw"), Is.True, "sanity: p_flw must be acquirable");
                Assert.That(RigState.AcquireCap("e_hp"), Is.True, "sanity: e_hp must be acquirable");
                RaiseTo("p_flw", top);
                RaiseTo("e_hp", 8);
                float hp8 = HudBarScale.HealthFrameRatio(750f, 750f);
                float w8 = HudBarScale.LiveWeaponFrameRatio();
                var full8 = Draw(bars, hp8, w8, 1f);
                Assert.That(bars.HealthRect.sizeDelta.x, Is.EqualTo(W).Within(0.01f), "health frame at e_hp 8");
                Assert.That(full8.frame, Is.EqualTo(W).Within(0.01f), "weapon frame at max capacity");
                drop8 = full8.fill - Draw(bars, hp8, w8, 1f - 20f * HudBarScale.RcdaDrainFactor(top) / BlasterTuning.MaxEnergy).fill;

                Assert.That(drop0, Is.GreaterThan(1f), "sanity: spending 20 moves the fill");
                Assert.That(drop8, Is.EqualTo(drop0).Within(0.05f), "20 energy must move the fill the same pixels at both levels");
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
