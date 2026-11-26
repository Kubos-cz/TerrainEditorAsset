using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Applies pixel-art import settings to any texture whose file name starts with "Voxel",
    /// and imports textures starting with "Icon_" as crisp pixel-art sprites.
    /// Without these, Unity blurs (bilinear filter), compresses and mip-maps the tiny atlas,
    /// which smears pixels and bleeds neighbouring tiles into each other.
    /// </summary>
    public class PixelTextureImporter : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            string fileName = System.IO.Path.GetFileName(assetPath);

            // Pixel-art UI icons (e.g. the toolbar's Icon_Excavator.png): crisp, uncompressed sprites.
            if (fileName.StartsWith("Icon_"))
            {
                var icon = (TextureImporter)assetImporter;
                icon.textureType = TextureImporterType.Sprite;
                icon.spriteImportMode = SpriteImportMode.Single;
                icon.filterMode = FilterMode.Point;
                icon.mipmapEnabled = false;
                icon.wrapMode = TextureWrapMode.Clamp;
                icon.textureCompression = TextureImporterCompression.Uncompressed;
                icon.npotScale = TextureImporterNPOTScale.None;
                icon.alphaIsTransparency = true;
                return;
            }

            // Any texture whose file name starts with "Voxel", wherever it lives in the project.
            if (!fileName.StartsWith("Voxel"))
                return;

            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Default;
            importer.filterMode = FilterMode.Point;                         // hard pixel edges
            importer.mipmapEnabled = false;                                  // mips would mix tiles together
            importer.wrapMode = TextureWrapMode.Clamp;                       // no wrap-around at atlas edges
            importer.textureCompression = TextureImporterCompression.Uncompressed; // keep exact colours
            importer.npotScale = TextureImporterNPOTScale.None;              // atlas is 32x16, don't rescale
            importer.sRGBTexture = true;
            importer.alphaIsTransparency = false;
        }
    }
}
