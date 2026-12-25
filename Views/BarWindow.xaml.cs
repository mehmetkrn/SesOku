using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SesOku.Services;
using Forms = System.Windows.Forms;

namespace SesOku.Views
{
    public partial class BarWindow : Window
    {
        const double BarHeight = 60, OpenHeight = 340;

        readonly AppSettings _settings;
        static readonly double[] Rates = { 0.75, 1.0, 1.25, 1.5, 1.75, 2.0 };

        public event Action? PlayClicked, PrevClicked, NextClicked, StopClicked, RateChanged, LangChanged, VoiceChanged;
        public event Action<int>? JumpTo;
        public event Action<string[]>? FilesDropped;

        bool _dragging;
        double _grabOffsetPx;
        bool _updating;
        IReadOnlyList<string>? _shown;

        public bool Expanded { get; private set; }
        public bool ForceVisible { get; private set; }

        public BarWindow(AppSettings settings)
        {
            InitializeComponent();
            _settings = settings;
            MouseLeftButtonDown += Bar_MouseDown;
            MouseLeftButtonUp += Bar_MouseUp;
            MouseMove += Bar_MouseMove;
            Drop += (_, e) => RaiseDrop(e);
            UpdateLabels();
            LoadVoices();
            PlaceInitial();
        }

        void RaiseDrop(DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                FilesDropped?.Invoke((string[])e.Data.GetData(DataFormats.FileDrop)!);
        }

        void UpdateLabels()
        {
            RateBtn.Content = _settings.Rate.ToString("0.##") + "x";
            LangBtn.Content = _settings.Lang.ToUpperInvariant();
        }

        public void LoadVoices()
        {
            _updating = true;
            var items = VoiceCatalog.For(_settings.Lang);
            VoiceBox.ItemsSource = items;
            VoiceBox.SelectedItem = items.FirstOrDefault(i => i.Id == _settings.VoiceFor(_settings.Lang)) ?? items.FirstOrDefault();
            _updating = false;
        }

        void PlaceInitial()
        {
            var screens = Forms.Screen.AllScreens;
            if (_settings.BarLeft is double l && _settings.BarTop is double t)
            {
                var pt = new System.Drawing.Point((int)l + 50, (int)t + 5);
                if (screens.Any(s => s.Bounds.Contains(pt))) { Left = l; Top = t; return; }
            }
            var p = Forms.Screen.PrimaryScreen ?? screens[0];
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            Left = p.Bounds.Left / scale + (p.Bounds.Width / scale - Width) / 2;
            Top = p.Bounds.Top / scale;
        }

        // ---- panel ----
        void SetExpanded(bool on)
        {
            Expanded = on;
            Panel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            Height = on ? OpenHeight : BarHeight;
            ChevBtn.Content = on ? "" : "";
        }

        void Chev_Click(object s, RoutedEventArgs e) => SetExpanded(!Expanded);

        public void ShowExpanded()
        {
            ForceVisible = true;
            SetExpanded(true);
            if (!IsVisible) Show();
        }

        public void Dismiss()
        {
            ForceVisible = false;
            SetExpanded(false);
        }

        public void Render(bool reading, bool paused, string title, string sub, double progress, bool hasPending,
                           IReadOnlyList<string> sentences, int index)
        {
            if (reading || hasPending) ForceVisible = true;   // bir kez açılınca ✕ ile kapatılana kadar kalır
            if (!reading && !hasPending && !ForceVisible) { Hide(); return; }
            PlayBtn.Content = reading && !paused ? "" : "";
            PrevBtn.IsEnabled = NextBtn.IsEnabled = reading;
            PrevBtn.Opacity = NextBtn.Opacity = reading ? 1 : 0.35;
            TitleText.Text = title; SubText.Text = sub;
            ProgressFill.Width = Math.Max(0, Math.Min(1, progress)) * (Width - 2);
            UpdateLabels();
            UpdateText(reading ? sentences : Array.Empty<string>(), index);
            if (!IsVisible) Show();
        }

        void UpdateText(IReadOnlyList<string> sentences, int index)
        {
            _updating = true;
            if (!ReferenceEquals(_shown, sentences))
            {
                _shown = sentences;
                TextList.ItemsSource = sentences;
            }
            if (index >= 0 && index < sentences.Count && TextList.SelectedIndex != index)
            {
                TextList.SelectedIndex = index;
                if (Expanded) TextList.ScrollIntoView(sentences[index]);
            }
            _updating = false;
        }

        void Text_Changed(object s, SelectionChangedEventArgs e)
        {
            if (_updating || TextList.SelectedIndex < 0) return;
            JumpTo?.Invoke(TextList.SelectedIndex);
        }

        void Voice_Changed(object s, SelectionChangedEventArgs e)
        {
            if (_updating || VoiceBox.SelectedItem is not VoiceItem v) return;
            _settings.SetVoice(_settings.Lang, v.Id);
            _settings.Save();
            VoiceChanged?.Invoke();
        }

        void Zone_Click(object s, MouseButtonEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Okunacak dosya", Filter = "Belgeler (*.pdf;*.docx;*.txt)|*.pdf;*.docx;*.txt|Tüm dosyalar|*.*" };
            if (dlg.ShowDialog() == true) FilesDropped?.Invoke(dlg.FileNames);
        }

        void Zone_DragEnter(object s, DragEventArgs e) => DropZone.Background = new SolidColorBrush(Color.FromArgb(0x40, 0x50, 0x8C, 0xFF));
        void Zone_DragLeave(object s, DragEventArgs e) => DropZone.Background = new SolidColorBrush(Color.FromArgb(0x14, 255, 255, 255));
        void Zone_Drop(object s, DragEventArgs e)
        {
            Zone_DragLeave(s, e);
            RaiseDrop(e);
            e.Handled = true;
        }

        // ---- sürükleme (yalnızca sağa-sola; üstte yapışık kalır) ----
        void Bar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.GetPosition(this).Y > BarHeight) return;
            if (e.OriginalSource is DependencyObject d && IsInsideButton(d)) return;
            _dragging = true;
            var cur = Forms.Cursor.Position;
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            _grabOffsetPx = cur.X - Left * scale;
            CaptureMouse();
        }

        static bool IsInsideButton(DependencyObject d)
        {
            while (d != null)
            {
                if (d is System.Windows.Controls.Primitives.ButtonBase) return true;
                d = VisualTreeHelper.GetParent(d);
            }
            return false;
        }

        void Bar_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (!_dragging) return;
            var cur = Forms.Cursor.Position;
            var screen = Forms.Screen.FromPoint(cur);
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            double leftPx = cur.X - _grabOffsetPx;
            double minPx = screen.Bounds.Left;
            double maxPx = screen.Bounds.Right - Width * scale;
            leftPx = Math.Max(minPx, Math.Min(maxPx, leftPx));
            Left = leftPx / scale;
            Top = screen.Bounds.Top / scale;
        }

        void Bar_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();
            _settings.BarLeft = Left; _settings.BarTop = Top;
            _settings.Save();
        }

        void Play_Click(object s, RoutedEventArgs e) => PlayClicked?.Invoke();
        void Prev_Click(object s, RoutedEventArgs e) => PrevClicked?.Invoke();
        void Next_Click(object s, RoutedEventArgs e) => NextClicked?.Invoke();
        void Stop_Click(object s, RoutedEventArgs e) => StopClicked?.Invoke();

        void Rate_Click(object s, RoutedEventArgs e)
        {
            int i = Array.FindIndex(Rates, r => Math.Abs(r - _settings.Rate) < 0.01);
            _settings.Rate = Rates[(i + 1) % Rates.Length];
            _settings.Save();
            UpdateLabels();
            RateChanged?.Invoke();
        }

        void Lang_Click(object s, RoutedEventArgs e)
        {
            _settings.Lang = _settings.Lang == "tr" ? "en" : "tr";
            _settings.Save();
            UpdateLabels();
            LoadVoices();
            LangChanged?.Invoke();
        }
    }
}
