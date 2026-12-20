using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SRMaster.Capture;
using SRMaster.Overlay;
using ShapesPath = System.Windows.Shapes.Path;

namespace SRMaster;

public sealed class AppSettings
{
    public int ResolutionHeight { get; set; } = 1080;
    public int FrameRate { get; set; } = 30;
    public string Quality { get; set; } = "high";
    public bool CaptureMic { get; set; } = true;
    public bool CaptureSystem { get; set; } = true;
    public bool ShowCursor { get; set; } = true;
    public bool AutoFloat { get; set; } = true;
    public bool AutoMinimize { get; set; } = true;
    public bool IsDarkTheme { get; set; } = true;
}

internal sealed record MediaEntry(string FullPath, string Name, string Category, long SizeBytes, DateTime Modified);

public partial class MainWindow : Window
{
    private readonly GraphicsCaptureEngine _engine = new();
    private readonly FloatingControlController _floating;
    private readonly string _settingsPath;

    private AppSettings _settings = new();
    private string _activeView = "home";
    private string _libraryFilter = "all";
    private string? _latestFilePath;
    private TimeSpan _elapsed = TimeSpan.Zero;

    public MainWindow()
    {
        InitializeComponent();

        var appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SRMaster");
        Directory.CreateDirectory(appData);
        _settingsPath = Path.Combine(appData, "settings.json");

        LoadSettings();

        _floating = new FloatingControlController(
            onPauseResume: () => Dispatcher.Invoke(() => PauseBtn_Click(this, new RoutedEventArgs())),
            onStop: () => Dispatcher.Invoke(() => StopBtn_Click(this, new RoutedEventArgs())),
            onScreenshot: () => Dispatcher.Invoke(CaptureCleanScreenshot),
            onOpenStudio: () => Dispatcher.Invoke(RestoreStudioWindow));

        _engine.TimerTick += elapsed => Dispatcher.Invoke(() => OnTimerTick(elapsed));
        _engine.StatusChanged += status => Dispatcher.Invoke(() => OnStatusChanged(status));

        ApplyTheme(_settings.IsDarkTheme);
        SyncSettingsUi();
        SetActiveView("home");
        RefreshLibraryData();

        Closed += (_, _) =>
        {
            _floating.Dispose();
            _engine.Dispose();
        };
    }

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = File.ReadAllText(_settingsPath);
                var parsed = JsonSerializer.Deserialize<AppSettings>(json);
                if (parsed != null) _settings = parsed;
            }
        }
        catch
        {
            _settings = new AppSettings();
        }
    }

    private void SaveSettings()
    {
        try
        {
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    private void ApplyTheme(bool dark)
    {
        void SetBrush(string key, string hex)
        {
            Resources[key] = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        }

        if (dark)
        {
            SetBrush("WindowBg", "#111318");
            SetBrush("SidebarBg", "#161920");
            SetBrush("CardBg", "#191D24");
            SetBrush("CardAltBg", "#222833");
            SetBrush("CardHoverBg", "#242B37");
            SetBrush("BorderBrushTheme", "#282E3A");
            SetBrush("DashedStroke", "#353C4B");
            SetBrush("TextPrimary", "#F4F5F7");
            SetBrush("TextSecondary", "#A3AAB5");
            SetBrush("TextMuted", "#747D8C");
            SetBrush("AccentPrimary", "#6C63FF");
            SetBrush("AccentHover", "#5B52EE");
            SetBrush("ProgressTrack", "#262C37");
            ThemeToggleIcon.Data = Geometry.Parse("M12,7 A5,5 0 1,1 12,17 A5,5 0 1,1 12,7 M12,2 L12,4 M12,20 L12,22 M2,12 L4,12 M20,12 L22,12 M4.9,4.9 L6.3,6.3 M17.7,17.7 L19.1,19.1 M19.1,4.9 L17.7,6.3 M6.3,17.7 L4.9,19.1");
            SetThemeBtn.Content = "Theme: Dark";
        }
        else
        {
            SetBrush("WindowBg", "#F4F6F9");
            SetBrush("SidebarBg", "#FFFFFF");
            SetBrush("CardBg", "#FFFFFF");
            SetBrush("CardAltBg", "#EAEFF5");
            SetBrush("CardHoverBg", "#E2E8F0");
            SetBrush("BorderBrushTheme", "#DCE2EC");
            SetBrush("DashedStroke", "#CBD5E1");
            SetBrush("TextPrimary", "#111318");
            SetBrush("TextSecondary", "#5A6475");
            SetBrush("TextMuted", "#748094");
            SetBrush("AccentPrimary", "#5B52EE");
            SetBrush("AccentHover", "#4A42DB");
            SetBrush("ProgressTrack", "#DCE2EC");
            ThemeToggleIcon.Data = Geometry.Parse("M20,14.5 A8.5,8.5 0 1,1 9.5,4 A7,7 0 0,0 20,14.5 Z");
            SetThemeBtn.Content = "Theme: Light";
        }

        UpdateNavVisuals();
        SyncSettingsUi();
    }

    private void ThemeToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.IsDarkTheme = !_settings.IsDarkTheme;
        SaveSettings();
        ApplyTheme(_settings.IsDarkTheme);
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag)
        {
            SetActiveView(tag);
        }
    }

    private void SetActiveView(string view)
    {
        _activeView = view;
        ViewHome.Visibility = view == "home" ? Visibility.Visible : Visibility.Collapsed;
        ViewRecord.Visibility = view == "record" ? Visibility.Visible : Visibility.Collapsed;
        ViewAudio.Visibility = view == "audio" ? Visibility.Visible : Visibility.Collapsed;
        ViewScreenshot.Visibility = view == "screenshot" ? Visibility.Visible : Visibility.Collapsed;
        ViewLibrary.Visibility = view == "library" ? Visibility.Visible : Visibility.Collapsed;
        ViewTools.Visibility = view == "tools" ? Visibility.Visible : Visibility.Collapsed;
        ViewSettings.Visibility = view == "settings" ? Visibility.Visible : Visibility.Collapsed;
        ViewAbout.Visibility = view == "about" ? Visibility.Visible : Visibility.Collapsed;

        HeaderTitle.Text = view switch
        {
            "home" => "Home",
            "record" => "Screen Recorder",
            "audio" => "Audio Recorder",
            "screenshot" => "Screenshot",
            "library" => "Video Library",
            "tools" => "Video Tools",
            "settings" => "Settings",
            "about" => "About",
            _ => "Home"
        };

        UpdateNavVisuals();
        if (view == "library" || view == "home" || view == "tools")
        {
            RefreshLibraryData();
        }
    }

    private void UpdateNavVisuals()
    {
        var items = new (string Key, Button Btn, ShapesPath Icon, TextBlock Text)[]
        {
            ("home", NavHome, NavIconHome, NavTextHome),
            ("record", NavRecord, NavIconRecord, NavTextRecord),
            ("audio", NavAudio, NavIconAudio, NavTextAudio),
            ("screenshot", NavScreenshot, NavIconScreenshot, NavTextScreenshot),
            ("library", NavLibrary, NavIconLibrary, NavTextLibrary),
            ("tools", NavTools, NavIconTools, NavTextTools),
            ("settings", NavSettings, NavIconSettings, NavTextSettings),
            ("about", NavAbout, NavIconAbout, NavTextAbout)
        };

        var activeBg = (Brush)Resources["AccentPrimary"];
        var textSec = (Brush)Resources["TextSecondary"];
        var white = Brushes.White;

        foreach (var (key, btn, icon, text) in items)
        {
            bool active = key == _activeView;
            btn.Background = active ? activeBg : Brushes.Transparent;
            btn.Foreground = active ? white : textSec;
            icon.Stroke = active ? white : textSec;
            text.Foreground = active ? white : textSec;
            text.FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;
        }
    }

    private (int Width, int Height) GetResolutionBounds() => _settings.ResolutionHeight switch
    {
        720 => (1280, 720),
        1440 => (2560, 1440),
        _ => (1920, 1080)
    };

    private int GetBitrateBps() => _settings.Quality switch
    {
        "med" => 6_000_000,
        "ultra" => 16_000_000,
        _ => 10_000_000
    };

    private void SyncSettingsUi()
    {
        string resLabel = $"{_settings.ResolutionHeight}P";
        string audioLabel = (_settings.CaptureMic, _settings.CaptureSystem) switch
        {
            (true, true) => "Mic+Sys",
            (true, false) => "Mic Only",
            (false, true) => "Sys Only",
            _ => "Muted"
        };

        HomeHeroMeta.Text = $"{resLabel} · {_settings.FrameRate} FPS · AVI/MJPG";
        StatResolution.Text = resLabel;
        StatFps.Text = $"{_settings.FrameRate} FPS";
        StatAudioMode.Text = audioLabel;
        RecProfileText.Text = $"Primary Display · {resLabel} · {_settings.FrameRate} FPS · {audioLabel}";
        FooterProfileText.Text = $"{resLabel} / {_settings.FrameRate} FPS · AVI (MJPG / WAV)";

        ApplyChipState(PillMic, _settings.CaptureMic, $"Mic: {(_settings.CaptureMic ? "ON" : "OFF")}");
        ApplyChipState(PillSys, _settings.CaptureSystem, $"System: {(_settings.CaptureSystem ? "ON" : "OFF")}");
        ApplyChipState(PillCursor, _settings.ShowCursor, $"Cursor: {(_settings.ShowCursor ? "ON" : "OFF")}");
        ApplyChipState(PillFloat, _settings.AutoFloat, $"Float Button: {(_settings.AutoFloat ? "ON" : "OFF")}");

        ApplyChipState(SetMicBtn, _settings.CaptureMic, $"Microphone: {(_settings.CaptureMic ? "ON" : "OFF")}");
        ApplyChipState(SetSysBtn, _settings.CaptureSystem, $"System Audio: {(_settings.CaptureSystem ? "ON" : "OFF")}");
        ApplyChipState(SetCursorBtn, _settings.ShowCursor, $"Cursor: {(_settings.ShowCursor ? "ON" : "OFF")}");
        ApplyChipState(SetAutoFloatBtn, _settings.AutoFloat, $"Show Floating Button: {(_settings.AutoFloat ? "ON" : "OFF")}");
        ApplyChipState(SetAutoMinBtn, _settings.AutoMinimize, $"Minimize on Record: {(_settings.AutoMinimize ? "ON" : "OFF")}");

        ApplyChipState(Res720Btn, _settings.ResolutionHeight == 720, "720P");
        ApplyChipState(Res1080Btn, _settings.ResolutionHeight == 1080, "1080P");
        ApplyChipState(Res1440Btn, _settings.ResolutionHeight == 1440, "1440P");

        ApplyChipState(Fps15Btn, _settings.FrameRate == 15, "15 FPS");
        ApplyChipState(Fps24Btn, _settings.FrameRate == 24, "24 FPS");
        ApplyChipState(Fps30Btn, _settings.FrameRate == 30, "30 FPS");

        ApplyChipState(QualMedBtn, _settings.Quality == "med", "Standard");
        ApplyChipState(QualHighBtn, _settings.Quality == "high", "High");
        ApplyChipState(QualUltraBtn, _settings.Quality == "ultra", "Ultra");

        ApplyChipState(FilterAllBtn, _libraryFilter == "all", "All");
        ApplyChipState(FilterVideoBtn, _libraryFilter == "video", "Videos");
        ApplyChipState(FilterAudioBtn, _libraryFilter == "audio", "Audio");
        ApplyChipState(FilterShotBtn, _libraryFilter == "shot", "Shots");
    }

    private void ApplyChipState(Button btn, bool active, string label)
    {
        btn.Content = label;
        btn.Background = active ? (Brush)Resources["AccentPrimary"] : (Brush)Resources["CardAltBg"];
        btn.Foreground = active ? Brushes.White : (Brush)Resources["TextSecondary"];
        btn.BorderBrush = active ? (Brush)Resources["AccentPrimary"] : (Brush)Resources["BorderBrushTheme"];
    }

    private void SetRes_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag && int.TryParse(tag, out int h))
        {
            _settings.ResolutionHeight = h;
            SaveSettings();
            SyncSettingsUi();
        }
    }

    private void SetFps_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag && int.TryParse(tag, out int fps))
        {
            _settings.FrameRate = fps;
            SaveSettings();
            SyncSettingsUi();
        }
    }

    private void SetQual_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag)
        {
            _settings.Quality = tag;
            SaveSettings();
            SyncSettingsUi();
        }
    }

    private void ToggleMic_Click(object sender, RoutedEventArgs e)
    {
        _settings.CaptureMic = !_settings.CaptureMic;
        SaveSettings();
        SyncSettingsUi();
    }

    private void ToggleSys_Click(object sender, RoutedEventArgs e)
    {
        _settings.CaptureSystem = !_settings.CaptureSystem;
        SaveSettings();
        SyncSettingsUi();
    }

    private void ToggleCursor_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowCursor = !_settings.ShowCursor;
        SaveSettings();
        SyncSettingsUi();
    }

    private void ToggleAutoFloat_Click(object sender, RoutedEventArgs e)
    {
        _settings.AutoFloat = !_settings.AutoFloat;
        SaveSettings();
        SyncSettingsUi();
    }

    private void ToggleAutoMin_Click(object sender, RoutedEventArgs e)
    {
        _settings.AutoMinimize = !_settings.AutoMinimize;
        SaveSettings();
        SyncSettingsUi();
    }

    private void QuickRecord_Click(object sender, RoutedEventArgs e)
    {
        if (_engine.IsRecording)
        {
            StopBtn_Click(sender, e);
        }
        else
        {
            StartBtn_Click(sender, e);
        }
    }

    private async void StartBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_engine.IsRecording) return;

        var (w, h) = GetResolutionBounds();
        var options = new RecordingOptions(
            Width: w,
            Height: h,
            FrameRate: _settings.FrameRate,
            VideoBitrateBps: GetBitrateBps(),
            OutputDirectory: GraphicsCaptureEngine.DefaultOutputDirectory,
            CaptureSystemAudio: _settings.CaptureSystem,
            CaptureMicrophone: _settings.CaptureMic,
            MicDeviceName: null,
            ShowCursor: _settings.ShowCursor);

        _elapsed = TimeSpan.Zero;
        TimerText.Text = "00:00:00";

        if (_settings.AutoMinimize)
        {
            WindowState = WindowState.Minimized;
            await Task.Delay(250);
        }

        if (_settings.AutoFloat)
        {
            _floating.ShowBubble();
        }

        await _engine.StartAsync(options);
        UpdateTransportUi();
    }

    private async void AudioStartBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_engine.IsRecording) return;
        var (w, h) = GetResolutionBounds();
        var options = new RecordingOptions(
            Width: w,
            Height: h,
            FrameRate: _settings.FrameRate,
            VideoBitrateBps: GetBitrateBps(),
            OutputDirectory: GraphicsCaptureEngine.DefaultOutputDirectory,
            CaptureSystemAudio: _settings.CaptureSystem,
            CaptureMicrophone: _settings.CaptureMic,
            MicDeviceName: null,
            ShowCursor: false);

        _elapsed = TimeSpan.Zero;
        AudioTimerText.Text = "00:00:00";
        await _engine.StartAudioOnlyAsync(options);
        UpdateTransportUi();
    }

    private void PauseBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!_engine.IsRecording) return;
        if (_engine.IsPaused) _engine.Resume();
        else _engine.Pause();
        UpdateTransportUi();
    }

    private void StopBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!_engine.IsRecording) return;
        var saved = _engine.Stop();
        _floating.ClearDrawingsAndHide();
        if (saved != null)
        {
            _latestFilePath = saved;
            StatusText.Text = $"Saved {Path.GetFileName(saved)}";
            AudioStatusText.Text = $"Saved {Path.GetFileName(saved)}";
            FooterStatusText.Text = $"Saved · {Path.GetFileName(saved)}";
        }
        else
        {
            StatusText.Text = "Ready to capture display";
            AudioStatusText.Text = "Ready to capture 48 kHz microphone & system audio";
        }

        UpdateTransportUi();
        RestoreStudioWindow();
        RefreshLibraryData();
    }

    private void OnTimerTick(TimeSpan elapsed)
    {
        _elapsed = elapsed;
        string ts = elapsed.ToString(@"hh\:mm\:ss");
        TimerText.Text = ts;
        AudioTimerText.Text = ts;
        LiveBadgeText.Text = (_engine.IsPaused ? "PAUSED " : "REC ") + ts;
        FooterStatusText.Text = $"{(_engine.IsPaused ? "Paused" : "Recording")} · {ts}";
        _floating.UpdateTimer(elapsed);
    }

    private void OnStatusChanged(string status)
    {
        StatusText.Text = status;
        AudioStatusText.Text = status;
        UpdateTransportUi();
    }

    private void UpdateTransportUi()
    {
        bool rec = _engine.IsRecording;
        bool paused = _engine.IsPaused;

        StartBtn.IsEnabled = !rec;
        PauseBtn.IsEnabled = rec;
        PauseBtn.Content = paused ? "Resume" : "Pause";
        StopBtn.IsEnabled = rec;

        AudioStartBtn.IsEnabled = !rec;
        AudioPauseBtn.IsEnabled = rec;
        AudioPauseBtn.Content = paused ? "Resume" : "Pause";
        AudioStopBtn.IsEnabled = rec;

        LiveBadge.Visibility = rec ? Visibility.Visible : Visibility.Collapsed;
        RecStatusDot.Fill = new SolidColorBrush(
            !rec ? Color.FromRgb(0x6C, 0x63, 0xFF) :
            paused ? Color.FromRgb(0xF5, 0x9E, 0x0B) :
            Color.FromRgb(0xFF, 0x45, 0x45));

        _floating.UpdateRecordingState(rec, paused);
    }

    private void QuickScreenshot_Click(object sender, RoutedEventArgs e)
    {
        CaptureCleanScreenshot();
    }

    private void CaptureCleanScreenshot()
    {
        try
        {
            var path = GraphicsCaptureEngine.CaptureScreenshotPng(GraphicsCaptureEngine.DefaultScreenshotDirectory);
            _latestFilePath = path;
            ShotStatusText.Text = $"Saved {Path.GetFileName(path)}";
            FooterStatusText.Text = $"Screenshot saved · {Path.GetFileName(path)}";
            RefreshLibraryData();
        }
        catch (Exception ex)
        {
            ShotStatusText.Text = $"Screenshot failed: {ex.Message}";
        }
    }

    private void FloatToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_floating.IsVisible)
            _floating.HideBubble();
        else
            _floating.ShowBubble();
    }

    private void LaunchOverlayTools_Click(object sender, RoutedEventArgs e)
    {
        _floating.OpenTools();
        FooterStatusText.Text = "Floating marking tools active (excluded from capture)";
    }

    private void RestoreStudioWindow()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag)
        {
            _libraryFilter = tag;
            SyncSettingsUi();
            RefreshLibraryData();
        }
    }

    private void RefreshLibrary_Click(object sender, RoutedEventArgs e)
    {
        RefreshLibraryData();
    }

    private void RefreshLibraryData()
    {
        var entries = ScanMediaEntries();
        int videoCount = entries.Count(x => x.Category == "video");
        int audioCount = entries.Count(x => x.Category == "audio");
        int shotCount = entries.Count(x => x.Category == "shot");
        long totalBytes = entries.Sum(x => x.SizeBytes);

        StatVideosCount.Text = videoCount.ToString();
        StatStorageText.Text = FormatBytes(totalBytes);
        double pct = Math.Clamp(totalBytes / (5.0 * 1024 * 1024 * 1024), 0.0, 1.0);
        StatStorageBar.Width = pct > 0 ? Math.Max(8, pct * 180) : 0;
        TileLibrarySub.Text = $"{entries.Count} {(entries.Count == 1 ? "item" : "items")}";
        ToolsStorageSummary.Text = $"Local storage: {videoCount} videos · {audioCount} audio · {shotCount} screenshots ({FormatBytes(totalBytes)} total)";

        if (!_engine.IsRecording)
        {
            FooterStatusText.Text = $"Ready · {FormatBytes(totalBytes)} saved locally";
        }

        var latest = entries.FirstOrDefault();
        if (latest != null)
        {
            _latestFilePath = latest.FullPath;
            LastCaptureEmpty.Visibility = Visibility.Collapsed;
            LastCaptureFilled.Visibility = Visibility.Visible;
            LastCaptureName.Text = latest.Name;
            LastCaptureMeta.Text = $"{FormatBytes(latest.SizeBytes)} · {latest.Modified:MMM d, HH:mm}";
        }
        else
        {
            LastCaptureEmpty.Visibility = Visibility.Visible;
            LastCaptureFilled.Visibility = Visibility.Collapsed;
        }

        RenderLibraryRows(entries);
    }

    private static List<MediaEntry> ScanMediaEntries()
    {
        var list = new List<MediaEntry>();
        ScanDir(GraphicsCaptureEngine.DefaultOutputDirectory, list);
        ScanDir(GraphicsCaptureEngine.DefaultScreenshotDirectory, list);
        return list.OrderByDescending(x => x.Modified).ToList();
    }

    private static void ScanDir(string dir, List<MediaEntry> target)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                string? cat = ext switch
                {
                    ".avi" or ".mp4" or ".mkv" or ".webm" => "video",
                    ".wav" or ".mp3" or ".m4a" => "audio",
                    ".png" or ".jpg" or ".jpeg" => "shot",
                    _ => null
                };
                if (cat == null) continue;
                var fi = new FileInfo(file);
                target.Add(new MediaEntry(file, fi.Name, cat, fi.Length, fi.LastWriteTime));
            }
        }
        catch { }
    }

    private void RenderLibraryRows(List<MediaEntry> all)
    {
        var filtered = _libraryFilter == "all"
            ? all
            : all.Where(x => x.Category == _libraryFilter).ToList();

        LibraryListPanel.Children.Clear();
        if (filtered.Count == 0)
        {
            LibraryEmptyText.Visibility = Visibility.Visible;
            LibraryScroll.Visibility = Visibility.Collapsed;
            return;
        }

        LibraryEmptyText.Visibility = Visibility.Collapsed;
        LibraryScroll.Visibility = Visibility.Visible;

        foreach (var item in filtered)
        {
            var rowBorder = new Border
            {
                Background = (Brush)Resources["CardAltBg"],
                BorderBrush = (Brush)Resources["BorderBrushTheme"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(4, 3, 4, 3)
            };

            var dock = new DockPanel();

            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(actions, Dock.Right);

            var openBtn = new Button { Content = "Open", Style = (Style)Resources["PrimaryBtn"], Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 6, 0), FontSize = 12 };
            openBtn.Click += (_, _) => OpenFileShell(item.FullPath);

            var revealBtn = new Button { Content = "Folder", Style = (Style)Resources["SecondaryBtn"], Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 6, 0), FontSize = 12 };
            revealBtn.Click += (_, _) => RevealFileInExplorer(item.FullPath);

            var delBtn = new Button { Content = "Delete", Style = (Style)Resources["DangerBtn"], Padding = new Thickness(10, 6, 10, 6), FontSize = 12 };
            delBtn.Click += (_, _) => DeleteEntry(item);

            actions.Children.Add(openBtn);
            actions.Children.Add(revealBtn);
            actions.Children.Add(delBtn);
            dock.Children.Add(actions);

            var badgeColor = item.Category switch
            {
                "video" => Color.FromRgb(0x6C, 0x63, 0xFF),
                "audio" => Color.FromRgb(0x00, 0xC9, 0xA7),
                _ => Color.FromRgb(0xF5, 0x9E, 0x0B)
            };
            var badge = new Border
            {
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(Color.FromArgb(0x2A, badgeColor.R, badgeColor.G, badgeColor.B)),
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = item.Category == "video" ? "VID" : item.Category == "audio" ? "WAV" : "PNG",
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(badgeColor),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            DockPanel.SetDock(badge, Dock.Left);
            dock.Children.Add(badge);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock
            {
                Text = item.Name,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)Resources["TextPrimary"],
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            info.Children.Add(new TextBlock
            {
                Text = $"{FormatBytes(item.SizeBytes)} · {item.Modified:yyyy-MM-dd HH:mm}",
                FontSize = 11.5,
                Foreground = (Brush)Resources["TextSecondary"],
                Margin = new Thickness(0, 2, 0, 0)
            });
            dock.Children.Add(info);

            rowBorder.Child = dock;
            LibraryListPanel.Children.Add(rowBorder);
        }
    }

    private void DeleteEntry(MediaEntry item)
    {
        var result = MessageBox.Show(
            $"Delete '{item.Name}' permanently?",
            "Delete File",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (result != MessageBoxResult.Yes) return;

        try
        {
            if (File.Exists(item.FullPath)) File.Delete(item.FullPath);
            RefreshLibraryData();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not delete file: {ex.Message}", "SR Master", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenLastCapture_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_latestFilePath) && File.Exists(_latestFilePath))
            OpenFileShell(_latestFilePath);
    }

    private void OpenVideosFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(GraphicsCaptureEngine.DefaultOutputDirectory);
        OpenFileShell(GraphicsCaptureEngine.DefaultOutputDirectory);
    }

    private void OpenShotsFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(GraphicsCaptureEngine.DefaultScreenshotDirectory);
        OpenFileShell(GraphicsCaptureEngine.DefaultScreenshotDirectory);
    }

    private static void OpenFileShell(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch { }
    }

    private static void RevealFileInExplorer(string path)
    {
        try
        {
            Process.Start("explorer.exe", $"/select,\"{path}\"");
        }
        catch { }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:0.#} KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return $"{mb:0.#} MB";
        double gb = mb / 1024.0;
        return $"{gb:0.##} GB";
    }
}
