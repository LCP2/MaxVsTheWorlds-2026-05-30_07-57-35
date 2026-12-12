using NUnit.Framework;
using UnityEngine;
using MaxWorlds.VFX;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1611 (the one new test). Tier 2: the material's resolved shader and pass index, and the hair sway
    /// offset the (mirrored) vertex maths resolves for a hair-tip vertex vs a face vertex.
    /// Fail-first on a3241a9: this file does not compile there (MaxToon missing).
    /// </summary>
    public sealed class MV1611MaxToonTests
    {
        [Test]
        public void MaxUsesTheToonShaderWithAnOutlinePassAndOnlyHairSways()
        {
            var axes = new GameObject("MV1611-axes").transform;
            try
            {
                MaxModelRig rig = MaxModelRig.Attach(axes);
                Assert.That(rig, Is.Not.Null);
                Material m = rig.Skin.sharedMaterial;
                Assert.That(m.shader.name, Is.EqualTo(MaxToon.ShaderName), "Max is not on the toon shader.");
                Assert.That(m.shader.isSupported, Is.True);
                // pass inspection (Material.passCount/GetPassName) is empty under -batchmode -nographics for every
                // shader here, so read the outline pass off the shader source like MV976WorldOutlineTests does
                string src = System.IO.File.ReadAllText(UnityEditor.AssetDatabase.GetAssetPath(m.shader));
                int at = src.IndexOf("Name \"Outline\"", System.StringComparison.Ordinal);
                Assert.That(at, Is.GreaterThanOrEqualTo(0), "no Outline pass.");
                string pass = src.Substring(at, src.IndexOf("ENDHLSL", at, System.StringComparison.Ordinal) - at);
                Assert.That(pass, Does.Contain("\"LightMode\" = \"SRPDefaultUnlit\""));
                Assert.That(pass, Does.Contain("Cull Front"));
                Assert.That(m.HasProperty("_OutlineWidth"), Is.True);
                Assert.That(rig.Skin.sharedMaterials.Length, Is.EqualTo(1), "more than body+outline draw calls.");

                // hair tip (black albedo, top of the band) vs a face vertex (skin albedo, same height band)
                float tip = MaxToon.HairWeight(2.0f, 1.8f, 2.0f, 0.03f);
                float face = MaxToon.HairWeight(1.9f, 1.8f, 2.0f, 0.55f);
                Vector3 wind = new Vector3(1f, 0f, 0f), trail = new Vector3(0f, 0f, -1f);
                float tipMove = MaxToon.HairOffset(tip, 0.4f, wind, trail, 1f).magnitude;
                float faceMove = MaxToon.HairOffset(face, 0.4f, wind, trail, 1f).magnitude;
                Assert.That(tipMove, Is.GreaterThan(0f));
                Assert.That(faceMove, Is.EqualTo(0f));
            }
            finally
            {
                Object.DestroyImmediate(axes.gameObject);
            }
        }
    }
}
