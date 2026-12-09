using UnityEditor;
using UnityEngine;

namespace PurgeFPS.World
{
    /// <summary>
    /// Import settings for the Purge World's generated textures: PSX look (point filtering,
    /// no compression, small sizes). Only touches Assets/PurgeWorld/Textures.
    /// </summary>
    public class PurgeWorldTextureImporter : AssetPostprocessor
    {
        public const string Folder = "Assets/PurgeWorld/Textures/";

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder))
                return;

            var ti = (TextureImporter)assetImporter;
            string file = System.IO.Path.GetFileNameWithoutExtension(assetPath);

            ti.textureType = TextureImporterType.Default;
            ti.filterMode = FilterMode.Point;
            ti.anisoLevel = 0;
            ti.mipmapEnabled = true;               // nearest-mip keeps distant surfaces from crawling
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.maxTextureSize = 256;
            ti.sRGBTexture = true;

            bool card = file.StartsWith("window_") || file.StartsWith("door_") || file == "corps_banner"
                        || file == "clock_face" || file == "lamp_glow";
            ti.wrapMode = card ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;

            // Cut-out cards: alpha from brightness (black = transparent).
            if (file == "dead_reeds")
            {
                ti.alphaSource = TextureImporterAlphaSource.FromGrayScale;
                ti.alphaIsTransparency = true;
            }
        }
    }
}
