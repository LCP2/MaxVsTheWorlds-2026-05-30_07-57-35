using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1521 (testing policy Rule 1, one new test): City V15 gives every area +25% floor. Asserts the
    /// resolved footprint of a1..a30 against its V14 size, that the a30 -> World 4 corridor still starts
    /// on a30's own wall in the new config, and that every gate's two wall points coincide.
    /// </summary>
    public sealed class MV1521CityV15ExpansionTests
    {
        // V14 (main 5ccbf5f) sizes, w then d, a1..a30.
        private static readonly float[] V14 =
        {
            44,24, 22,40, 34,22, 30,30, 37.4f,25.4f, 28,34, 40,22, 48,40, 36,26, 32,28,
            25.4f,37.4f, 34,28, 36,36, 22,40, 46,46, 30,34, 41.4f,25.4f, 30,32, 33.4f,25.4f, 24,44,
            34,34, 46,38, 40,22, 32,34, 37.4f,25.4f, 32,32, 40,30, 24,42, 36,34, 50,40,
        };

        private static Vector2 WallPoint(WorldArea area, WorldGateEndpoint e)
        {
            Assert.IsTrue(WallEnums.TryParse(e.wall, out Wall wall), $"bad wall '{e.wall}' on {e.area}");
            Span span = area.WallSpan(wall);
            float along = Mathf.Lerp(span.Min, span.Max, e.pos);
            float coord = area.WallCoord(wall);
            return area.WallRunsAlongX(wall) ? new Vector2(along, coord) : new Vector2(coord, along);
        }

        [Test]
        public void CityV15_AreasGrewAboutQuarter_CorridorOnA30Wall_GatesCoincide()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsNotNull(cfg, "city_config failed to load - see the error log above.");

            for (int i = 1; i <= 30; i++)
            {
                WorldArea a = cfg.Area("a" + i);
                Assert.IsNotNull(a, "a" + i);
                float v14Area = V14[(i - 1) * 2] * V14[(i - 1) * 2 + 1];
                float ratio = a.size.w * a.size.d / v14Area;
                Assert.That(ratio, Is.InRange(1.18f, 1.33f), $"a{i} area ratio {ratio:F3} ({a.size.w}x{a.size.d})");
            }

            WorldTransitionEntry entry = WorldTransitions.For(WorldCatalog.IndexOf(WorldIds.City));
            Assert.IsNotNull(entry, "City must author a transition into World 4.");
            WorldArea a30 = entry.ExitArea(cfg);
            Assert.AreEqual("a30", a30.id);
            Vector2 mouth = entry.ExitDoorMouth(cfg);
            Rect fp = a30.Footprint;
            float wallCoord = a30.WallCoord(entry.ExitWall);
            float onWall = a30.WallRunsAlongX(entry.ExitWall) ? mouth.y : mouth.x;
            float alongWall = a30.WallRunsAlongX(entry.ExitWall) ? mouth.x : mouth.y;
            Span span = a30.WallSpan(entry.ExitWall);
            Assert.AreEqual(wallCoord, onWall, 0.05f, "corridor mouth must sit on a30's wall line");
            Assert.That(alongWall, Is.InRange(span.Min, span.Max), $"corridor mouth must lie within a30's wall span (footprint {fp})");

            foreach (WorldGate g in cfg.gates)
            {
                Vector2 p = WallPoint(cfg.Area(g.from.area), g.from);
                Vector2 q = WallPoint(cfg.Area(g.to.area), g.to);
                Assert.Less(Vector2.Distance(p, q), 0.05f, $"gate {g.id} wall points {p} vs {q}");
            }
        }
    }
}
