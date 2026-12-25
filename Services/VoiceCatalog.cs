using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Media.SpeechSynthesis;

namespace SesOku.Services
{
    public record VoiceItem(string Id, string Label);

    /// <summary>Seçilebilir sesler: Edge (online) ve bu bilgisayardaki Windows sesleri.</summary>
    public static class VoiceCatalog
    {
        static readonly Dictionary<string, (string Id, string Label)[]> Edge = new()
        {
            ["tr"] = new[] { ("tr-TR-EmelNeural", "Emel (kadın)"), ("tr-TR-AhmetNeural", "Ahmet (erkek)") },
            ["en"] = new[]
            {
                ("en-US-AriaNeural", "Aria (US, kadın)"), ("en-US-JennyNeural", "Jenny (US, kadın)"),
                ("en-US-GuyNeural", "Guy (US, erkek)"), ("en-GB-SoniaNeural", "Sonia (UK, kadın)"),
                ("en-GB-RyanNeural", "Ryan (UK, erkek)")
            }
        };

        public static string Key = "";
        public static string EdgeLang(string voiceName) => voiceName.Substring(0, 5);

        public static List<VoiceItem> For(string lang)
        {
            var list = new List<VoiceItem>();
            if (PiperEngine.Available(lang))
                list.Add(new VoiceItem("piper:" + PiperEngine.ModelFor(lang), "Piper · " + (lang == "tr" ? "Dfki (erkek, doğal)" : "Amy (kadın, doğal)") + " — internetsiz"));
            if (!string.IsNullOrEmpty(Key))
                foreach (var (id, label) in Edge[lang])
                    list.Add(new VoiceItem("azure:" + id, "Azure · " + label + " — resmi"));
            foreach (var (id, label) in Edge[lang])
                list.Add(new VoiceItem("edge:" + id, "Edge · " + label + " — internet"));
            try
            {
                foreach (var v in SpeechSynthesizer.AllVoices.Where(v => v.Language.StartsWith(lang, StringComparison.OrdinalIgnoreCase)))
                    list.Add(new VoiceItem("win:" + v.DisplayName, "Windows · " + v.DisplayName.Replace("Microsoft ", "")));
            }
            catch { }
            try
            {
                using var sp = new System.Speech.Synthesis.SpeechSynthesizer();
                foreach (var v in sp.GetInstalledVoices().Where(v => v.Enabled && v.VoiceInfo.Culture.TwoLetterISOLanguageName == lang))
                    if (!list.Any(i => i.Label.Contains(v.VoiceInfo.Name.Replace("Microsoft ", "").Split(' ')[0])))
                        list.Add(new VoiceItem("sapi:" + v.VoiceInfo.Name, "Windows · " + v.VoiceInfo.Name.Replace("Microsoft ", "")));
            }
            catch { }
            return list;
        }
    }
}
