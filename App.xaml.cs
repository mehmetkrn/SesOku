using System.Linq;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows;
using SesOku.Services;
using SesOku.Views;
using Forms = System.Windows.Forms;

namespace SesOku
{
    public partial class App : Application
    {
        Mutex? _mutex;
        Forms.NotifyIcon? _tray;
        AppSettings _settings = new();
        Reader _reader = null!;
        LocalListener _listener = null!;
        BarWindow _bar = null!;
        readonly Queue<Item> _pending = new();

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            if (e.Args.Contains("--edge-test")) { EdgeTest(); return; }
            _mutex = new Mutex(true, "SesOku_SingleInstance", out bool created);
            if (!created) { Shutdown(); return; }

            _settings = AppSettings.Load();
            VoiceCatalog.Key = _settings.AzureKey;
            _reader = new Reader(_settings);
            _bar = new BarWindow(_settings);

            _reader.Changed += () => Dispatcher.BeginInvoke(RefreshBar);
            _bar.PlayClicked += OnPlay;
            _bar.PrevClicked += () => _reader.Skip(-1);
            _bar.NextClicked += () => _reader.Skip(1);
            _bar.StopClicked += () => { _pending.Clear(); _reader.Stop(); _bar.Dismiss(); RefreshBar(); };
            _bar.JumpTo += i => _reader.Skip(i - _reader.Index);
            _bar.VoiceChanged += () => _reader.InvalidateCache();
            _bar.RateChanged += () => _reader.SetRate(_settings.Rate);
            _bar.LangChanged += () => _reader.InvalidateCache();
            _bar.FilesDropped += LoadFiles;

            BuildTray();

            _listener = new LocalListener();
            _listener.Received += item => Dispatcher.BeginInvoke(() => Enqueue(item));
            try { _listener.Start(); }
            catch (Exception ex)
            {
                _tray!.ShowBalloonTip(5000, "SesOku", "Dinleyici başlatılamadı: " + ex.Message, Forms.ToolTipIcon.Error);
            }
        }

        async void EdgeTest()
        {
            string log = Path.Combine(Path.GetTempPath(), "edge-test.txt");
            try { var a = await new EdgeEngine().SynthAsync("Merhaba, bu bir denemedir.", "tr", "edge:tr-TR-EmelNeural", CancellationToken.None); File.WriteAllText(log, "OK bytes=" + a.Data.Length); }
            catch (Exception ex) { File.WriteAllText(log, ex.ToString()); }
            Shutdown();
        }

        void BuildTray()
        {
            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.FillEllipse(new SolidBrush(Color.FromArgb(32, 38, 51)), 1, 1, 30, 30);
                using var pen = new Pen(Color.White, 3) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
                g.DrawLine(pen, 9, 12, 9, 20); g.DrawLine(pen, 15, 8, 15, 24); g.DrawLine(pen, 21, 11, 21, 21);
            }
            var icon = Icon.FromHandle(bmp.GetHicon());

            var menu = new Forms.ContextMenuStrip();
            var dinlet = new Forms.ToolStripMenuItem("Dinlet");
            dinlet.Click += (_, _) => StartPending();
            var drop = new Forms.ToolStripMenuItem("Paneli aç (dosya bırak, ses seç)");
            drop.Click += (_, _) => ShowDrop();
            var lang = new Forms.ToolStripMenuItem("Dil: Türkçe");
            lang.Click += (_, _) =>
            {
                _settings.Lang = _settings.Lang == "tr" ? "en" : "tr"; _settings.Save();
                _bar.LoadVoices(); _reader.InvalidateCache();
                lang.Text = "Dil: " + (_settings.Lang == "tr" ? "Türkçe" : "English");
                RefreshBar();
            };
            var azure = new Forms.ToolStripMenuItem("Azure anahtarını panodan al");
            azure.Click += (_, _) =>
            {
                var k = (Forms.Clipboard.GetText() ?? "").Trim();
                if (k.Length < 20 || k.Contains(' ')) { _tray!.ShowBalloonTip(4000, "SesOku", "Önce Azure anahtarını kopyala (Ctrl+C), sonra buna tıkla.", Forms.ToolTipIcon.Warning); return; }
                _settings.AzureKey = k; _settings.Save(); VoiceCatalog.Key = k; _bar.LoadVoices();
                _tray!.ShowBalloonTip(4000, "SesOku", "Azure anahtarı kaydedildi. Panelden Azure sesini seç.", Forms.ToolTipIcon.Info);
            };
            var exit = new Forms.ToolStripMenuItem("Çıkış");
            exit.Click += (_, _) => Quit();
            lang.Text = "Dil: " + (_settings.Lang == "tr" ? "Türkçe" : "English");
            menu.Items.AddRange(new Forms.ToolStripItem[] { dinlet, drop, new Forms.ToolStripSeparator(), lang, azure, new Forms.ToolStripSeparator(), exit });

            _tray = new Forms.NotifyIcon { Icon = icon, Text = "SesOku", Visible = true, ContextMenuStrip = menu };
            _tray.MouseClick += (_, ev) => { if (ev.Button == Forms.MouseButtons.Left) ShowDrop(); };
            _tray.DoubleClick += (_, _) => { if (_pending.Count > 0 && !_reader.IsReading) StartPending(); else ShowDrop(); };
            _tray.BalloonTipClicked += (_, _) => StartPending();
        }

        void Enqueue(Item item)
        {
            _pending.Enqueue(item);
            RefreshBar();
            _tray?.ShowBalloonTip(4000, "SesOku", $"\"{item.Title}\" hazır. Dinletmek için tıkla.", Forms.ToolTipIcon.Info);
        }

        void StartPending()
        {
            if (_reader.IsReading || _pending.Count == 0) return;
            _reader.Start(_pending.Dequeue());
        }

        void OnPlay()
        {
            if (_reader.IsReading) _reader.TogglePause();
            else StartPending();
        }

        void ShowDrop() => _bar.ShowExpanded();

        void LoadFiles(string[] files)
        {
            foreach (var f in files)
            {
                try
                {
                    var text = DocumentReader.Read(f);
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        _tray?.ShowBalloonTip(4000, "SesOku", Path.GetFileName(f) + ": metin bulunamadı (taranmış resim olabilir).", Forms.ToolTipIcon.Warning);
                        continue;
                    }
                    Enqueue(new Item(Path.GetFileName(f), text));
                }
                catch (Exception ex)
                {
                    _tray?.ShowBalloonTip(4000, "SesOku", Path.GetFileName(f) + ": " + ex.Message, Forms.ToolTipIcon.Error);
                }
            }
        }

        void RefreshBar()
        {
            string title, sub; double progress = 0;
            if (_reader.IsReading)
            {
                title = _reader.Current?.Title ?? "";
                sub = $"Cümle {_reader.Index + 1}/{_reader.Total}";
                if (_reader.Note.Length > 0) sub += "  ·  " + _reader.Note;
                progress = _reader.Total > 0 ? (double)_reader.Index / _reader.Total : 0;
            }
            else if (_pending.Count > 0)
            {
                title = _pending.Peek().Title;
                sub = _pending.Count > 1 ? $"Dinlemeye hazır ({_pending.Count} metin)" : "Dinlemeye hazır";
            }
            else { title = "SesOku"; sub = _reader.Note.Length > 0 ? _reader.Note : "Metin bekleniyor · dosya için ▾ oku aç"; }
            _bar.Render(_reader.IsReading, _reader.IsPaused, title, sub, progress, _pending.Count > 0, _reader.Sentences, _reader.Index);
        }

        void Quit()
        {
            _reader.Stop();
            _listener.Stop();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { _mutex?.ReleaseMutex(); } catch { }
            base.OnExit(e);
        }
    }
}
