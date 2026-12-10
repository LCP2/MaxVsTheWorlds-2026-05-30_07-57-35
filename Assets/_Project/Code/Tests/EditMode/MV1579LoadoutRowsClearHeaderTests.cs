using System.Linq;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1579 (the one new test): the LOADOUT rows were laid out from the screen root's CENTRE while the
    /// header hangs from its TOP, so any top safe-area inset (notch / browser chrome) slid the PRIMARY row
    /// up over WORLD n / world name / CHOOSE YOUR LOADOUT. Resolved value (Tier 2): the PRIMARY label's and
    /// first card's top edge, in world space, never rise above the sub-title's bottom edge.
    ///
    /// Guards MV-1579: sole EditMode guard of header/rows separation under a safe-area inset.
    /// </summary>
    public sealed class MV1579LoadoutRowsClearHeaderTests
    {
        private GameObject _go;

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
        }

        [Test]
        public void PrimaryRow_StaysBelowHeader_UnderATopSafeAreaInset()
        {
            _go = new GameObject("LoadoutScreen-test");
            var screen = _go.AddComponent<LoadoutScreen>();
            int world = WorldCatalog.Count - 1;
            var primaries = WorldCatalog.OwnedPrimariesThroughWorld(world).Distinct().ToList();
            var secondaries = WorldCatalog.OwnedSecondariesThroughWorld(world).Distinct().ToList();
            screen.OpenWithOwnedSets(world, primaries, secondaries, null);

            // A 216-unit top inset, applied straight to the safe-area root (SafeArea.Apply never runs
            // under the EditMode runner, see its own MV-549 note, so its effect is set directly).
            var safeRoot = (RectTransform)_go.transform.Find("Loadout Canvas/Safe Area");
            safeRoot.offsetMax = new Vector2(0f, -216f);
            Canvas.ForceUpdateCanvases();

            float subTitleBottom = WorldBottom(screen.HeaderRects[2]);
            Assert.LessOrEqual(WorldTop(screen.PrimaryLabelRect), subTitleBottom + 0.01f,
                "PRIMARY label must sit below CHOOSE YOUR LOADOUT");
            Assert.LessOrEqual(WorldTop(screen.PrimaryCardRect(0)), subTitleBottom + 0.01f,
                "first PRIMARY card must sit below CHOOSE YOUR LOADOUT");
            screen.Close();
        }

        private static float WorldTop(RectTransform rt)
        {
            var c = new Vector3[4]; rt.GetWorldCorners(c); return c.Max(v => v.y);
        }

        private static float WorldBottom(RectTransform rt)
        {
            var c = new Vector3[4]; rt.GetWorldCorners(c); return c.Min(v => v.y);
        }
    }
}
