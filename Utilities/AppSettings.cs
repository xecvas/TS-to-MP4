using System;
using System.IO;
using System.Web.Script.Serialization;

namespace TS_to_MP4
{
    public class AppSettings
    {
        public string Theme { get; set; } = "Light";
        public string PrimaryColor { get; set; } = "#0D6EFD";

        private static readonly string AppDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TS to MP4");
        private static readonly string SettingsFilePath = Path.Combine(AppDataFolder, "settings.json");

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(SettingsFilePath))
                {
                    return new JavaScriptSerializer().Deserialize<AppSettings>(File.ReadAllText(SettingsFilePath)) ?? new AppSettings();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Settings Load Error: {ex.Message}");
            }
            return new AppSettings();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(AppDataFolder);
                File.WriteAllText(SettingsFilePath, new JavaScriptSerializer().Serialize(this));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Settings Save Error: {ex.Message}");
            }
        }
    }
}