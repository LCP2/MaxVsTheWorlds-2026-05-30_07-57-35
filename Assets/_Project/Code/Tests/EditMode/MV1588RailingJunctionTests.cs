using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Rendering;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1588 - ONE test (MV-465 Rule 1), Tier 2 resolved values: railing runs meet on one shared
    /// junction post. L corner, T join, far-apart runs, and the live City a4 railing's post spacing.</summary>
    public sealed class MV1588RailingJunctionTests
    {
        [Test]
        public void RailingRuns_MeetOnOneSharedJunctionPost_AndNoPostsDouble()
        {
            // L: 6x0.2 at z=4 centre x=3, and 0.2x4 at x=6.1 centre z=2.
            var l = RailingJunctions.Resolve(new List<(Vector3, Vector3)>
            {
                (new Vector3(3f, 0f, 4f), new Vector3(6f, 1.1f, 0.2f)),
                (new Vector3(6.1f, 0f, 2f), new Vector3(0.2f, 1.1f, 4f)),
            });
            Assert.AreEqual(1, l.JunctionPosts.Count, "L junction post count");
            Assert.AreEqual(6.1f, l.JunctionPosts[0].x, 0.02f);
            Assert.AreEqual(4.0f, l.JunctionPosts[0].z, 0.02f);
            // Run 0 runs along +x: its end meets the junction. Run 1 runs along -z: its start meets it.
            Assert.IsTrue(l.Runs[0].DropEndPost, "run0 end post dropped");
            Assert.IsTrue(l.Runs[1].DropStartPost, "run1 start post dropped");
            Assert.AreEqual(6.1f, l.Runs[0].EndPoint.x, 0.02f, "run0 rail reaches junction x");
            Assert.AreEqual(4.0f, l.Runs[1].StartPoint.z, 0.02f, "run1 rail reaches junction z");

            // T: a 5x0.2 run at z=5 ending at x=5.9 against the side of a 0.2x8 through-run at x=6 (z 1..9).
            var t = RailingJunctions.Resolve(new List<(Vector3, Vector3)>
            {
                (new Vector3(3.4f, 0f, 5f), new Vector3(5f, 1.1f, 0.2f)),
                (new Vector3(6f, 0f, 5f), new Vector3(0.2f, 1.1f, 8f)),
            });
            Assert.AreEqual(1, t.JunctionPosts.Count, "T junction post count");
            Assert.AreEqual(6.0f, t.JunctionPosts[0].x, 0.02f);
            Assert.AreEqual(5.0f, t.JunctionPosts[0].z, 0.02f);
            Assert.IsTrue(t.Runs[0].DropEndPost, "T: ending run drops its end post");
            Assert.IsFalse(t.Runs[1].DropStartPost || t.Runs[1].DropEndPost, "T: through-run keeps its end posts");

            // 1 m apart: no junction.
            var far = RailingJunctions.Resolve(new List<(Vector3, Vector3)>
            {
                (new Vector3(3f, 0f, 4f), new Vector3(6f, 1.1f, 0.2f)),
                (new Vector3(7.5f, 0f, 2f), new Vector3(0.2f, 1.1f, 4f)),
            });
            Assert.AreEqual(0, far.JunctionPosts.Count, "no junction for separated runs");

            // Live City a4: no two railing posts (run posts + junction posts) closer than 0.3 m.
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);
            var runs = new List<(Vector3, Vector3)>();
            foreach (MapEntity e in map.entities)
                if (e != null && e.id.StartsWith("a4_") && e.kind == "cover" && e.dressing == "railing")
                    runs.Add((new Vector3(e.x, 0f, e.z), new Vector3(e.width, 1.1f, e.depth)));
            Assert.GreaterOrEqual(runs.Count, 5, "a4 railing runs");
            RailingJunctions.Result r = RailingJunctions.Resolve(runs);
            List<Vector3> posts = RailingJunctions.AllPostPositions(r);
            float min = float.MaxValue;
            for (int i = 0; i < posts.Count; i++)
                for (int j = i + 1; j < posts.Count; j++)
                    min = Mathf.Min(min, Vector3.Distance(posts[i], posts[j]));
            Assert.GreaterOrEqual(min, 0.3f, "closest two a4 railing posts (m)");
        }
    }
}
