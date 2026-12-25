using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace SesOku.Services
{
    public record Item(string Title, string Text);

    /// <summary>Metni cümlelere böler, her cümleyi sentezleyip sırayla çalar. Boştayken hiçbir iş yapmaz.</summary>
    public class Reader
    {
        readonly ITtsEngine _edge = new EdgeEngine();
        readonly ITtsEngine _windows = new WindowsEngine();
        readonly ITtsEngine _piper = new PiperEngine();
        readonly ITtsEngine _azure;
        readonly AppSettings _settings;
        MediaPlayer? _player;

        List<string> _sentences = new();
        int _index;
        int _generation;                       // atlama/durdurma sayacı
        CancellationTokenSource _cts = new();
        readonly Dictionary<int, Task<Audio>> _cache = new();
        TaskCompletionSource<bool>? _ended;
        bool _paused;

        public event Action? Changed;
        public Item? Current { get; private set; }
        public bool IsReading { get; private set; }
        public bool IsPaused => _paused;
        public int Index => _index;
        public int Total => _sentences.Count;
        public string Note { get; private set; } = "";

        public Reader(AppSettings settings) { _settings = settings; _azure = new AzureEngine(settings); }

        public static List<string> Split(string text)
        {
            var parts = Regex.Split(text.Replace("\r", ""), @"(?<=[\.\!\?…])\s+|\n+")
                             .Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            var result = new List<string>();
            foreach (var p in parts)
            {
                var s = p;
                while (s.Length > 300)
                {
                    int cut = s.LastIndexOfAny(new[] { ',', ';', ':', ' ' }, 300);
                    if (cut < 100) cut = 300;
                    result.Add(s[..cut].Trim());
                    s = s[cut..].Trim(' ', ',', ';', ':');
                }
                if (s.Length > 0) result.Add(s);
            }
            // çok kısa cümleleri (ör. "1.", "a)") bir sonrakiyle birleştir
            var merged = new List<string>();
            string carry = "";
            foreach (var s in result)
            {
                var t = (carry + " " + s).Trim();
                if (t.Length < 12) { carry = t; continue; }
                merged.Add(t); carry = "";
            }
            if (carry.Length > 0) merged.Add(carry);
            return merged;
        }

        public void Start(Item item)
        {
            Stop();
            Current = item;
            _sentences = Split(item.Text);
            _index = 0;
            if (_sentences.Count == 0) { Current = null; Note = "Okunacak metin yok"; Changed?.Invoke(); return; }
            IsReading = true; _paused = false; Note = "";
            _cts = new CancellationTokenSource();
            _ = Loop(_cts.Token);
            Changed?.Invoke();
        }

        public void Stop()
        {
            _generation++;
            _cts.Cancel();
            _ended?.TrySetCanceled();
            try { _player?.Pause(); _player?.Dispose(); } catch { }
            _player = null;
            _cache.Clear();
            IsReading = false; _paused = false;
            Current = null; _sentences = new(); _index = 0;
            Changed?.Invoke();
        }

        public void TogglePause()
        {
            if (!IsReading || _player == null) return;
            _paused = !_paused;
            try { if (_paused) _player.Pause(); else _player.Play(); } catch { }
            Changed?.Invoke();
        }

        public void Skip(int delta)
        {
            if (!IsReading) return;
            int target = Math.Clamp(_index + delta, 0, _sentences.Count - 1);
            _index = target;
            _generation++;
            _paused = false;
            try { _player?.Pause(); } catch { }
            _ended?.TrySetResult(true);   // mevcut cümleyi bitir; döngü yeni indeksten devam eder
            Changed?.Invoke();
        }

        public void SetRate(double rate)
        {
            _settings.Rate = rate;
            try { if (_player != null) _player.PlaybackSession.PlaybackRate = rate; } catch { }
        }

        public IReadOnlyList<string> Sentences => _sentences;

        public void InvalidateCache() => _cache.Clear();

        Task<Audio> Prepare(int i)
        {
            if (_cache.TryGetValue(i, out var t)) return t;
            string text = _sentences[i];
            string lang = _settings.Lang;
            t = SynthWithFallback(text, lang, _settings.VoiceFor(lang));
            _cache[i] = t;
            return t;
        }

        async Task<Audio> SynthWithFallback(string text, string lang, string voice)
        {
            if (voice.StartsWith("piper:"))
            {
                try { return await _piper.SynthAsync(text, lang, voice, CancellationToken.None); }
                catch (Exception ex) { Note = "Piper çalışmadı, Windows sesine geçildi (" + ex.Message + ")"; Changed?.Invoke(); }
                voice = "";
            }
            else if (voice.StartsWith("azure:"))
            {
                try { return await _azure.SynthAsync(text, lang, voice, CancellationToken.None); }
                catch (Exception ex) { Note = "Azure çalışmadı, Windows sesine geçildi (" + ex.Message + ")"; Changed?.Invoke(); }
                voice = "";
            }
            else if (voice.StartsWith("edge:"))
            {
                if (System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable())
                {
                    try { return await _edge.SynthAsync(text, lang, voice, CancellationToken.None); }
                    catch (Exception ex)
                    {
                        Note = "Edge sesi kullanılamadı, Windows sesine geçildi (" + ex.Message + ")";
                        Changed?.Invoke();
                    }
                }
                else { Note = "İnternet yok, Windows sesi kullanılıyor"; Changed?.Invoke(); }
                voice = "";
            }
            return await _windows.SynthAsync(text, lang, voice, CancellationToken.None);
        }

        async Task Loop(CancellationToken ct)
        {
            try
            {
                while (_index < _sentences.Count && !ct.IsCancellationRequested)
                {
                    int i = _index;
                    int gen = _generation;
                    Audio audio;
                    try { audio = await Prepare(i); }
                    catch (Exception ex)
                    {
                        Note = "Seslendirme hatası: " + ex.Message;
                        _index++;
                        Changed?.Invoke();
                        continue;
                    }
                    if (ct.IsCancellationRequested) return;
                    if (gen != _generation) { continue; }          // bu arada atlandı

                    // sıradaki cümleyi önceden hazırla
                    if (i + 1 < _sentences.Count) _ = Prepare(i + 1);
                    foreach (var k in _cache.Keys.Where(k => k < i - 1).ToList()) _cache.Remove(k);

                    _ended = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var ended = _ended;
                    var ras = new InMemoryRandomAccessStream();
                    using (var w = new DataWriter(ras.GetOutputStreamAt(0)))
                    {
                        w.WriteBytes(audio.Data);
                        await w.StoreAsync();
                        w.DetachStream();
                    }
                    _player?.Dispose();
                    var player = new MediaPlayer { AutoPlay = false };
                    _player = player;
                    player.MediaEnded += (_, _) => ended.TrySetResult(true);
                    player.MediaFailed += (_, _) => ended.TrySetResult(true);
                    player.Source = MediaSource.CreateFromStream(ras, audio.Mime);
                    player.PlaybackSession.PlaybackRate = _settings.Rate;
                    if (!_paused) player.Play();
                    Changed?.Invoke();

                    try { await ended.Task; }
                    catch (TaskCanceledException) { return; }

                    if (gen == _generation) _index++;
                }
            }
            catch (Exception ex) { Note = "Hata: " + ex.Message; }
            finally
            {
                if (!ct.IsCancellationRequested)
                {
                    IsReading = false; _paused = false; Current = null;
                    try { _player?.Dispose(); } catch { }
                    _player = null; _cache.Clear();
                    Changed?.Invoke();
                }
            }
        }
    }
}
