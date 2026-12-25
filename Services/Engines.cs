using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;

namespace SesOku.Services
{
    public record Audio(byte[] Data, string Mime);

    public interface ITtsEngine
    {
        string Name { get; }
        Task<Audio> SynthAsync(string text, string lang, string voice, CancellationToken ct);
    }

    /// <summary>Çevrimdışı: WinRT sesi (ör. Tolga tr-TR), yoksa SAPI (ör. Zira en-US).</summary>
    public class WindowsEngine : ITtsEngine
    {
        public string Name => "Windows";

        public async Task<Audio> SynthAsync(string text, string lang, string voice, CancellationToken ct)
        {
            using var synth = new SpeechSynthesizer();
            string pick = voice.Contains(':') ? voice[(voice.IndexOf(':') + 1)..] : "";
            var wanted = voice.StartsWith("sapi:") ? null :
                SpeechSynthesizer.AllVoices.FirstOrDefault(v => pick.Length > 0 && v.DisplayName == pick) ??
                SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Language.StartsWith(lang, StringComparison.OrdinalIgnoreCase));
            if (wanted != null)
            {
                synth.Voice = wanted;
                using var stream = await synth.SynthesizeTextToStreamAsync(text);
                var buf = new byte[stream.Size];
                using var reader = new DataReader(stream.GetInputStreamAt(0));
                await reader.LoadAsync((uint)stream.Size);
                reader.ReadBytes(buf);
                return new Audio(buf, "audio/wav");
            }
            return await Task.Run(() =>
            {
                using var sp = new System.Speech.Synthesis.SpeechSynthesizer();
                if (!sp.GetInstalledVoices().Any(v => v.VoiceInfo.Culture.TwoLetterISOLanguageName == lang))
                    throw new InvalidOperationException("No Windows voice for " + lang);
                bool chosen = false;
                if (voice.StartsWith("sapi:")) { try { sp.SelectVoice(pick); chosen = true; } catch { } }
                if (!chosen) sp.SelectVoiceByHints(System.Speech.Synthesis.VoiceGender.NotSet, System.Speech.Synthesis.VoiceAge.NotSet, 0, new CultureInfo(lang == "tr" ? "tr-TR" : "en-US"));
                using var ms = new MemoryStream();
                sp.SetOutputToWaveStream(ms);
                sp.Speak(text);
                return new Audio(ms.ToArray(), "audio/wav");
            }, ct);
        }
    }

    /// <summary>Çevrimiçi: Edge okuyucu sesleri (resmi olmayan WebSocket). Hata olursa çağıran Windows'a düşer.</summary>
    public class EdgeEngine : ITtsEngine
    {
        public string Name => "Edge";
        const string Token = "6A5AA1D4EAFF4E9FB37E23D68491D6F4";
        const string Version = "1-143.0.3650.75";

        static string Gec()
        {
            long ticks = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 11644473600L;
            ticks -= ticks % 300;
            ticks *= 10_000_000L;
            var hash = SHA256.HashData(Encoding.ASCII.GetBytes(ticks.ToString(CultureInfo.InvariantCulture) + Token));
            return Convert.ToHexString(hash);
        }

        static string VoiceName(string lang, string voice)
        {
            if (voice.StartsWith("edge:")) return voice[5..];
            return lang == "tr" ? "tr-TR-EmelNeural" : "en-US-AriaNeural";
        }

        public async Task<Audio> SynthAsync(string text, string lang, string voice, CancellationToken ct)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(20));
            using var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("Pragma", "no-cache");
            ws.Options.SetRequestHeader("Cache-Control", "no-cache");
            ws.Options.SetRequestHeader("Cookie", "muid=" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) + ";");
            ws.Options.SetRequestHeader("Origin", "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold");
            ws.Options.SetRequestHeader("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36 Edg/143.0.0.0");
            var url = $"wss://speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1?TrustedClientToken={Token}&Sec-MS-GEC={Gec()}&Sec-MS-GEC-Version={Version}&ConnectionId={Guid.NewGuid():N}";
            await ws.ConnectAsync(new Uri(url), cts.Token);

            string ts = DateTime.UtcNow.ToString("ddd MMM dd yyyy HH:mm:ss 'GMT+0000 (Coordinated Universal Time)'", CultureInfo.InvariantCulture);
            string cfg = $"X-Timestamp:{ts}\r\nContent-Type:application/json; charset=utf-8\r\nPath:speech.config\r\n\r\n" +
                "{\"context\":{\"synthesis\":{\"audio\":{\"metadataoptions\":{\"sentenceBoundaryEnabled\":\"false\",\"wordBoundaryEnabled\":\"false\"},\"outputFormat\":\"audio-24khz-48kbitrate-mono-mp3\"}}}}\r\n";
            await Send(ws, cfg, cts.Token);

            string escaped = System.Security.SecurityElement.Escape(text) ?? "";
            string ssml = $"<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='{VoiceCatalog.EdgeLang(VoiceName(lang, voice))}'><voice name='{VoiceName(lang, voice)}'><prosody pitch='+0Hz' rate='+0%' volume='+0%'>{escaped}</prosody></voice></speak>";
            string req = $"X-RequestId:{Guid.NewGuid():N}\r\nContent-Type:application/ssml+xml\r\nX-Timestamp:{ts}Z\r\nPath:ssml\r\n\r\n{ssml}";
            await Send(ws, req, cts.Token);

            using var audio = new MemoryStream();
            var buf = new byte[16384];
            while (true)
            {
                using var msg = new MemoryStream();
                WebSocketReceiveResult r;
                do
                {
                    r = await ws.ReceiveAsync(buf, cts.Token);
                    if (r.MessageType == WebSocketMessageType.Close) throw new IOException("Edge closed the connection");
                    msg.Write(buf, 0, r.Count);
                } while (!r.EndOfMessage);

                var bytes = msg.ToArray();
                if (r.MessageType == WebSocketMessageType.Text)
                {
                    if (Encoding.UTF8.GetString(bytes).Contains("Path:turn.end")) break;
                }
                else if (bytes.Length > 2)
                {
                    int hl = (bytes[0] << 8) | bytes[1];
                    if (2 + hl <= bytes.Length)
                    {
                        var header = Encoding.UTF8.GetString(bytes, 2, hl);
                        if (header.Contains("Path:audio"))
                            audio.Write(bytes, 2 + hl, bytes.Length - 2 - hl);
                    }
                }
            }
            try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
            if (audio.Length == 0) throw new IOException("Edge returned no audio");
            return new Audio(audio.ToArray(), "audio/mpeg");
        }

        static Task Send(ClientWebSocket ws, string s, CancellationToken ct) =>
            ws.SendAsync(Encoding.UTF8.GetBytes(s), WebSocketMessageType.Text, true, ct);
    }
}
