using System;
using System.IO;
using System.Text.Json;

namespace SesOku
{
    public class AppSettings
    {
        public string Lang { get; set; } = "tr";          // tr | en
        public string Engine { get; set; } = "edge";      // edge | windows
        public string VoiceTr { get; set; } = "edge:tr-TR-EmelNeural";   // edge:<ad> | win:<ad> | sapi:<ad>
        public string VoiceEn { get; set; } = "edge:en-US-AriaNeural";
        public string VoiceFor(string lang) => lang == "tr" ? VoiceTr : VoiceEn;
        public void SetVoice(string lang, string id) { if (lang == "tr") VoiceTr = id; else VoiceEn = id; }
        public string AzureKey { get; set; } = "";
        public string AzureRegion { get; set; } = "westeurope";
        public double Rate { get; set; } = 1.0;
        public double? BarLeft { get; set; }
        public double? BarTop { get; set; }

        static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SesOku");
        static string FilePath => Path.Combine(Dir, "ayar.json");

        public static AppSettings Load()
        {
            try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings(); }
            catch { }
            return new AppSettings();
        }

        public void Save()
        {
            try { Directory.CreateDirectory(Dir); File.WriteAllText(FilePath, JsonSerializer.Serialize(this)); }
            catch { }
        }
    }
}
