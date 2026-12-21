using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SRMaster.Capture;
using SRMaster.Overlay;

namespace SRMaster;

public sealed class AppSettings
{
    public int ResolutionHeight { get; set; } = 1080;
    public int FrameRate { get; set; } = 30;
    public bool CaptureSystem { get; set; } = true;
    public bool CaptureMic { get; set; } = true;
    public bool ShowCursor { get; set; } = true;
    public bool AutoMinimize { get; set; } = true;
    public bool AutoShowTools { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = false;
    public string Quality { get; set; } = "balanced";
}

internal sealed record MediaEntry(string FullPath, string Name, string Category, long SizeBytes, DateTime Modified);

public partial class MainWindow : Window
{
    private readonly GraphicsCaptureEngine _engine = new();
    private readonly FloatingControlController _floating;
    private readonly string _settingsPath;

    private AppSettings _settings = new();
    private Rect? _selectedRegion;
    private bool _videoListOpen;
    private bool _settingsOpen;
    private bool _isStarting;

    private static readonly Geometry SpeakerOnGeo = Geometry.Parse(
        "M4,9 L8,9 L13,5 L13,19 L8,15 L4,15 Z M16.5,8.5 C18,10 18,14 16.5,15.5 M19,6 C21.5,9 21.5,15 19,18");
    private static readonly Geometry SpeakerOffGeo = Geometry.Parse(
        "M4,9 L8,9 L13,5 L13,19 L8,15 L4,15 Z M16,9 L21,15 M21,9 L16,15");
    private static readonly Geometry MicOnGeo = Geometry.Parse(
        "M12,3 C10.3,3 9,4.3 9,6 L9,12 C9,13.7 10.3,15 12,15 C13.7,15 15,13.7 15,12 L15,6 C15,4.3 13.7,3 12,3 Z M6,11 C6,14.3 8.7,17 12,17 C15.3,17 18,14.3 18,11 M12,17 L12,21 M9,21 L15,21");
    private static readonly Geometry MicOffGeo = Geometry.Parse(
        "M12,3 C10.3,3 9,4.3 9,6 L9,12 C9,13.7 10.3,15 12,15 C13.7,15 15,13.7 15,12 L15,6 C15,4.3 13.7,3 12,3 Z M6,11 C6,14.3 8.7,17 12,17 C15.3,17 18,14.3 18,11 M12,17 L12,21 M4,4 L20,20");
    private static readonly Geometry PauseGeo = Geometry.Parse("M8,6 L8,18 M16,6 L16,18");
    private static readonly Geometry PlayGeo = Geometry.Parse("M8,5 L19,12 L8,19 Z");

    public MainWindow()
    {
        InitializeComponent();

        var appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SRMaster");
        Directory.CreateDirectory(appData);
        _settingsPath = Path.Combine(appData, "settings.json");
        LoadSettings();

        _floating = new FloatingControlController(
            onToolsVisibilityChanged: open => Dispatcher.Invoke(() => UpdateDrawCardVisual(open)));

        _engine.TimerTick += elapsed =>
        {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            Dispatcher.BeginInvoke(() =>
            {
                var ts = elapsed.TotalHours >= 1
                    ? elapsed.ToString(@"h\:mm\:ss")
                    : elapsed.ToString(@"mm\:ss");
                TimerText.Text = ts;
                TimerText.Foreground = (Brush)new BrushConverter().ConvertFromString(_engine.IsPaused ? "#F59E0B" : "#0EA5E9")!;
                Title = _engine.IsPaused ? $"SR Master · PAUSED {ts}" : $"SR Master · REC {ts}";
            });
        };
        _engine.StatusChanged += status =>
        {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (!_engine.IsRecording)
                    Title = status == "Saved" ? "SR Master · Saved" : status.StartsWith("Error:") ? $"SR Master · {status}" : "SR Master";
                UpdateRecordingUi();
            });
        };

        SyncAllUi();
        RefreshVideoList();

        SourceInitialized += (_, _) =>
        {
            // Keep the floating 4" x 0.5" control bar invisible to screen captures
            NativeMethods.ExcludeFromCapture(this);
        };

        Loaded += (_, _) =>
        {
            if (_settings.AutoShowTools)
                _floating.OpenTools();
        };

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
                var parsed = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settingsPath));
                if (parsed != null) _settings = parsed;
            }
        }
        catch { _settings = new AppSettings(); }

        if (_settings.ResolutionHeight is not (720 or 1080 or 1440))
            _settings.ResolutionHeight = 1080;
        if (_settings.FrameRate is not (15 or 24 or 30))
            _settings.FrameRate = 30;
        if (_settings.Quality is not ("small" or "balanced" or "high"))
            _settings.Quality = "balanced";
    }

    private void SaveSettings()
    {
        try
        {
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    // ================ WINDOW CHROME ================

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void PinBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.AlwaysOnTop = !_settings.AlwaysOnTop;
        SaveSettings();
        SyncAllUi();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void MenuBtn_Click(object sender, RoutedEventArgs e)
    {
        if (MenuBtn.ContextMenu != null)
        {
            MenuBtn.ContextMenu.PlacementTarget = MenuBtn;
            MenuBtn.ContextMenu.IsOpen = true;
        }
    }

    private void RestoreMainBar()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    // ================ TOGGLE BUTTONS ================

    private void ModeCardBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ModeCardBtn.ContextMenu != null)
        {
            ModeCardBtn.ContextMenu.PlacementTarget = ModeCardBtn;
            ModeCardBtn.ContextMenu.IsOpen = true;
        }
    }

    private void ModeFullScreen_Click(object sender, RoutedEventArgs e)
    {
        _selectedRegion = null;
        ModeCardBtn.ToolTip = "Full Screen (click to choose Region)";
        ModeCardBtn.BorderBrush = (Brush)new BrushConverter().ConvertFromString("#34343A")!;
    }

    private void ModeSelectRegion_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        var selector = new RegionSelectorWindow();
        bool? ok = selector.ShowDialog();
        Show();
        Activate();

        if (ok == true && selector.SelectedPhysicalBounds.HasValue)
        {
            _selectedRegion = selector.SelectedPhysicalBounds.Value;
            ModeCardBtn.ToolTip = $"Region: {(int)_selectedRegion.Value.Width}×{(int)_selectedRegion.Value.Height}";
            ModeCardBtn.BorderBrush = (Brush)new BrushConverter().ConvertFromString("#0EA5E9")!;
        }
    }

    private void ToggleSysAudio_Click(object sender, RoutedEventArgs e)
    {
        _settings.CaptureSystem = !_settings.CaptureSystem;
        SaveSettings();
        SyncAllUi();
    }

    private void ToggleMic_Click(object sender, RoutedEventArgs e)
    {
        _settings.CaptureMic = !_settings.CaptureMic;
        SaveSettings();
        SyncAllUi();
    }

    private void ToggleDrawTools_Click(object sender, RoutedEventArgs e)
    {
        _floating.ToggleTools();
    }

    private void UpdateDrawCardVisual(bool open)
    {
        DrawCardBtn.BorderBrush = (Brush)new BrushConverter().ConvertFromString(open ? "#0EA5E9" : "#34343A")!;
        DrawIcon.Stroke = (Brush)new BrushConverter().ConvertFromString(open ? "#0EA5E9" : "#F5F5F7")!;
    }

    private void SyncAllUi()
    {
        var activeBrush = (Brush)new BrushConverter().ConvertFromString("#F5F5F7")!;
        var mutedBrush = (Brush)new BrushConverter().ConvertFromString("#6E6E78")!;
        var accentBorder = (Brush)new BrushConverter().ConvertFromString("#0EA5E9")!;
        var idleBorder = (Brush)new BrushConverter().ConvertFromString("#34343A")!;

        Topmost = _settings.AlwaysOnTop;
        PinIcon.Stroke = _settings.AlwaysOnTop ? accentBorder : (Brush)new BrushConverter().ConvertFromString("#A1A1AA")!;
        PinBtn.ToolTip = _settings.AlwaysOnTop ? "Always on Top: ON" : "Always on Top: OFF";

        SysAudioIcon.Data = _settings.CaptureSystem ? SpeakerOnGeo : SpeakerOffGeo;
        SysAudioIcon.Stroke = _settings.CaptureSystem ? activeBrush : mutedBrush;
        SysAudioIcon.Fill = _settings.CaptureSystem ? activeBrush : Brushes.Transparent;
        SysAudioCardBtn.BorderBrush = _settings.CaptureSystem ? accentBorder : idleBorder;
        SysAudioCardBtn.ToolTip = _settings.CaptureSystem ? "System Audio: ON" : "System Audio: OFF";

        MicIcon.Data = _settings.CaptureMic ? MicOnGeo : MicOffGeo;
        MicIcon.Stroke = _settings.CaptureMic ? activeBrush : mutedBrush;
        MicCardBtn.BorderBrush = _settings.CaptureMic ? accentBorder : idleBorder;
        MicCardBtn.ToolTip = _settings.CaptureMic ? "Microphone: ON" : "Microphone: OFF";

        UpdateDrawCardVisual(_floating.IsToolsOpen);

        ApplyChip(Res720Btn, _settings.ResolutionHeight == 720, "720P");
        ApplyChip(Res1080Btn, _settings.ResolutionHeight == 1080, "1080P");
        ApplyChip(Res1440Btn, _settings.ResolutionHeight == 1440, "1440P");

        ApplyChip(Fps15Btn, _settings.FrameRate == 15, "15 FPS");
        ApplyChip(Fps24Btn, _settings.FrameRate == 24, "24 FPS");
        ApplyChip(Fps30Btn, _settings.FrameRate == 30, "30 FPS");

        ApplyChip(QualSmallBtn, _settings.Quality == "small", "Small");
        ApplyChip(QualBalancedBtn, _settings.Quality == "balanced", "Balanced");
        ApplyChip(QualHighBtn, _settings.Quality == "high", "High");

        ApplyChip(OptCursorBtn, _settings.ShowCursor, $"Cursor: {(_settings.ShowCursor ? "ON" : "OFF")}");
        ApplyChip(OptAutoMinBtn, _settings.AutoMinimize, $"Auto-Hide: {(_settings.AutoMinimize ? "ON" : "OFF")}");
        ApplyChip(OptAutoToolsBtn, _settings.AutoShowTools, $"Show Bar: {(_settings.AutoShowTools ? "ON" : "OFF")}");
    }

    private static void ApplyChip(Button btn, bool active, string label)
    {
        btn.Content = label;
        btn.Background = (Brush)new BrushConverter().ConvertFromString(active ? "#0EA5E9" : "#2A2A2C")!;
        btn.BorderBrush = (Brush)new BrushConverter().ConvertFromString(active ? "#0EA5E9" : "#3A3A3D")!;
        btn.Foreground = active ? Brushes.White : (Brush)new BrushConverter().ConvertFromString("#D4D4D8")!;
    }

    // ================ RECORDING ================

    private async void RecBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isStarting) return;
        if (_engine.IsRecording)
        {
            StopRecording();
            return;
        }

        _isStarting = true;
        try
        {
            var (w, h) = _settings.ResolutionHeight switch
            {
                720 => (1280, 720),
                1440 => (2560, 1440),
                _ => (1920, 1080)
            };

            int targetBitrate = _settings.Quality switch
            {
                "small" => 1_800_000,
                "high" => 8_000_000,
                _ => 4_000_000
            };

            var options = new RecordingOptions(
                Width: w,
                Height: h,
                FrameRate: _settings.FrameRate,
                VideoBitrateBps: targetBitrate,
                OutputDirectory: GraphicsCaptureEngine.DefaultOutputDirectory,
                CaptureSystemAudio: _settings.CaptureSystem,
                CaptureMicrophone: _settings.CaptureMic,
                MicDeviceName: null,
                ShowCursor: _settings.ShowCursor,
                RegionLeft: _selectedRegion.HasValue ? (int)_selectedRegion.Value.Left : null,
                RegionTop: _selectedRegion.HasValue ? (int)_selectedRegion.Value.Top : null,
                RegionWidth: _selectedRegion.HasValue ? (int)_selectedRegion.Value.Width : null,
                RegionHeight: _selectedRegion.HasValue ? (int)_selectedRegion.Value.Height : null);

            TimerText.Text = "00:00";

            if (_settings.AutoMinimize)
            {
                WindowState = WindowState.Minimized;
                await Task.Delay(220);
            }

            if (_settings.AutoShowTools)
                _floating.OpenTools();

            await _engine.StartAsync(options);
            UpdateRecordingUi();
        }
        catch (Exception ex)
        {
            RestoreMainBar();
            MessageBox.Show($"Could not start recording:\n\n{ex.Message}", "SR Master", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _isStarting = false;
        }
    }

    private async void StartAudioOnly_Click(object sender, RoutedEventArgs e)
    {
        if (_isStarting || _engine.IsRecording) return;
        _isStarting = true;
        try
        {
            var options = new RecordingOptions(
                Width: 1920, Height: 1080, FrameRate: 30, VideoBitrateBps: 4_000_000,
                OutputDirectory: GraphicsCaptureEngine.DefaultOutputDirectory,
                CaptureSystemAudio: _settings.CaptureSystem,
                CaptureMicrophone: _settings.CaptureMic,
                MicDeviceName: null, ShowCursor: false);
            await _engine.StartAudioOnlyAsync(options);
            Title = "SR Master · REC AUDIO";
            UpdateRecordingUi();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not start audio recording:\n\n{ex.Message}", "SR Master", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _isStarting = false;
        }
    }

    private void PauseBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!_engine.IsRecording) return;
        if (_engine.IsPaused) _engine.Resume();
        else _engine.Pause();
        UpdateRecordingUi();
    }

    private void StopRecording()
    {
        if (!_engine.IsRecording) return;
        var saved = _engine.Stop();
        Title = saved != null ? $"SR Master · Saved {Path.GetFileName(saved)}" : "SR Master";
        UpdateRecordingUi();
        RestoreMainBar();
        RefreshVideoList();
    }

    private void UpdateRecordingUi()
    {
        bool rec = _engine.IsRecording;
        bool paused = _engine.IsPaused;
        RecBtnLabel.Text = rec ? "STOP" : "REC";
        RecBtnLabel.FontSize = rec ? 7.5 : 8.5;
        RecBtn.Background = (Brush)new BrushConverter().ConvertFromString(rec && paused ? "#F59E0B" : "#E1364A")!;
        TimerText.Visibility = rec ? Visibility.Visible : Visibility.Collapsed;
        PauseBtn.Visibility = rec ? Visibility.Visible : Visibility.Collapsed;
        PauseIcon.Data = paused ? PlayGeo : PauseGeo;
        PauseIcon.Fill = paused ? (Brush)new BrushConverter().ConvertFromString("#F59E0B")! : Brushes.Transparent;
        PauseIcon.Stroke = paused ? (Brush)new BrushConverter().ConvertFromString("#F59E0B")! : (Brush)new BrushConverter().ConvertFromString("#F5F5F7")!;
        PauseBtn.BorderBrush = (Brush)new BrushConverter().ConvertFromString(paused ? "#F59E0B" : "#34343A")!;
        PauseBtn.ToolTip = paused ? "Resume Recording" : "Pause Recording";
    }

    // ================ SCREENSHOT & FOLDERS ================

    private void Screenshot_Click(object sender, RoutedEventArgs e) => CaptureCleanScreenshot();

    private void CaptureCleanScreenshot()
    {
        try
        {
            System.Drawing.Rectangle? region = _selectedRegion.HasValue
                ? new System.Drawing.Rectangle(
                    (int)_selectedRegion.Value.Left,
                    (int)_selectedRegion.Value.Top,
                    (int)_selectedRegion.Value.Width,
                    (int)_selectedRegion.Value.Height)
                : null;
            var path = GraphicsCaptureEngine.CaptureScreenshotPng(GraphicsCaptureEngine.DefaultScreenshotDirectory, region);
            Title = $"SR Master · Saved {Path.GetFileName(path)}";
            RefreshVideoList();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Screenshot failed: {ex.Message}", "SR Master", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(GraphicsCaptureEngine.DefaultOutputDirectory);
        OpenShell(GraphicsCaptureEngine.DefaultOutputDirectory);
    }

    private void OpenShotsFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(GraphicsCaptureEngine.DefaultScreenshotDirectory);
        OpenShell(GraphicsCaptureEngine.DefaultScreenshotDirectory);
    }

    // ================ EXPANDABLE DRAWERS ================

    private void ToggleVideoListDrawer_Click(object sender, RoutedEventArgs e)
    {
        _videoListOpen = !_videoListOpen;
        if (_videoListOpen) _settingsOpen = false;
        UpdateDrawers();
        if (_videoListOpen) RefreshVideoList();
    }

    private void ToggleSettingsDrawer_Click(object sender, RoutedEventArgs e)
    {
        _settingsOpen = !_settingsOpen;
        if (_settingsOpen) _videoListOpen = false;
        UpdateDrawers();
    }

    private void UpdateDrawers()
    {
        VideoListDrawer.Visibility = _videoListOpen ? Visibility.Visible : Visibility.Collapsed;
        SettingsDrawer.Visibility = _settingsOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetRes_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag && int.TryParse(tag, out int h))
        {
            _settings.ResolutionHeight = h;
            SaveSettings();
            SyncAllUi();
        }
    }

    private void SetFps_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag && int.TryParse(tag, out int fps))
        {
            _settings.FrameRate = fps;
            SaveSettings();
            SyncAllUi();
        }
    }

    private void SetQuality_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string q && q is "small" or "balanced" or "high")
        {
            _settings.Quality = q;
            SaveSettings();
            SyncAllUi();
        }
    }

    private void ToggleCursor_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowCursor = !_settings.ShowCursor;
        SaveSettings();
        SyncAllUi();
    }

    private void ToggleAutoMin_Click(object sender, RoutedEventArgs e)
    {
        _settings.AutoMinimize = !_settings.AutoMinimize;
        SaveSettings();
        SyncAllUi();
    }

    private void ToggleAutoTools_Click(object sender, RoutedEventArgs e)
    {
        _settings.AutoShowTools = !_settings.AutoShowTools;
        SaveSettings();
        SyncAllUi();
    }

    private void RefreshList_Click(object sender, RoutedEventArgs e) => RefreshVideoList();

    private void RefreshVideoList()
    {
        var entries = new List<MediaEntry>();
        ScanDir(GraphicsCaptureEngine.DefaultOutputDirectory, entries);
        ScanDir(GraphicsCaptureEngine.DefaultScreenshotDirectory, entries);
        entries = entries.OrderByDescending(x => x.Modified).ToList();

        LibraryCountText.Text = $"Saved Captures ({entries.Count})";
        VideoListBtn.ToolTip = entries.Count > 0 ? $"Saved Videos ({entries.Count})" : "Saved Videos";
        LibraryItemsPanel.Children.Clear();

        if (entries.Count == 0)
        {
            LibraryEmptyText.Visibility = Visibility.Visible;
            LibraryScroll.Visibility = Visibility.Collapsed;
            return;
        }

        LibraryEmptyText.Visibility = Visibility.Collapsed;
        LibraryScroll.Visibility = Visibility.Visible;

        foreach (var item in entries.Take(30))
        {
            var row = new Border
            {
                Background = (Brush)new BrushConverter().ConvertFromString("#242429")!,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 2, 0, 2)
            };

            var dock = new DockPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(actions, Dock.Right);

            var openBtn = new Button { Content = "Open", Style = (Style)Resources["ChipBtn"], Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 3, 0), FontSize = 10, Background = (Brush)new BrushConverter().ConvertFromString("#0EA5E9")!, Foreground = Brushes.White, BorderBrush = Brushes.Transparent };
            openBtn.Click += (_, _) => OpenShell(item.FullPath);

            var delBtn = new Button { Content = "Del", Style = (Style)Resources["ChipBtn"], Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0), FontSize = 10 };
            delBtn.Click += (_, _) =>
            {
                var ok = MessageBox.Show($"Delete '{item.Name}'?", "SR Master", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (ok == MessageBoxResult.Yes)
                {
                    try { File.Delete(item.FullPath); } catch { }
                    RefreshVideoList();
                }
            };

            actions.Children.Add(openBtn);
            actions.Children.Add(delBtn);
            dock.Children.Add(actions);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = item.Name, FontSize = 10.5, FontWeight = FontWeights.Medium, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220 });
            info.Children.Add(new TextBlock { Text = $"{item.Category.ToUpperInvariant()} · {FormatBytes(item.SizeBytes)}", FontSize = 9.5, Foreground = (Brush)new BrushConverter().ConvertFromString("#8E8E93")! });
            dock.Children.Add(info);

            row.Child = dock;
            LibraryItemsPanel.Children.Add(row);
        }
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

    private static void OpenShell(string path)
    {
        try { Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true }); } catch { }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:0.#} KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return $"{mb:0.#} MB";
        return $"{mb / 1024.0:0.##} GB";
    }
}
