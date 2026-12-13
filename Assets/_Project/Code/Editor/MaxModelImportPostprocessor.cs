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
    ///   * Max_rigged.fbx: Generic (MV-1621), root Hips, materials via the URP Lit material-description path.
    ///   * Max_locomotion.fbx (MV-1620/1621): Generic, own avatar (bone paths start at Hips); the
    ///     locomotion takes loop (set here from the file's own takes, so a re-exported file needs no .meta edit).
    ///
    /// No Animator Controller is created. This ticket drives the bones from code.
    /// </summary>
    internal sealed class MaxModelImportPostprocessor : AssetPostprocessor
    {
        private const string Folder = "Assets/_Project/Resources/Models/Max/";

        private static readonly string[] LoopedTakes =
        {
            "Running", "Walking", "Combat_Stance", "Run_and_Shoot", "Walk_Backward_While_Shooting",
            "Walk_Forward_While_Shooting", "Walk_Left_with_Gun", "Walk_Right_with_Gun",
        };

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
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;

            // MV-1621: both files are GENERIC, rooted at Hips. The Humanoid retarget (MV-1608/1620) twisted the
            // legs and feet outward; the clips were authored on Max's own skeleton, so they play as-is, by
            // transform path. Loop Time and Y/orientation baking are set per take below.
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.motionNodeName = "mixamorig:Hips";

            if (!path.EndsWith("Max_locomotion.fbx")) { importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel; return; }

            // Own Generic avatar. Copying Max_rigged's fails (its Hips sit under SmartRigArmature, this file's do
            // not: the clip paths start at mixamorig:Hips), so the runtime graphs animate a copy of THIS file's
            // skeleton and write it onto the live bones by name (MaxModelRig.MapBones).
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;

            var clips = importer.defaultClipAnimations;
            foreach (var c in clips)
            {
                c.loopTime = System.Array.IndexOf(LoopedTakes, c.name) >= 0;
                c.mirror = false;
                c.keepOriginalPositionY = true;
                c.keepOriginalPositionXZ = false;
                c.keepOriginalOrientation = false;
            }
            importer.clipAnimations = clips;
        }
    }
}
