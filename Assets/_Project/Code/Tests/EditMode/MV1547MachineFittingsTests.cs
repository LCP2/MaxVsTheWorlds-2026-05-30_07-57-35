using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1547 - ONE test (MV-465 Rule 1), Tier 2 resolved values. Builds the real World 2, City and Reef
    /// and counts the live <see cref="ShedFitting"/>s each robot-making machine (shed / replicator / relay)
    /// actually carries after the build. Past the first 10% of play order every machine must carry >= 1,
    /// of the tier the Spiker -> Laser -> Missile thirds curve gives its area, and a World 2 area with
    /// more than 3 replicators carries exactly 1 per replicator.
    /// </summary>
    public sealed class MV1547MachineFittingsTests
    {
        private GameObject _host;

        [TearDown]
        public void TearDown()
        {
            if (_host != null) Object.DestroyImmediate(_host);
        }

        private static ShedFittingKind ExpectedKind(int index, int areaCount)
        {
            int unarmed = Mathf.RoundToInt(areaCount * 0.1f);
            int rest = areaCount - unarmed;
            if (index <= unarmed) return ShedFittingKind.None;
            if (index <= unarmed + rest / 3) return ShedFittingKind.Spiker;
            if (index <= unarmed + 2 * (rest / 3)) return ShedFittingKind.Laser;
            return ShedFittingKind.Missile;
        }

        [Test]
        public void EveryMachinePastFirstTenPercent_CarriesLiveFittingsOfTheCurveTier()
        {
            var problems = new List<string>();
            string[] worlds = { WorldLibrary.World2, WorldLibrary.City, WorldLibrary.World3 };
            foreach (string world in worlds)
            {
                WorldConfig cfg = WorldLibrary.Load(world);
                Assert.IsNotNull(cfg, world + " must load");
                Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string why), why);
                if (_host != null) Object.DestroyImmediate(_host);
                _host = new GameObject("MV1547 Host " + world);
                MapBuild built = MapRuntime.Build(map, _host.transform);

                int areaCount = 0;
                foreach (WorldArea a in cfg.areas) if (a != null && a.index >= 1) areaCount++;

                foreach (WorldArea a in cfg.areas)
                {
                    if (a == null || a.index < 1) continue;
                    ShedFittingKind want = ExpectedKind(a.index, areaCount);
                    var machineIds = new List<string>();
                    WorldShed[] sheds = a.Sheds();
                    for (int i = 0; i < sheds.Length; i++) machineIds.Add(a.ShedId(i, sheds.Length));
                    WorldReplicator[] reps = a.replicators ?? new WorldReplicator[0];
                    for (int i = 0; i < reps.Length; i++)
                        if (reps[i] != null) machineIds.Add(string.IsNullOrEmpty(reps[i].id) ? $"{a.id}_replicator{i + 1}" : reps[i].id);

                    foreach (string id in machineIds)
                    {
                        Assert.IsTrue(built.Actors.TryGetValue(id, out GameObject body), world + " built no machine " + id);
                        int live = 0, wrongKind = 0;
                        foreach (ShedFitting f in body.GetComponentsInChildren<ShedFitting>())
                        {
                            if (!f.IsAlive) continue;
                            live++;
                            if (f.Kind != want) wrongKind++;
                        }
                        if (want == ShedFittingKind.None) { if (live != 0) problems.Add($"{world} {id}: {live} fittings in an unarmed area"); continue; }
                        if (live < 1) problems.Add($"{world} {id}: no live fitting (want {want})");
                        if (wrongKind > 0) problems.Add($"{world} {id}: {wrongKind} fittings not {want}");
                        if (world == WorldLibrary.World2 && reps.Length > 3 && live != 1)
                            problems.Add($"{world} {id}: area {a.id} has {reps.Length} replicators, want exactly 1 fitting, got {live}");
                    }
                }
            }
            Assert.That(problems, Is.Empty, string.Join("\n", problems));
        }
    }
}
