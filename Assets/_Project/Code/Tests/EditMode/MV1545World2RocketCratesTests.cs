using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1545: World 2 (Stormdrain, the Shoulder Rack's world) authors Rocket Crates. One test (Rule 1), failing
    /// on the pre-change main (no area authors rocketCrates). Tier 2: loads the real world2 config, builds the
    /// MapData, and measures each area a3-a31's crate positions against the ticket's own thresholds: clear of
    /// cover, sludge, decks, replicator bodies / IN lanes / OUT pads (crate footprint 0.8 m), at least 4 m from
    /// every gate mouth, and within 6 m of a replicator or garrison entry. Reachability is deliberately NOT
    /// asserted (DECISIONS.md section 4, MV-875 / MV-900).
    /// </summary>
    public sealed class MV1545World2RocketCratesTests
    {
        private const float Half = WorldMapLoader.RocketCrateFootprint * 0.5f;

        private static Rect Local(WorldArea a, float x, float z, float w, float d) =>
            new Rect(a.origin.x + x, a.origin.z + z, w, d);

        private static float Dist(Vector2 p, Rect r)
        {
            float dx = Mathf.Max(0f, Mathf.Max(r.xMin - p.x, p.x - r.xMax));
            float dz = Mathf.Max(0f, Mathf.Max(r.yMin - p.y, p.y - r.yMax));
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static Vector2 Dir(string facing) =>
            facing == "N" ? Vector2.up : facing == "E" ? Vector2.right : facing == "W" ? Vector2.left : Vector2.down;

        private static Rect Directional(Vector2 c, Vector2 dir, float depth, float width)
        {
            Vector2 face = c + dir * 1f, far = face + dir * depth;
            return Mathf.Abs(dir.y) > 0.5f
                ? new Rect(c.x - width * 0.5f, Mathf.Min(face.y, far.y), width, depth)
                : new Rect(Mathf.Min(face.x, far.x), c.y - width * 0.5f, depth, width);
        }

        [Test]
        public void World2A3ToA31_EachAuthorsClearStrongholdRocketCrates()
        {
            WorldConfig w2 = WorldLibrary.Load(WorldLibrary.World2);
            Assert.IsNotNull(w2, "world2_config.json failed to load");
            Assert.IsTrue(WorldMapLoader.TryLoad(w2, out MapData map, out string loadReason), loadReason);
            Assert.IsTrue(MapValidation.Validate(map, out string valReason), valReason);

            var gates = new List<Vector2>();
            foreach (MapLink link in map.links)
                if (link != null && MapGeometry.Doorway(map, link, out bool alongX, out float coord, out Span hole))
                    gates.Add(alongX ? new Vector2(hole.Mid, coord) : new Vector2(coord, hole.Mid));

            var covers = map.entities.Where(e => e != null && e.Kind == EntityKind.Cover).Select(e => e.ToCover()).ToList();
            var decks = w2.areas.SelectMany(a => (a.decks ?? new WorldDeck[0]).Select(d => Local(a, d.x, d.z, d.w, d.d))).ToList();
            var failures = new List<string>();
            int total = 0;
            foreach (WorldArea a in w2.areas.Where(x => x.index >= 3 && x.id.StartsWith("a")))
            {
                WorldRocketCrate[] crates = a.rocketCrates ?? new WorldRocketCrate[0];
                int expected = (a.replicators != null && a.replicators.Length >= 3) ? 2 : 1;
                if (crates.Length < 1) { failures.Add(a.id + ": no rocket crate"); continue; }
                if (crates.Length != expected && a.id != "a19" && a.id != "a21") failures.Add(a.id + ": " + crates.Length + " crates, expected " + expected);
                total += crates.Length;

                WorldArea floor = string.IsNullOrEmpty(a.overlays) ? a : w2.areas.First(x => x.id == a.overlays);
                var reps = (a.replicators ?? new WorldReplicator[0]).Concat(floor.replicators ?? new WorldReplicator[0]).ToList();
                var sludge = (floor.sludge ?? new WorldSludge[0]).Select(s => Local(floor, s.x, s.z, s.w, s.d)).ToList();
                foreach (WorldRocketCrate c in crates)
                {
                    var p = new Vector2(c.x, c.z);
                    string tag = a.id + " " + c.id + " " + p + ": ";
                    foreach (ArenaCover cv in covers) if (cv.DistanceTo(p) < Half) failures.Add(tag + "inside/touching cover");
                    foreach (Rect r in sludge) if (Dist(p, r) < Half) failures.Add(tag + "in sludge");
                    foreach (Rect r in decks) if (Dist(p, r) < Half) failures.Add(tag + "on/under a deck");
                    foreach (WorldReplicator r in reps)
                    {
                        var rc = new Vector2(r.x, r.z);
                        Vector2 dir = Dir(r.facing);
                        if (Dist(p, new Rect(rc.x - 1f, rc.y - 1f, 2f, 2f)) < Half) failures.Add(tag + "in replicator body " + r.id);
                        if (Dist(p, Directional(rc, dir, MapValidation.ReplicatorLaneDepth, MapValidation.ReplicatorLaneWidth)) < Half)
                            failures.Add(tag + "in IN lane of " + r.id);
                        if (Dist(p, Directional(rc, -dir, MapValidation.ReplicatorPadDepth, MapValidation.ReplicatorPadWidth)) < Half)
                            failures.Add(tag + "on OUT pad of " + r.id);
                    }
                    foreach (Vector2 g in gates) if (Vector2.Distance(p, g) < 4f) failures.Add(tag + "within 4 m of a gate " + g);
                    bool stronghold = reps.Any(r => Vector2.Distance(p, new Vector2(r.x, r.z)) <= 6f) ||
                                      (a.garrison ?? new WorldGarrisonEntry[0]).Any(g => g != null && Vector2.Distance(p, new Vector2(g.x, g.z)) <= 6f);
                    if (!stronghold && a.id != "a19" && a.id != "a21") failures.Add(tag + "more than 6 m from any replicator or garrison entry");
                }
            }
            Assert.AreEqual(101, total, "World 2 total Rocket Crates (MV-1635: 35 + 6 a19 + 60 a21 from Lee's V14 sheet)");
            Assert.IsEmpty(failures, "MV-1545 World 2 Rocket Crate failures:\n" + string.Join("\n", failures));
        }
    }
}
