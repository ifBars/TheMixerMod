using System.IO;
using UnityEngine;
using MelonLoader;
using MelonLoader.Utils;

namespace TheMixerMod.Utils
{
    public static class Utils
    {
        private static readonly MelonLogger.Instance LoggerInstance = new MelonLogger.Instance("TheMixerMod.Utils");
        
        public static void EnsureFolderExists(string folderPath)
        {
            try
            {
                if (!Directory.Exists(folderPath))
                {
                    Directory.CreateDirectory(folderPath);
                    LoggerInstance.Msg($"Created folder: {folderPath}");
                }
            }
            catch (System.Exception ex)
            {
                LoggerInstance.Error($"Failed to create folder {folderPath}: {ex.Message}");
            }
        }
        
        public static void CreateDefaultResources()
        {
            string userDataPath = MelonEnvironment.UserDataDirectory;
            string themixerPath = Path.Combine(userDataPath, "themixer");
            
            EnsureFolderExists(themixerPath);
            
            // Create default icon if it doesn't exist
            string iconPath = Path.Combine(themixerPath, "mixer_icon.png");
            if (!File.Exists(iconPath))
            {
                try
                {
                    // This creates a simple 64x64 icon as a placeholder
                    // You should replace this with a real icon file
                    Texture2D texture = new Texture2D(64, 64);
                    Color[] colors = new Color[64 * 64];
                    for (int i = 0; i < colors.Length; i++)
                    {
                        // A gray color with a hint of blue
                        colors[i] = new Color(0.3f, 0.3f, 0.5f, 1.0f);
                    }
                    texture.SetPixels(colors);
                    texture.Apply();
                    File.WriteAllBytes(iconPath, texture.EncodeToPNG());
                    
                    LoggerInstance.Msg($"Created default icon at {iconPath}");
                }
                catch (System.Exception ex)
                {
                    LoggerInstance.Error($"Failed to create default icon: {ex.Message}");
                }
            }
        }
    }
} 