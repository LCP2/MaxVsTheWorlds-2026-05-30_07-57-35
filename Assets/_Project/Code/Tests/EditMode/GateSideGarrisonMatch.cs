using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Enemies;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1658: test support. Gate-side placement deals an area's robots to its authored positions by tier,
    /// so "the robot at authored position P is kind K" no longer holds for a movable robot. What still holds, and
    /// what this asserts: every authored (kind, squad, post) has a robot; every authored POST robot stands on its
    /// own authored position; and the authored movable positions are each occupied by some movable robot.</summary>
    internal static class GateSideGarrisonMatch
    {
        public static void Assert_(string label, IList<string> expected, IList<RobotEnemy> spawned, FieldInfo hasPostField,
                                   System.Func<string, float> parse)
        {
            var unmatched = spawned.ToList();

            // Post robots keep their authored position.
            foreach (string e in expected)
            {
                string[] t = e.Split(' ');
                if (t[3] != "P") continue;
                var at = new Vector2(parse(t[1]), parse(t[2]));
                RobotEnemy hit = unmatched.FirstOrDefault(r =>
                    r.Kind.ToString().ToLowerInvariant() == t[0]
                    && Vector2.Distance(new Vector2(r.transform.position.x, r.transform.position.z), at) <= 0.1f
                    && r.SquadId == (t[4] == "~" ? null : t[4])
                    && (bool)hasPostField.GetValue(r));
                Assert.IsNotNull(hit, label + " no spawned post robot matches " + e);
                unmatched.Remove(hit);
            }

            // Movable robots: kind + squad match, position handled below.
            foreach (string e in expected)
            {
                string[] t = e.Split(' ');
                if (t[3] == "P") continue;
                RobotEnemy hit = unmatched.FirstOrDefault(r =>
                    r.Kind.ToString().ToLowerInvariant() == t[0]
                    && r.SquadId == (t[4] == "~" ? null : t[4])
                    && !(bool)hasPostField.GetValue(r));
                Assert.IsNotNull(hit, label + " no spawned robot matches kind/squad of " + e);
                unmatched.Remove(hit);
            }
            Assert.IsEmpty(unmatched, label + " spawned robots with no authored entry");

            // The authored movable positions are all occupied (one robot each), none invented.
            var freePositions = spawned.Where(r => !(bool)hasPostField.GetValue(r)).ToList();
            foreach (string e in expected)
            {
                string[] t = e.Split(' ');
                if (t[3] == "P") continue;
                var at = new Vector2(parse(t[1]), parse(t[2]));
                RobotEnemy hit = freePositions.FirstOrDefault(r =>
                    Vector2.Distance(new Vector2(r.transform.position.x, r.transform.position.z), at) <= 0.1f);
                Assert.IsNotNull(hit, label + " authored position unoccupied: " + e);
                freePositions.Remove(hit);
            }
        }
    }
}
