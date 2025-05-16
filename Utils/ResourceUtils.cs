using System.IO;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;

namespace TheMixerMod.Utils
{
    public static class ResourceUtils
    {
        private static readonly string ResourceDir = Path.Combine("Mods", "TheMixerMod");

        public static void CreateDefaultResources()
        {
            // Make sure the resource directories exist
            EnsureDirectoriesExist();
        }

        private static void EnsureDirectoriesExist()
        {
            // Create resource directories if they don't exist
            string resourcePath = Path.Combine(MelonEnvironment.GameRootDirectory, ResourceDir);
            if (!Directory.Exists(resourcePath))
            {
                Directory.CreateDirectory(resourcePath);
                Core.Instance.LoggerInstance.Msg($"Created resource directory: {resourcePath}");
            }
        }

        public static Sprite LoadSprite(string fileName)
        {
            string fullPath = Path.Combine(MelonEnvironment.GameRootDirectory, ResourceDir, fileName);
            if (!File.Exists(fullPath))
            {
                Core.Instance.LoggerInstance.Error($"Sprite file not found: {fullPath}");
                return null;
            }

            try
            {
                byte[] data = File.ReadAllBytes(fullPath);
                Texture2D tex = new Texture2D(2, 2);
                if (tex.LoadImage(data))
                {
                    return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
                }
            }
            catch (System.Exception ex)
            {
                Core.Instance.LoggerInstance.Error($"Failed to load sprite: {ex.Message}");
            }

            return null;
        }
    }
}