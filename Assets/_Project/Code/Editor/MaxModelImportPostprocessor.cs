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
    ///   * Max_locomotion.fbx (MV-1620, replaces Max_clips.fbx): Humanoid, avatar created from this model
    ///     (MV-1610: copying the rigged avatar fails). Its .meta carries the clip list: the locomotion takes
    ///     loop, and Walk_Right_with_Gun is Walk_Left_with_Gun with the Humanoid mirror flag on.
    ///
    /// No Animator Controller is created. This ticket drives the bones from code.
    /// </summary>
    internal sealed class MaxModelImportPostprocessor : AssetPostprocessor
    {
        private const string Folder = "Assets/_Project/Resources/Models/Max/";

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

            // MV-1610: both files make their OWN humanoid avatar. Copying the rigged avatar into the clips file
            // fails ("Copied Avatar Rig Configuration mis-match": the clips file has no SmartRigArmature parent
            // over mixamorig:Hips), and a failed import yields no AnimationClips at all. Humanoid clips retarget
            // onto Max_rigged's avatar at play time, so the two avatars need not be the same asset.
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        }
    }
}
