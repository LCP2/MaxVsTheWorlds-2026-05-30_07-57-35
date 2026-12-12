using UnityEditor;
using UnityEngine;

namespace MaxWorlds.Editor
{
    /// <summary>
    /// MV-1608: import settings for Max's Meshy-generated, Mixamo-skeleton model, applied in code so the
    /// player builds headlessly with zero inspector wiring (docs/CODE_DRIVEN_SCENES.md). Acts ONLY on
    /// <see cref="Folder"/>; <see cref="ModelImportPipeline"/>'s Generic house rule is untouched (Max is
    /// the documented Humanoid exception).
    ///
    ///   * Max_rigged.fbx: Humanoid, avatar created from this model, materials via the URP Lit
    ///     material-description path (M4 replaces the shader).
    ///   * Max_clips.fbx: Humanoid, copying the rigged avatar. The clips file imports BEFORE the rigged
    ///     one (alphabetical), so the copy is wired in <see cref="OnPostprocessAllAssets"/> once the
    ///     rigged avatar exists; until then it creates its own humanoid avatar.
    ///
    /// No Animator Controller is created. This ticket drives the bones from code.
    /// </summary>
    internal sealed class MaxModelImportPostprocessor : AssetPostprocessor
    {
        private const string Folder = "Assets/_Project/Resources/Models/Max/";
        private const string RiggedPath = Folder + "Max_rigged.fbx";
        private const string ClipsPath = Folder + "Max_clips.fbx";

        private void OnPreprocessTexture()
        {
            string path = assetPath.Replace('\\', '/');
            if (!path.StartsWith(Folder + "Textures/")) return;
            var t = (TextureImporter)assetImporter;
            t.maxTextureSize = 1024;
            t.mipmapEnabled = true;
            if (path.Contains("_normal")) t.textureType = TextureImporterType.NormalMap;
            else t.sRGBTexture = path.Contains("_baseColor");
        }

        private void OnPreprocessModel()
        {
            string path = assetPath.Replace('\\', '/');
            if (!path.StartsWith(Folder)) return;

            var importer = (ModelImporter)assetImporter;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;

            if (path == ClipsPath)
            {
                var avatar = LoadAvatar(RiggedPath);
                if (avatar != null)
                {
                    importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                    importer.sourceAvatar = avatar;
                }
                else importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            }
            else
            {
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            }
        }

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            bool riggedTouched = false;
            foreach (var a in imported)
                if (a.Replace('\\', '/') == RiggedPath) riggedTouched = true;
            if (!riggedTouched) return;

            var clips = AssetImporter.GetAtPath(ClipsPath) as ModelImporter;
            var avatar = LoadAvatar(RiggedPath);
            if (clips == null || avatar == null) return;
            if (clips.avatarSetup == ModelImporterAvatarSetup.CopyFromOther && clips.sourceAvatar == avatar) return;

            clips.animationType = ModelImporterAnimationType.Human;
            clips.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
            clips.sourceAvatar = avatar;
            clips.SaveAndReimport();
        }

        private static Avatar LoadAvatar(string path)
        {
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                if (o is Avatar a) return a;
            return null;
        }
    }
}
