using UnityEditor;
using UnityEngine;

namespace OpenCity.Editor
{
    /// <summary>
    /// Applies the import settings that <c>tools/art-manifest.json</c> describes, at import time, for everything under
    /// <c>Assets/Resources/OpenCity</c>. The repository commits the raw downloads and no <c>.meta</c> files, so without this
    /// a batch build would import a normal map as an sRGB colour texture and an FBX with its own materials — the art would
    /// build, and look wrong. This runs on every import, including CI's first import of a fresh clone.
    ///
    /// Nothing here touches assets outside the art folder, so the rest of the project keeps its own settings.
    /// </summary>
    public sealed class ArtImportSettings : AssetPostprocessor
    {
        const string ArtRoot = "Assets/Resources/OpenCity/";

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(ArtRoot, System.StringComparison.Ordinal)) return;

            var importer = (TextureImporter)assetImporter;
            bool isNormal = assetPath.EndsWith("_normal.jpg", System.StringComparison.Ordinal);
            bool isData = isNormal || assetPath.EndsWith("_roughness.jpg", System.StringComparison.Ordinal);

            importer.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = !isData;
            importer.maxTextureSize = 1024;
            importer.mipmapEnabled = true;
            importer.anisoLevel = 1;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.isReadable = false;
            importer.textureCompression = TextureImporterCompression.Compressed;

            // The colour atlas is a 512 palette: 1k would only waste 3 MB per kit and blur the swatches.
            if (assetPath.Contains("colormap"))
            {
                importer.maxTextureSize = 512;
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
            }
        }

        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(ArtRoot, System.StringComparison.Ordinal)) return;

            var importer = (ModelImporter)assetImporter;

            // Kenney ships whole buildings, not parts: no material, no collider, no read/write, one scale.
            importer.globalScale = 1f;
            importer.useFileScale = true;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.importCameras = false;
            importer.importLights = false;
            importer.isReadable = false;
            importer.optimizeMeshPolygons = true;
            importer.optimizeMeshVertices = true;
            importer.meshCompression = ModelImporterMeshCompression.Medium;

            if (!assetPath.Contains("/Characters/")) return;

            // The character pack ships skinned models plus motion-only takes; both need the generic rig and its clips.
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.importAnimation = true;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.animationCompression = ModelImporterAnimationCompression.Optimal;
        }
    }
}
