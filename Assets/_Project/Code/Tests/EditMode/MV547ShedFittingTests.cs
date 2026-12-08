using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Factories;
using MaxWorlds.Rendering;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// Shed roadmap stage 2 (MV-547): sheds gain corner weapon fittings by progression — spikers, then
    /// lasers, then missiles, each independently destroyable, on a FIXED authored curve. This one test
    /// (per CC_AUTONOMY's one-new-test rule) pins the whole vertical slice against the ticket's own
    /// table: a fixture area authoring a fitting tier spawns the authored count of the authored kind on
    /// the shed, each with that kind's own range/cadence resolved off <see cref="ShedFitting.StatsFor"/>
    /// (not re-asserting an authored constant — these are read off the BUILT instance, same idiom
    /// <c>MV541MultiShedTests</c> uses for shed body size); one fitting can be destroyed while the shed
    /// and its siblings survive; and destroying the shed takes any survivors with it.
    /// </summary>
    public sealed class MV547ShedFittingTests
    {
        /// <summary>A minimal three-area world (entry stub / one-shed area / boss), same shape as
        /// <c>MV541MultiShedTests.TwoShedWorld</c>, with the area's shed authoring one fitting tier.</summary>
        private static WorldConfig FittingWorld(string fittingKind, int fittingCount) => new WorldConfig
        {
            world = "Test World",
            areas = new[]
            {
                new WorldArea
                {
                    id = "stub", role = "entry",
                    origin = new WorldAreaOrigin { x = -2f, z = -6f },
                    size = new WorldAreaSize { w = 4f, d = 6f },
                },
                new WorldArea
                {
                    id = "a1", role = "shed", hasShed = true,
                    origin = new WorldAreaOrigin { x = -15f, z = 0f },
                    size = new WorldAreaSize { w = 30f, d = 30f },
                    shedFittings = fittingKind,
                    shedFittingCount = fittingCount,
                    sheds = new[] { new WorldShed { x = 0f, z = 15f } },
                },
                new WorldArea
                {
                    id = "boss", role = "boss+exit",
                    origin = new WorldAreaOrigin { x = -15f, z = 30f },
                    size = new WorldAreaSize { w = 30f, d = 20f },
                },
            },
            gates = new[]
            {
                new WorldGate
                {
                    id = "g0", width = 3f, opensWith = "start",
                    from = new WorldGateEndpoint { area = "stub", wall = "N", pos = 0.5f },
                    to = new WorldGateEndpoint { area = "a1", wall = "S", pos = 0.5f },
                },
                new WorldGate
                {
                    id = "bg", width = 3f, opensWith = "all-sheds-destroyed",
                    from = new WorldGateEndpoint { area = "a1", wall = "N", pos = 0.5f },
                    to = new WorldGateEndpoint { area = "boss", wall = "S", pos = 0.5f },
                },
            },
        };

        [TestCase("spiker", ShedFittingKind.Spiker, 8f, 1.2f, 120f)]
        [TestCase("laser", ShedFittingKind.Laser, 12f, 3f, 180f)]
        [TestCase("missile", ShedFittingKind.Missile, 14f, 4f, 240f)]
        public void ShedFittings_SpawnAuthoredCountAndType_ResolveTheTable_AndDieIndependentlyOrWithTheShed(
            string fittingKind, ShedFittingKind expectedKind, float expectedRange, float expectedCadence, float expectedHp)
        {
            Assert.IsTrue(WorldMapLoader.TryLoad(FittingWorld(fittingKind, 3), out MapData map, out string reason), reason);

            var root = new GameObject("ShedFitting Probe Root");
            try
            {
                // Awake isn't reliably invoked for AddComponent outside Play mode (same note
                // MV456ShedFaucetTests/MV683HutchAreaLeashTests carry) — MapRuntime.BuildFactory adds
                // MowerHutch exactly as it would in a live level, but this EditMode test has to drive its
                // Awake by hand for _health to actually exist before TakeDamage is exercised. Also silences
                // BuildCore's edit-mode DestroyImmediate console noise, same precedent as those tests.
                LogAssert.ignoreFailingMessages = true;

                MapBuild built = MapRuntime.Build(map, root.transform);
                Assert.IsTrue(built.Actors.TryGetValue("a1_shed", out GameObject shedGo), "the shed actor did not build");

                var hutch = shedGo.GetComponent<MowerHutch>();
                Assert.IsNotNull(hutch, "the shed carries no MowerHutch");
                typeof(MowerHutch).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(hutch, null);

                // AC: spawns the authored count of the authored type on the shed's corners.
                ShedFitting[] fittings = shedGo.GetComponentsInChildren<ShedFitting>();
                Assert.AreEqual(3, fittings.Length, "the authored fitting count did not spawn");

                foreach (ShedFitting f in fittings)
                {
                    Assert.AreEqual(expectedKind, f.Kind, "spawned the wrong fitting kind");
                    Assert.AreEqual(expectedRange, f.Range, 1e-3f, "range did not resolve to the authored table");
                    Assert.AreEqual(expectedCadence, f.Cadence, 1e-3f, "cadence did not resolve to the authored table");
                }

                // AC: one fitting can be destroyed while the shed and remaining fittings survive.
                ShedFitting hit = fittings[0];
                hit.TakeDamage(new DamageInfo(expectedHp, hit.transform.position, Vector3.forward, Team.Player));
                Assert.IsFalse(hit.IsAlive, "the fitting should be dead after taking its full authored HP");
                Assert.IsTrue(hutch.IsAlive, "destroying one fitting must not damage the shed");
                for (int i = 1; i < fittings.Length; i++)
                    Assert.IsTrue(fittings[i].IsAlive, "an undamaged sibling fitting died along with the destroyed one");

                // AC: destroying the shed removes the survivors.
                // MV-1548: combat damage can no longer kill a shed while fittings live (guns first), so the
                // shed is removed via the checkpoint-destroy path to keep testing "survivors die with it".
                hutch.ApplyCheckpointDestroyed();
                Assert.IsFalse(hutch.IsAlive, "the shed should be dead once destroyed");
                for (int i = 1; i < fittings.Length; i++) fittings[i].Tick(0f); // one poll tick to notice
                for (int i = 1; i < fittings.Length; i++)
                    Assert.IsFalse(fittings[i].IsAlive, "a surviving fitting outlived the shed it was mounted on");
            }
            finally
            {
                Object.DestroyImmediate(root);
                LogAssert.ignoreFailingMessages = false;
            }
        }

        // ---------------------------------------------------------------- MV-911: world-independent colour

        /// <summary>MV-911 AC1/AC2. Lee (live build), World 1: a general lighting darkening he's happy
        /// with elsewhere left the Spiker shed fitting "heavily blackened" and its spikes unreadable.
        /// <see cref="ShedFitting"/> never got the MV-857/MV-861 treatment: its corner-turret cube wears
        /// a plain <see cref="MaterialLibrary.Tinted"/> metal material with no emission, so it is fully
        /// dependent on scene lighting for how bright it reads — the exact defect those two tickets
        /// already fixed for Max and the Launcher missile. Resolved-value (Tier 2): reads the actual
        /// <c>_EmissionColor</c> Unity resolves on a BUILT fitting's own material, not an authored
        /// constant, and holds both worlds in one test rather than splitting into two (Rule 1). One
        /// TestCase per kind covers AC2 (Laser/Missile share the same build path and defect) without a
        /// second test method.</summary>
        [TestCase(ShedFittingKind.Spiker)]
        [TestCase(ShedFittingKind.Laser)]
        [TestCase(ShedFittingKind.Missile)]
        public void MV911_FittingEmissionCompensatesInWorld2_UnchangedInWorld1(ShedFittingKind kind)
        {
            BiomePalette previousPalette = MaterialLibrary.Palette;
            try
            {
                MaterialLibrary.Palette = BiomePalette.Backyard;
                Color world1Emission = FittingEmissionOfFreshFitting(kind);
                Assert.That(world1Emission.maxColorComponent, Is.EqualTo(0f),
                    "World 1's fitting must resolve the same (zero) emission it has today — its look " +
                    "there is already correct, so this must not regress it.");

                MaterialLibrary.Palette = BiomePalette.Stormdrain;
                Color world2Emission = FittingEmissionOfFreshFitting(kind);
                Assert.That(world2Emission.maxColorComponent, Is.GreaterThan(0f),
                    "World 2's dim Stormdrain look must add compensation emission to the fitting, or it " +
                    "stays dependent on the world's own lighting — the exact bug being fixed.");

                Color.RGBToHSV(ShedFitting.FittingColorForTests, out float bodyHue, out _, out _);
                Color.RGBToHSV(world2Emission, out float emissionHue, out _, out _);
                float hueDiffDegrees = Mathf.Abs(Mathf.DeltaAngle(bodyHue * 360f, emissionHue * 360f));
                Assert.That(hueDiffDegrees, Is.LessThan(10f),
                    $"the fitting's World 2 emission hue ({emissionHue * 360f:F1}deg) drifted more than " +
                    $"10deg from its own World 1 base colour ({bodyHue * 360f:F1}deg) — it must read as " +
                    "MORE of the same colour, not a different one.");
            }
            finally
            {
                MaterialLibrary.Palette = previousPalette;
            }
        }

        /// <summary>MV-1058: no fitting kind wears its own MeshRenderer any more — <see cref="ShedFitting.Bind"/>
        /// builds every kind a <see cref="MaxWorlds.VFX.ShedTurretRig"/> of CHILD parts instead (the whole
        /// point of AC2's "no primitive" assertion in <c>MV1058ShedTurretTests</c>), so the fixture matches
        /// <c>MapRuntime.BuildShedFittings</c>'s real construction (a bare GameObject, not <c>CreatePrimitive</c>).
        /// Reads the DOME renderer by name specifically, not just the first renderer found — the base ring
        /// and (for Spiker/Laser) the barrel housing are deliberately dark, non-emissive metal, so a
        /// name-blind "first renderer" read would pick up the wrong part and the hue check below would be
        /// comparing a near-black base to red, not red to red.</summary>
        private static Color FittingEmissionOfFreshFitting(ShedFittingKind kind)
        {
            var go = new GameObject();
            try
            {
                var fitting = go.AddComponent<ShedFitting>();
                fitting.Bind(null, kind);
                foreach (var r in go.GetComponentsInChildren<MeshRenderer>())
                    if (r.name == "TurretDome") return r.sharedMaterial.GetColor("_EmissionColor");
                Assert.Fail("the fitting built no TurretDome renderer to read emission from");
                return default;
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
