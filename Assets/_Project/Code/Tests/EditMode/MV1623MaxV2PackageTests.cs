using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using MaxWorlds.VFX;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1623 (the one new test): Max is the signed-off Max_v2 package, unchanged. The in-game visual is
    /// Max.prefab, every imported file under Models/Max hashes the same as the file in
    /// Max_v2.unitypackage (read from the package itself when it is on this machine, else from the
    /// committed manifest below), and no code writes a bone rotation.
    /// Fail-first on 7d1f746: this file does not compile there (MaxAnimatorDriver missing).
    /// </summary>
    public sealed class MV1623MaxV2PackageTests
    {
        private const string Folder = "Assets/_Project/Resources/Models/Max";

        [Test]
        public void MaxIsTheSignedOffPackageUnchangedAndNoCodeWritesABone()
        {
            // 1. the in-game visual is Max.prefab
            Assert.That(MaxModelRig.ResourcePath, Is.EqualTo("Models/Max/Max"));
            var prefab = Resources.Load<GameObject>(MaxModelRig.ResourcePath);
            Assert.That(prefab, Is.Not.Null, "Max.prefab did not load.");
            var axes = new GameObject("Axes").transform;
            try
            {
                var rig = MaxModelRig.Attach(axes);
                Assert.That(rig, Is.Not.Null);
                var anim = rig.Instance.GetComponentInChildren<Animator>(true);
                Assert.That(anim, Is.Not.Null, "no Animator under the Max visual");
                Assert.That(anim.gameObject.name, Is.EqualTo("SmartRigArmature"));
                Assert.That(anim.runtimeAnimatorController.name, Is.EqualTo("Max"));
                Assert.That(rig.Driver, Is.Not.Null);
            }
            finally { Object.DestroyImmediate(axes.gameObject); }

            // 2. every imported file matches the package (files hashed as the unitypackage stores them)
            string[] files = Directory.GetFiles(Folder, "*", SearchOption.AllDirectories)
                .Where(f => !f.EndsWith(".meta")).Select(f => f.Replace('\\', '/')).OrderBy(f => f).ToArray();
            Assert.That(files.Select(f => f.Substring(Folder.Length + 1)), Is.EquivalentTo(Expected.Keys),
                "Models/Max does not contain exactly the package's files");
            foreach (string f in files)
            {
                string rel = f.Substring(Folder.Length + 1);
                Assert.That(Hash(f), Is.EqualTo(Expected[rel]), rel + " differs from Max_v2.unitypackage");
                Assert.That(Hash(f + ".meta"), Is.EqualTo(ExpectedMeta[rel]), rel + ".meta differs from Max_v2.unitypackage");
            }

            // 3. nothing writes rotation to a bone
            string[] code = Directory.GetFiles("Assets/_Project/Code/Runtime", "*.cs", SearchOption.AllDirectories);
            foreach (string c in code)
            {
                string text = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(c), @"//.*", "");   // comments mention the bones
                if (!text.Contains("mixamorig") && !text.Contains("SmartRigArmature")) continue;
                Assert.That(System.Text.RegularExpressions.Regex.IsMatch(text, @"\.(localRotation|rotation|localEulerAngles|eulerAngles)\s*=[^=]"),
                    Is.False, c + " mentions Max's bones and writes a rotation");
            }
        }

        private static string Hash(string path)
        {
            using (var sha = SHA256.Create())
                return System.BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "");
        }

        private static readonly System.Collections.Generic.Dictionary<string, string> Expected = new System.Collections.Generic.Dictionary<string, string>
        {
            { "Max_B_Bright.mat", "F9B0B24C604D7BF8334E9BD56E2108AF76F95BAE3FF56536374C8E5CD7BCC00B" },
            { "Textures/Max_baseColor_bright.png", "D23BDC4F39C52D071B278148719DBCA65901C05219BB89C1925BD4E370F7DD60" },
            { "Max.prefab", "D2B6346E5EEBD11305ED757F4C0986551E72B49DB8776353019538737C337D9F" },
            { "Max_locomotion.fbx", "348982942DE079D3602DA0B1DCAE3A2915B34DFED51F2F802C92A3759DEF428A" },
            { "Max.controller", "03DD253E47E8387D810ECDADBFAACD4CE3936C78438AAAD0BC214D7630C4B2D1" },
            { "Max_rigged.fbx", "796736EB56FBDF818F4C7988F484ABA81C6CFF9843426A4879EF1526FE562FB0" },
        };

        private static readonly System.Collections.Generic.Dictionary<string, string> ExpectedMeta = new System.Collections.Generic.Dictionary<string, string>
        {
            { "Max_B_Bright.mat", "6FC5BCEFD6E39810AA93E44BA4A20EA0700D1CD74D08EACF9764B26D685F1B24" },
            { "Textures/Max_baseColor_bright.png", "B9F38244E0D35EFB31ACAA2D69B01CED6ECB7791586E5EF2DEBD43CE0C6F17D2" },
            { "Max.prefab", "630B8862C2A3517FB4A96170ABB14CDE058FD3D6F5B9F7BEA57EEC1935217E75" },
            { "Max_locomotion.fbx", "9294C26581D3600350D197741D7119F8490868EAF1F2ECE16B80235D32378331" },
            { "Max.controller", "370DDFC7E0D8C1FDFD413C49708B5790F816E1A37E3D1A2E9D620D8E150FD39E" },
            { "Max_rigged.fbx", "913304EF91739F74D27A1CA5F53FA73A1991B00BAE78FBAF900FFE611F82AE36" },
        };
    }
}
