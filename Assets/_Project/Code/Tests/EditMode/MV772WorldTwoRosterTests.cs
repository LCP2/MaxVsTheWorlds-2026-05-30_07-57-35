using System.Globalization;
using System.Text;
using NUnit.Framework;
using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-772 — World 2's garrison was 63% World 1 roster (bolter/gunner/heavy/bruiser/blinker/launcher):
    /// a player crossing into the Stormdrain mostly met the enemies they had just learned in World 1, in a
    /// different colour. The ticket's conversion table (bolter/gunner→turret, heavy/bruiser→charger,
    /// launcher→sludger, blinker→lurker, brute untouched) re-authors <c>kind</c> only — x/z/level stay
    /// exactly as authored, with one documented exception: a handful of blinker→lurker conversions landed
    /// off any authored grate (<see cref="MapValidation.WorldLurkerGrates"/>, MV-688/MV-724, requires every
    /// lurker to sit on one). Per the ticket's own fallback, each such entry was either moved onto the
    /// nearest grate in its own area (a16 x2, a21 x1 — the only areas with off-grate conversions that also
    /// carry a grate) or left as a blinker (a9 x1, a15 x1, a19 x2 — areas with no grate at all to move onto).
    ///
    /// One consolidated test (testing policy MV-465, Rule 1) asserting RESOLVED values (Tier 2): the loaded
    /// composition share, that MapValidation still passes (which transitively proves every lurker is on a
    /// grate), and a hash of every entry's x/z guarding that nothing else moved.
    ///
    /// Proven to fail on d63a61c (pre-fix, World 2 still 63% World 1 roster): the four-kind share assertion
    /// below fails with "Expected: greater than or equal to 0.58 ... But was 0.369811..." (98 of 265
    /// placements were sludger/charger/turret/lurker before this ticket).
    ///
    /// MV-865 (World 2 re-author) rebuilt areas 1-14 straight from Lee's sheet — his own drawn cell
    /// counts, not a re-run of this ticket's conversion table — raising the total to 412 placements and,
    /// since the sheet freely mixes in plenty of rusher/gunner/blinker/heavy/bruiser/brute/launcher/
    /// bolter cells on its own authority, settling World 2's own kinds (sludger/charger/turret/lurker)
    /// at 49.3% (203/412) rather than the narrower 57-64% this ticket's conversion alone produced. The
    /// floor is widened to comfortably admit that, while staying well clear of the ~37% a genuine
    /// full-revert-to-World-1 would read at — the actual regression this assertion exists to catch.
    ///
    /// MV-875 (workbook edits + a1-a13 conversion repair) dropped the total to 407 (a9 brute 2→1, a11
    /// turret 4→3/gunner 25→24/sludger 14→13/launcher 1→0) and moved a13's garrison and 45 other entries
    /// (a7/a8/a10/a11/a12/a13) by 0.02-0.35 m within their own authored cell for engine-side collider
    /// clearance (<see cref="MapValidation.WorldGarrison"/>, MV-655) — both expected below were recomputed
    /// against the shipped config at the time, not hand-picked.
    ///
    /// MV-900 (World 2 V10, Lee's signed-off config) re-authors a3/a13/a16/a18/a19 and the a10-a12 decks,
    /// raising the total to 572 (ticket's own "572 robots, 41 Replicators") and moving a great many
    /// entries' x/z — both expected below are recomputed again against the V10 shipped config, still a
    /// plain sum/hash over real data, not hand-picked.
    ///
    /// MV-942 (Lee, 2026-09-25) converts every a16 turret/sludger (25 + 18 = 43 entries) to bolter — a16's
    /// deck robots misbehaved on TestFlight and Lee's own decision replaces them outright, kind only, so
    /// the coordinate hash is unchanged. That drops the World 2 kinds share from 48.8% (279/572) to 41.3%
    /// (236/572), below the old 45% floor. The floor is widened to 40% — still comfortably clear of the
    /// ~37% reverted-conversion signal this assertion actually guards, per the same reasoning MV-865/875
    /// used each time a legitimate re-author moved this number.
    ///
    /// MV-1050 (a21 finale: 3x area, ~50 robots, hiding cover) replaces a21's whole 7-entry garrison
    /// (3 sludger/4 rusher) with 50 fresh entries across 6 clusters (8 rusher, 8 bruiser, 9 bolter,
    /// 2 turret, 8 sludger, 15 charger) — a genuine content change, not drift, so both numbers below are
    /// recomputed against the real post-ticket config same as every prior re-author above. Total rises
    /// 572 -&gt; 615 (+43); the World 2 kinds share moves 41.3% (236/572) -&gt; 42.0% (258/615), still inside
    /// the existing [40%, 64%] band with no floor/ceiling change needed.
    ///
    /// MV-1140 appends ten new areas (a22-a31, approved by Lee 7 Oct 2026), adding 1,167 - 615 = 552
    /// garrison entries authored by the same design workbook as every other area. Total rises
    /// 615 -&gt; 1,167; the World 2 kinds share moves to 41.56% (485/1,167) and turret share to 6.34%
    /// (74/1,167) — both still comfortably inside the existing [40%, 64%] / 20% bands, so neither
    /// band changes.
    /// </summary>
    public sealed class MV772WorldTwoRosterTests
    {
        // Recomputed against the real config after MV-1140's ten-area append — still a guard against an
        // UNRELATED drift, not an authored constant: derived from the real config, not hand-picked.
        private const uint ExpectedCoordinateHash = 2122943376u; // MV-1635: recomputed after Lee's V14 sheet (was 1470596140u, MV-1593); MV-1593: recomputed after the 207 a21 sheet adds (was 1922657265u, MV-1569; recomputed after Lee's V12 add/remove edits (checked entry-by-entry by MV1569World2V12RobotEditsTests)

        [Test]
        public void WorldTwoRoster_MatchesTheMV772Conversion()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.World2);
            Assert.IsNotNull(cfg, "World 2's own shipped config must load for this test to mean anything");

            var counts = new System.Collections.Generic.Dictionary<string, int>();
            var hashInput = new StringBuilder();
            int total = 0;

            foreach (WorldArea area in cfg.areas)
            {
                if (area.garrison == null) continue;
                foreach (WorldGarrisonEntry entry in area.garrison)
                {
                    total++;
                    counts[entry.kind] = counts.TryGetValue(entry.kind, out int existing) ? existing + 1 : 1;
                    hashInput.Append(entry.x.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                             .Append(entry.z.ToString("F2", CultureInfo.InvariantCulture)).Append(';');
                }
            }

            Assert.AreEqual(1501, total, "World 2's total garrison placement count (post-MV-1635: 1324 + 177 from Lee's V14 sheet)");

            int Count(string kind) => counts.TryGetValue(kind, out int n) ? n : 0;
            int worldTwoKinds = Count("sludger") + Count("charger") + Count("turret") + Count("lurker");
            double share = (double)worldTwoKinds / total;
            // MV-865 re-authored areas 1-14 straight from Lee's sheet, which freely mixes in plenty of
            // World 1-shared kinds on its own authority — dropping the resolved share from 57-64% to
            // 49.3% (203/412). MV-875's edits move it again, to 47.7% (194/407). MV-942 converts a16's
            // 43 turret/sludger entries to bolter, dropping it again to 41.3% (236/572). The floor is
            // widened each time to still comfortably catch the thing this AC actually guards (a reverted
            // conversion, at ~37%), not loosened to the point of catching nothing. MV-1569 (Lee's V12 robot edits,
            // 27 a19 chargers etc. out) lands it at 39.7% (444/1117), so the floor is 39%. MV-1586 converts 20 a22-a31 chargers to brutes (Lee's ask), landing it at
            // 38.1% (426/1117), so the floor is 38% - still above the ~37% a reverted conversion gives.
            Assert.That(share, Is.InRange(0.38, 0.64),
                $"World 2's own kinds (sludger/charger/turret/lurker) must land between 38% and 64% of all " +
                $"placements after the re-authoring, got {share:P1} ({worldTwoKinds}/{total})");

            double turretShare = (double)Count("turret") / total;
            Assert.That(turretShare, Is.LessThanOrEqualTo(0.20),
                $"turret must stay stationary area denial, not a fifth-plus of the whole garrison — got {turretShare:P1}");

            Assert.AreEqual(ExpectedCoordinateHash, Fnv1a32(hashInput.ToString()),
                "an entry's x/z moved that shouldn't have — the conversion must re-author kind only, aside " +
                "from the documented MV-772 grate-fix exceptions already baked into this hash");

            Assert.IsTrue(MapValidation.ValidateWorldConfig(cfg, out string reason), reason);
        }

        private static uint Fnv1a32(string s)
        {
            uint hash = 0x811c9dc5;
            foreach (char c in s)
            {
                hash ^= c;
                hash *= 0x01000193;
            }
            return hash;
        }
    }
}
