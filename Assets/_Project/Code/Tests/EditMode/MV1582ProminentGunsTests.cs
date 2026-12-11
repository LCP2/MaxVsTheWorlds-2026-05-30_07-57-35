using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Core;
using MaxWorlds.Rendering;
using MaxWorlds.Factories;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1582 (Lee, World 2 staging): the guns on replicators are "very, very hard to see". Tier 2 - reads the
    /// BUILT renderers' resolved bounds and the housing material's resolved colour/emission under the World 2
    /// (Stormdrain) palette. Must fail on the base commit: dome ~0.45 m, barrel ~0.1-0.17 m thick, housing
    /// #D4161C-tinted albedo with a near-white _BaseColor.
    /// </summary>
    public sealed class MV1582ProminentGunsTests
    {
        [TestCase(ShedFittingKind.Spiker, "SpikerBarrel")]
        [TestCase(ShedFittingKind.Laser, "LaserBarrel")]
        [TestCase(ShedFittingKind.Missile, "MissilePodL")]
        public void Gun_ReadsProminently_OnWorld2(ShedFittingKind kind, string barrelName)
        {
            BiomePalette previous = MaterialLibrary.Palette;
            var go = new GameObject("MV1582 fitting");
            try
            {
                MaterialLibrary.Palette = BiomePalette.Stormdrain;
                go.transform.localScale = Vector3.one * 0.5f; // MapRuntime's FittingSize host scale
                go.AddComponent<ShedFitting>().Bind(null, kind);

                Renderer dome = null, barrel = null;
                foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
                {
                    if (r.name == "TurretDome") dome = r;
                    else if (r.name == barrelName) barrel = r;
                }
                Assert.IsNotNull(dome, "no TurretDome renderer");
                Assert.IsNotNull(barrel, "no " + barrelName + " renderer");

                Assert.That(dome.bounds.size.x, Is.GreaterThanOrEqualTo(0.43f), $"{kind} dome width (m)");
                Assert.That(barrel.bounds.size.x, Is.GreaterThanOrEqualTo(0.24f), $"{kind} barrel thickness (m)");

                Material m = dome.sharedMaterial;
                Color c = m.GetColor("_BaseColor");
                Assert.That(c.r, Is.GreaterThanOrEqualTo(0.75f), $"{kind} housing red");
                Assert.That(c.g, Is.LessThanOrEqualTo(0.3f), $"{kind} housing green");
                Assert.That(c.b, Is.LessThanOrEqualTo(0.3f), $"{kind} housing blue");
                Assert.That(m.GetColor("_EmissionColor").maxColorComponent, Is.GreaterThan(0f), $"{kind} housing emission");
            }
            finally
            {
                Object.DestroyImmediate(go);
                MaterialLibrary.Palette = previous;
            }
        }
    }
}
