using System;
using System.IO;
using System.Text.Json;

namespace Windows.Storage.Service
{
    // Ye class bas data hold karti hai — kaun sa key/model connected hai
    public class AppSettingsData
    {
        public string GroqApiKey { get; set; } = "";
        public string GroqModel { get; set; } = "";
        public bool GroqConnected { get; set; } = false;

        public string DeepgramApiKey { get; set; } = "";
        public string DeepgramModel { get; set; } = "";
        public bool DeepgramConnected { get; set; } = false;
    }

    public static class AppSettings
    {
        // AppData\Roaming\PrivateOverlay\settings.json me save hoga
        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "PrivateOverlay",
            "settings.json");

        public static AppSettingsData Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    string json = File.ReadAllText(FilePath);
                    var data = JsonSerializer.Deserialize<AppSettingsData>(json);
                    if (data != null) return data;
                }
            }
            catch { }

            return new AppSettingsData();
        }

        public static void Save(AppSettingsData data)
        {
            try
            {
                string? folder = Path.GetDirectoryName(FilePath);
                if (folder != null) Directory.CreateDirectory(folder);

                string json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(FilePath, json);
            }
            catch { }
        }
    }
}