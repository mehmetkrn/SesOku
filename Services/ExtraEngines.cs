using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SesOku.Services
{
    /// <summary>Çevrimdışı sinir ağı sesi (Piper). piper\ klasörü exe'nin yanında durur.</summary>
    public class PiperEngine : ITtsEngine
    {
        public string Name => "Piper";
        public static string Dir => Path.Combine(AppContext.BaseDirectory, "piper", "piper");
        public static string ModelFor(string lang) => lang == "tr" ? "tr_TR-dfki-medium" : "en_US-amy-medium";
        public static bool Available(string lang) =>
            File.Exists(Path.Combine(Dir, "piper.exe")) && File.Exists(Path.Combine(Dir, ModelFor(lang) + ".onnx"));

        public async Task<Audio> SynthAsync(string text, string lang, string voice, CancellationToken ct)
        {
            if (!Available(lang)) throw new FileNotFoundException("Piper kurulu değil");
            string wav = Path.Combine(Path.GetTempPath(), "sesoku-" + Guid.NewGuid().ToString("N") + ".wav");
            var psi = new ProcessStartInfo(Path.Combine(Dir, "piper.exe"), $"-m \"{ModelFor(lang)}.onnx\" -f \"{wav}\"")
            {
                WorkingDirectory = Dir, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false)
            };
            try
            {
                using var p = Process.Start(psi) ?? throw new InvalidOperationException("Piper başlatılamadı");
                _ = p.StandardError.ReadToEndAsync();
                await p.StandardInput.WriteAsync(text.Replace("\n", " "));
                p.StandardInput.Close();
                await p.WaitForExitAsync(ct);
                if (!File.Exists(wav)) throw new IOException("Piper ses üretmedi");
                return new Audio(await File.ReadAllBytesAsync(wav, ct), "audio/wav");
            }
            finally { try { File.Delete(wav); } catch { } }
        }
    }

    /// <summary>Resmi Azure Speech (REST). Anahtar ve bölge ayarlardan gelir.</summary>
    public class AzureEngine : ITtsEngine
    {
        public string Name => "Azure";
        static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
        readonly AppSettings _s;
        public AzureEngine(AppSettings s) { _s = s; }

        public async Task<Audio> SynthAsync(string text, string lang, string voice, CancellationToken ct)
        {
            string name = voice.StartsWith("azure:") ? voice[6..] : (lang == "tr" ? "tr-TR-EmelNeural" : "en-US-AriaNeural");
            string ssml = $"<speak version='1.0' xml:lang='{VoiceCatalog.EdgeLang(name)}'><voice name='{name}'>{System.Security.SecurityElement.Escape(text)}</voice></speak>";
            using var req = new HttpRequestMessage(HttpMethod.Post, $"https://{_s.AzureRegion}.tts.speech.microsoft.com/cognitiveservices/v1");
            req.Headers.Add("Ocp-Apim-Subscription-Key", _s.AzureKey);
            req.Headers.Add("X-Microsoft-OutputFormat", "audio-24khz-48kbitrate-mono-mp3");
            req.Headers.Add("User-Agent", "SesOku");
            req.Content = new StringContent(ssml, Encoding.UTF8, "application/ssml+xml");
            using var res = await Http.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode) throw new IOException("Azure " + (int)res.StatusCode);
            return new Audio(await res.Content.ReadAsByteArrayAsync(ct), "audio/mpeg");
        }
    }
}
