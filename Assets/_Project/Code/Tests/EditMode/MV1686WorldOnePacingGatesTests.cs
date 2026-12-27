using System.IO;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1686 (the one new test): World 1's shipped pacing. Pylon guns are one Spiker from area 12, Laser from 18, Missile from 25
    /// (none before 12); sheds may chase only from area 20. Reads the SHIPPED world1_config.json: the dial-driven rule answers at the
    /// boundary areas, every authored shed's mobile flag respects the gate, and every authored pylon carries the guns the rule gives its area.
    /// Fail-first: on the base commit WorldPacingRules does not exist, so this does not compile.
    /// </summary>
    public sealed class MV1686WorldOnePacingGatesTests
    {
        [Test]
        public void ShippedWorldOne_PylonGunsAndMobileShedsFollowTheAreaGates()
        {
            string path = Path.Combine(Application.dataPath, "_Project", "Resources", "Worlds", "world1_config.json");
            WorldConfig cfg = JsonUtility.FromJson<WorldConfig>(File.ReadAllText(path));
            WorldDials d = cfg.dials;

            CollectionAssert.AreEqual(new string[0], WorldPacingRules.PylonGunsFor(d, 11));
            foreach (int n in new[] { 12, 17 }) CollectionAssert.AreEqual(new[] { "spiker" }, WorldPacingRules.PylonGunsFor(d, n), "area " + n);
            foreach (int n in new[] { 18, 24 }) CollectionAssert.AreEqual(new[] { "laser" }, WorldPacingRules.PylonGunsFor(d, n), "area " + n);
            foreach (int n in new[] { 25, 30 }) CollectionAssert.AreEqual(new[] { "missile" }, WorldPacingRules.PylonGunsFor(d, n), "area " + n);
            Assert.IsFalse(WorldPacingRules.ShedMayBeMobile(d, 19));
            Assert.IsTrue(WorldPacingRules.ShedMayBeMobile(d, 20));

            int sheds = 0, pylons = 0;
            foreach (WorldArea a in cfg.areas)
            {
                int n = WorldPacingRules.AreaNumber(a.id);
                foreach (WorldShed s in a.Sheds())
                {
                    sheds++;
                    if (s.mobile) Assert.GreaterOrEqual(n, 20, $"{s.id} in {a.id} is mobile before area 20");
                }
                foreach (WorldPylon p in a.pylons ?? new WorldPylon[0])
                {
                    pylons++;
                    CollectionAssert.AreEqual(WorldPacingRules.PylonGunsFor(d, n), p.guns ?? new string[0], $"{p.id} in {a.id}");
                }
            }
            Assert.Greater(sheds, 0);
            Assert.Greater(pylons, 0);
        }
    }
}
