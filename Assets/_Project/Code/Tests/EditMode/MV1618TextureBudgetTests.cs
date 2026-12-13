using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1618 (the one new test): everything under Resources/Models is packed into the WebGL .data and
    /// downloaded before boot, so the weapon and Max textures must be shrunk and compressed. Weapons are
    /// ~25 px on screen, so 512 is the cap; Max is ~65 px tall, so 1024. Asserts the importer's resolved
    /// settings for the WebGL target (the one that ships the download).
    ///
    /// Fail-first on 346c74f: every texture is maxTextureSize 2048.
    /// </summary>
    public sealed class MV1618TextureBudgetTests
    {
        private const string WeaponsFolder = "Assets/_Project/Resources/Models/Weapons";
        private const string MaxFolder = "Assets/_Project/Resources/Models/Max";

        [Test]
        public void WeaponAndMaxTexturesAreSmallAndCompressed()
        {
            var bad = new List<string>();
            int count = 0;
            count += Check(WeaponsFolder, 512, bad);
            count += Check(MaxFolder, 1024, bad);
            Assert.That(count, Is.GreaterThan(0), "no textures found under the weapon/Max folders");
            Assert.That(bad, Is.Empty, "textures over budget or uncompressed:\n" + string.Join("\n", bad));
        }

        private static int Check(string folder, int cap, List<string> bad)
        {
            int n = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { folder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp == null) continue;
                n++;
                var web = imp.GetPlatformTextureSettings("WebGL");
                int size = web.overridden ? web.maxTextureSize : imp.maxTextureSize;
                bool compressed = imp.textureCompression != TextureImporterCompression.Uncompressed
                                  && (!web.overridden || web.format < 0 || web.textureCompression != TextureImporterCompression.Uncompressed);
                if (size > cap) bad.Add(path + " maxTextureSize " + size + " > " + cap);
                else if (imp.maxTextureSize > cap) bad.Add(path + " default maxTextureSize " + imp.maxTextureSize + " > " + cap);
                if (!compressed) bad.Add(path + " is uncompressed");
            }
            return n;
        }
    }
}
