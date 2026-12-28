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
using System.Windows.Interop;
using System.Windows.Media;
using System.Threading;
using System.Windows.Media.Imaging;
using SRMaster.Capture;
using SRMaster.Helpers;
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
    public bool RunAtStartup { get; set; } = true;
    public string Quality { get; set; } = "balanced";
    public string RegionMode { get; set; } = "fullscreen";
    public bool TransparentTheme { get; set; } = false;
    public int CountdownSeconds { get; set; } = 0;
    public int MonitorIndex { get; set; } = 0;
    public int MicDeviceIndex { get; set; } = 0;
    public bool ShowClickRipples { get; set; } = false;
    public bool ShowKeystrokes { get; set; } = false;
    public string UpdateRepo { get; set; } = "";
    public string EncoderPreference { get; set; } = "auto";
    public bool NoiseSuppression { get; set; } = false;
    public int AutoStopMinutes { get; set; } = 0;
    public int AutoCleanupDays { get; set; } = 0;
    public string OutputDirectory { get; set; } = "";
    public string FilePrefix { get; set; } = "SR_Master";
    public string WatermarkText { get; set; } = "";
}

internal sealed record MediaEntry(string FullPath, string Name, string Category, long SizeBytes, DateTime Modified);

public partial class MainWindow : Window
{
    private readonly GraphicsCaptureEngine _engine = new();
    private readonly FloatingControlController _floating;
    private readonly FloatingBubbleController _bubble;
    private readonly RecordingBoundaryWindow _boundary = new();
    private readonly TrayManager _tray;
    private readonly InputFeedbackOverlay _inputFeedback;
    private WebcamOverlayWindow? _webcamWindow;
    private PrivacyBlurBoxWindow? _privacyBox;
    private CursorSpotlightWindow? _spotlightWindow;
    private QuickZoomWindow? _zoomWindow;
    private WatermarkOverlayWindow? _watermarkWindow;
    private IntPtr _lockedWindowHandle;
    private string? _lockedWindowTitle;
    private CancellationTokenSource? _countdownCts;
    private CancellationTokenSource? _scheduleCts;
    private HwndSource? _hotkeySource;
    private bool _populatingCombos;
    private readonly string _settingsPath;
    private readonly bool _startedInTray;

    private const int HotkeyRecId = 9101;
    private const int HotkeyPauseId = 9102;
    private const int HotkeyShotId = 9103;
    private const int HotkeyDrawId = 9104;
    private const int HotkeyBlurId = 9105;
    private const int HotkeyZoomId = 9106;

    private AppSettings _settings = new();
    private Rect? _selectedRegion;
    private bool _videoListOpen;
    private bool _settingsOpen;
    private bool _isStarting;
    private bool _allowRealExit;
    private string _lastTimerText = "00:00";
    private long _lastElapsedSeconds;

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

    public MainWindow() : this(startInTray: false) { }

    public MainWindow(bool startInTray)
    {
        InitializeComponent();
        _startedInTray = startInTray;

        var appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SRMaster");
        Directory.CreateDirectory(appData);
        _settingsPath = Path.Combine(appData, "settings.json");
        LoadSettings();

        // Sync per-user Windows Startup registry entry so SR Master stays in System Tray after login
        StartupManager.SetEnabled(_settings.RunAtStartup);
        _inputFeedback = new InputFeedbackOverlay(Dispatcher);

        _floating = new FloatingControlController(
            onToolsVisibilityChanged: open => Dispatcher.Invoke(() =>
            {
                UpdateDrawCardVisual(open);
                _bubble?.NotifyToolsVisibilityChanged();
            }));

        _bubble = new FloatingBubbleController(
            onToggleRecord: () => Dispatcher.BeginInvoke(() => RecBtn_Click(this, new RoutedEventArgs())),
            onFullScreenshot: () => Dispatcher.BeginInvoke(CaptureCleanScreenshot),
            onRegionScreenshot: () => Dispatcher.BeginInvoke(CaptureRegionScreenshot),
            onOpenApp: () => Dispatcher.BeginInvoke(RestoreFromTray),
            onToggleDrawTools: () => Dispatcher.BeginInvoke(() => _floating.ToggleTools()),
            isDrawToolsOpen: () => _floating.IsToolsOpen);

        _tray = new TrayManager(
            onOpen: () => Dispatcher.BeginInvoke(RestoreFromTray),
            onToggleRecord: () => Dispatcher.BeginInvoke(() => RecBtn_Click(this, new RoutedEventArgs())),
            onTogglePause: () => Dispatcher.BeginInvoke(() => PauseBtn_Click(this, new RoutedEventArgs())),
            onScreenshot: () => Dispatcher.BeginInvoke(CaptureCleanScreenshot),
            onRegionScreenshot: () => Dispatcher.BeginInvoke(CaptureRegionScreenshot),
            onToggleTools: () => Dispatcher.BeginInvoke(() => _floating.ToggleTools()),
            onToggleBubble: () => Dispatcher.BeginInvoke(() => _bubble.ToggleBubble()),
            onOpenVideos: () => Dispatcher.BeginInvoke(() => OpenFolder_Click(this, new RoutedEventArgs())),
            onOpenShots: () => Dispatcher.BeginInvoke(() => OpenShotsFolder_Click(this, new RoutedEventArgs())),
            onToggleStartup: () => Dispatcher.BeginInvoke(ToggleStartupInternal),
            onExit: () => Dispatcher.BeginInvoke(ForceExitApp));

        _engine.TimerTick += elapsed =>
        {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            Dispatcher.BeginInvoke(() =>
            {
                var ts = elapsed.TotalHours >= 1
                    ? elapsed.ToString(@"h\:mm\:ss")
                    : elapsed.ToString(@"mm\:ss");
                _lastTimerText = ts;
                _lastElapsedSeconds = (long)elapsed.TotalSeconds;
                TimerText.Text = ts;
                TimerText.Foreground = (Brush)new BrushConverter().ConvertFromString(_engine.IsPaused ? "#F59E0B" : "#0EA5E9")!;
                Title = _engine.IsPaused ? $"SR Master · PAUSED {ts}" : $"SR Master · REC {ts}";
                _tray.UpdateState(_engine.IsRecording, _engine.IsPaused, _settings.RunAtStartup, ts);
                _bubble.UpdateState(_engine.IsRecording, _engine.IsPaused, _lastElapsedSeconds);
            });
        };
        _engine.StatusChanged += status =>
        {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (!_engine.IsRecording)
                {
                    _boundary.HideBoundary();
                    _lastTimerText = "00:00";
                    _lastElapsedSeconds = 0;
                    Title = status == "Saved" ? "SR Master · Saved" : status.StartsWith("Error:") ? $"SR Master · {status}" : "SR Master";
                }
                UpdateRecordingUi();
                _tray.UpdateState(_engine.IsRecording, _engine.IsPaused, _settings.RunAtStartup, _lastTimerText);
                _bubble.UpdateState(_engine.IsRecording, _engine.IsPaused, _lastElapsedSeconds);
            });
        };

        _engine.AutoStopRequested += () =>
        {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            Dispatcher.BeginInvoke(StopRecording);
        };

        ApplyThemeInternal();
        PopulateDeviceCombos();
        SyncAllUi();
        if (_settings.AutoCleanupDays > 0)
        {
            MediaTools.CleanupOldFiles(new[] { EffectiveOutputDirectory(), GraphicsCaptureEngine.DefaultScreenshotDirectory }, _settings.AutoCleanupDays);
        }
        RefreshVideoList();
        _tray.UpdateState(false, false, _settings.RunAtStartup);

        SourceInitialized += (_, _) =>
        {
            // Keep the floating 4" x 0.5" control bar invisible to screen captures
            NativeMethods.ExcludeFromCapture(this);
            RegisterGlobalHotkeys();
        };

        Loaded += (_, _) =>
        {
            if (!_startedInTray)
            {
                _bubble.ShowBubble();
                if (_settings.AutoShowTools)
                    _floating.OpenTools();
            }
        };

        Closing += (_, e) =>
        {
            if (!_allowRealExit)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            CleanupBeforeExit();
        };
    }

    private void RegisterGlobalHotkeys()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            _hotkeySource = HwndSource.FromHwnd(hwnd);
            _hotkeySource?.AddHook(HotkeyWndProc);
            uint mods = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT;
            NativeMethods.RegisterHotKey(hwnd, HotkeyRecId, mods, 0x52);   // Ctrl+Alt+R
            NativeMethods.RegisterHotKey(hwnd, HotkeyPauseId, mods, 0x50); // Ctrl+Alt+P
            NativeMethods.RegisterHotKey(hwnd, HotkeyShotId, mods, 0x53);  // Ctrl+Alt+S
            NativeMethods.RegisterHotKey(hwnd, HotkeyDrawId, mods, 0x44);  // Ctrl+Alt+D
            NativeMethods.RegisterHotKey(hwnd, HotkeyBlurId, mods, 0x42);  // Ctrl+Alt+B
            NativeMethods.RegisterHotKey(hwnd, HotkeyZoomId, mods, 0x5A);  // Ctrl+Alt+Z
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Global hotkey registration partial/failed: {ex.Message}");
        }
    }

    private void UnregisterGlobalHotkeys()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            NativeMethods.UnregisterHotKey(hwnd, HotkeyRecId);
            NativeMethods.UnregisterHotKey(hwnd, HotkeyPauseId);
            NativeMethods.UnregisterHotKey(hwnd, HotkeyShotId);
            NativeMethods.UnregisterHotKey(hwnd, HotkeyDrawId);
            NativeMethods.UnregisterHotKey(hwnd, HotkeyBlurId);
            NativeMethods.UnregisterHotKey(hwnd, HotkeyZoomId);
            _hotkeySource?.RemoveHook(HotkeyWndProc);
        }
        catch { }
    }

    private IntPtr HotkeyWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            switch (wParam.ToInt32())
            {
                case HotkeyRecId:
                    Dispatcher.BeginInvoke(() => RecBtn_Click(this, new RoutedEventArgs()));
                    handled = true;
                    break;
                case HotkeyPauseId:
                    Dispatcher.BeginInvoke(() => PauseBtn_Click(this, new RoutedEventArgs()));
                    handled = true;
                    break;
                case HotkeyShotId:
                    Dispatcher.BeginInvoke(CaptureCleanScreenshot);
                    handled = true;
                    break;
                case HotkeyDrawId:
                    Dispatcher.BeginInvoke(() => _floating.ToggleTools());
                    handled = true;
                    break;
                case HotkeyBlurId:
                    Dispatcher.BeginInvoke(() => TogglePrivacyBox_Click(this, new RoutedEventArgs()));
                    handled = true;
                    break;
                case HotkeyZoomId:
                    Dispatcher.BeginInvoke(() => ToggleZoom_Click(this, new RoutedEventArgs()));
                    handled = true;
                    break;
            }
        }
        return IntPtr.Zero;
    }

    private void CleanupBeforeExit()
    {
        try { _countdownCts?.Cancel(); } catch { }
        try { _scheduleCts?.Cancel(); } catch { }
        UnregisterGlobalHotkeys();
        try { _inputFeedback.Dispose(); } catch { }
        try { _webcamWindow?.Close(); _webcamWindow = null; } catch { }
        try { _privacyBox?.Close(); _privacyBox = null; } catch { }
        try { _spotlightWindow?.Close(); _spotlightWindow = null; } catch { }
        try { _zoomWindow?.Close(); _zoomWindow = null; } catch { }
        try { _watermarkWindow?.Close(); _watermarkWindow = null; } catch { }
        try { _tray.Dispose(); } catch { }
        try { _boundary.Close(); } catch { }
        try { _bubble.Dispose(); } catch { }
        try { _floating.Dispose(); } catch { }
        try { _engine.Dispose(); } catch { }
    }

    public void EnsureHandleInitializedForTray()
    {
        try
        {
            new WindowInteropHelper(this).EnsureHandle();
            NativeMethods.ExcludeFromCapture(this);
        }
        catch { }
    }

    public void HideToTray()
    {
        Hide();
        _tray.ShowHiddenNoticeOnce();
    }

    public void RestoreFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    public void ForceExitApp()
    {
        if (_allowRealExit) return;
        _allowRealExit = true;
        CleanupBeforeExit();
        try { Close(); } catch { }
        Application.Current.Shutdown();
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
        if (_settings.RegionMode is not ("fullscreen" or "workarea" or "custom"))
            _settings.RegionMode = "fullscreen";
        if (_settings.RegionMode == "custom")
            _settings.RegionMode = "fullscreen";
        if (_settings.CountdownSeconds is not (0 or 3 or 5 or 10))
            _settings.CountdownSeconds = 0;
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

    private void Close_Click(object sender, RoutedEventArgs e) => HideToTray();

    private void HideToTray_Click(object sender, RoutedEventArgs e) => HideToTray();

    private void ExitApp_Click(object sender, RoutedEventArgs e) => ForceExitApp();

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
        _lockedWindowHandle = IntPtr.Zero;
        _lockedWindowTitle = null;
        _settings.RegionMode = "fullscreen";
        SaveSettings();
        SyncRegionUi();
        _boundary.FlashPreview(ResolveActiveCaptureBounds());
    }

    private void ModeNoTaskbar_Click(object sender, RoutedEventArgs e)
    {
        _selectedRegion = null;
        _lockedWindowHandle = IntPtr.Zero;
        _lockedWindowTitle = null;
        _settings.RegionMode = "workarea";
        SaveSettings();
        SyncRegionUi();
        _boundary.FlashPreview(ResolveActiveCaptureBounds());
    }

    private void ModeSelectRegion_Click(object sender, RoutedEventArgs e)
    {
        _boundary.HideBoundary();
        Hide();
        var selector = new RegionSelectorWindow();
        bool? ok = selector.ShowDialog();
        Show();
        Activate();

        if (ok == true && selector.SelectedPhysicalBounds.HasValue)
        {
            _lockedWindowHandle = IntPtr.Zero;
            _lockedWindowTitle = null;
            _selectedRegion = selector.SelectedPhysicalBounds.Value;
            _settings.RegionMode = "custom";
            SyncRegionUi();
            _boundary.FlashPreview(ResolveActiveCaptureBounds());
        }
    }

    private void ModeSelectWindow_Click(object sender, RoutedEventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var dlg = new WindowPickerDialog(hwnd) { Owner = this };
        if (dlg.ShowDialog() == true && dlg.SelectedWindow != null)
        {
            _lockedWindowHandle = dlg.SelectedWindow.Handle;
            _lockedWindowTitle = dlg.SelectedWindow.Title;
            _selectedRegion = null;
            _settings.RegionMode = "window";
            SyncRegionUi();
            _boundary.FlashPreview(ResolveActiveCaptureBounds());
        }
    }

    private string EffectiveOutputDirectory() =>
        !string.IsNullOrWhiteSpace(_settings.OutputDirectory) && Directory.Exists(_settings.OutputDirectory)
            ? _settings.OutputDirectory
            : GraphicsCaptureEngine.DefaultOutputDirectory;

    private System.Drawing.Rectangle ResolveActiveCaptureBounds()
    {
        if (_settings.RegionMode == "window" && _lockedWindowHandle != IntPtr.Zero &&
            WindowPickerDialog.GetWindowRect(_lockedWindowHandle, out var wr))
        {
            return new System.Drawing.Rectangle(wr.Left, wr.Top, Math.Max(16, wr.Right - wr.Left), Math.Max(16, wr.Bottom - wr.Top));
        }

        if (_settings.RegionMode == "custom" && _selectedRegion.HasValue)
        {
            var r = _selectedRegion.Value;
            return new System.Drawing.Rectangle(
                (int)r.Left,
                (int)r.Top,
                Math.Max(16, (int)r.Width),
                Math.Max(16, (int)r.Height));
        }

        var monitors = GraphicsCaptureEngine.GetMonitors();
        if (monitors.Count > 0)
        {
            int idx = Math.Clamp(_settings.MonitorIndex, 0, monitors.Count - 1);
            var m = monitors[idx];
            return _settings.RegionMode == "workarea" ? m.WorkingArea : m.Bounds;
        }

        return new System.Drawing.Rectangle(0, 0, 1920, 1080);
    }

    private void SyncRegionUi()
    {
        bool isFull = _settings.RegionMode == "fullscreen";
        bool isNoBar = _settings.RegionMode == "workarea";
        bool isCustom = _settings.RegionMode == "custom" && _selectedRegion.HasValue;
        bool isWin = _settings.RegionMode == "window" && _lockedWindowHandle != IntPtr.Zero;

        ModeFullScreenItem.Header = (isFull ? "✓  " : "    ") + "Full Screen";
        ModeNoTaskbarItem.Header = (isNoBar ? "✓  " : "    ") + "Full Screen without Taskbar";
        ModeRegionItem.Header = (isCustom ? "✓  " : "    ") + "Select Manual";
        ModeWindowItem.Header = (isWin ? "✓  " : "    ") + (isWin ? $"Window: {_lockedWindowTitle}" : "Select Window...");

        ModeCardBtn.BorderBrush = (Brush)new BrushConverter().ConvertFromString("#2563EB")!;
        ModeCardBtn.ToolTip = isNoBar
            ? "Region: Full Screen without Taskbar"
            : isCustom
                ? $"Region: {(int)_selectedRegion!.Value.Width}×{(int)_selectedRegion.Value.Height}"
                : isWin
                    ? $"Window: {_lockedWindowTitle}"
                    : "Region: Full Screen";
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

    private void ToggleFloatingBubble_Click(object sender, RoutedEventArgs e)
    {
        _bubble.ToggleBubble();
    }

    private void UpdateDrawCardVisual(bool open)
    {
        DrawCardBtn.BorderBrush = (Brush)new BrushConverter().ConvertFromString(open ? "#0EA5E9" : "#383A44")!;
        DrawIcon.Stroke = (Brush)new BrushConverter().ConvertFromString(open ? "#0EA5E9" : "#F5F5F7")!;
    }

    private void SyncAllUi()
    {
        var activeBrush = (Brush)new BrushConverter().ConvertFromString("#F5F5F7")!;
        var mutedBrush = (Brush)new BrushConverter().ConvertFromString("#8E8E93")!;
        var accentBorder = (Brush)new BrushConverter().ConvertFromString("#0EA5E9")!;
        var idleBorder = (Brush)new BrushConverter().ConvertFromString("#383A44")!;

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

        SyncRegionUi();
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

        ApplyChip(Cd0Btn, _settings.CountdownSeconds == 0, "Off");
        ApplyChip(Cd3Btn, _settings.CountdownSeconds == 3, "3s");
        ApplyChip(Cd5Btn, _settings.CountdownSeconds == 5, "5s");
        ApplyChip(Cd10Btn, _settings.CountdownSeconds == 10, "10s");

        ApplyChip(ThemeDarkBtn, !_settings.TransparentTheme, "Solid Dark");
        ApplyChip(ThemeGlassBtn, _settings.TransparentTheme, "Transparent Glass");

        ApplyChip(EncAutoBtn, _settings.EncoderPreference == "auto", "Auto");
        ApplyChip(EncNvencBtn, _settings.EncoderPreference == "nvenc", "NVENC");
        ApplyChip(EncQsvBtn, _settings.EncoderPreference == "qsv", "QSV");
        ApplyChip(EncAmfBtn, _settings.EncoderPreference == "amf", "AMF");
        ApplyChip(EncCpuBtn, _settings.EncoderPreference == "cpu", "CPU");

        ApplyChip(Stop0Btn, _settings.AutoStopMinutes == 0, "Off");
        ApplyChip(Stop5Btn, _settings.AutoStopMinutes == 5, "5m");
        ApplyChip(Stop15Btn, _settings.AutoStopMinutes == 15, "15m");
        ApplyChip(Stop30Btn, _settings.AutoStopMinutes == 30, "30m");
        ApplyChip(Stop60Btn, _settings.AutoStopMinutes == 60, "60m");

        ApplyChip(Clean0Btn, _settings.AutoCleanupDays == 0, "Off");
        ApplyChip(Clean7Btn, _settings.AutoCleanupDays == 7, "7d");
        ApplyChip(Clean14Btn, _settings.AutoCleanupDays == 14, "14d");
        ApplyChip(Clean30Btn, _settings.AutoCleanupDays == 30, "30d");

        ApplyChip(OptCursorBtn, _settings.ShowCursor, $"Cursor: {(_settings.ShowCursor ? "ON" : "OFF")}");
        ApplyChip(OptNoiseBtn, _settings.NoiseSuppression, $"Noise Clean: {(_settings.NoiseSuppression ? "ON" : "OFF")}");
        ApplyChip(OptRipplesBtn, _settings.ShowClickRipples, $"Clicks: {(_settings.ShowClickRipples ? "ON" : "OFF")}");
        ApplyChip(OptKeysBtn, _settings.ShowKeystrokes, $"Keys: {(_settings.ShowKeystrokes ? "ON" : "OFF")}");
        ApplyChip(OptSpotlightBtn, _spotlightWindow?.IsVisible == true, _spotlightWindow?.IsVisible == true ? "Spotlight: ON" : "Spotlight");
        ApplyChip(OptPrivacyBtn, _privacyBox?.IsVisible == true, _privacyBox?.IsVisible == true ? "Privacy: ON" : "Privacy Box");
        ApplyChip(OptZoomBtn, _zoomWindow?.IsVisible == true, _zoomWindow?.IsVisible == true ? "Zoom: ON" : "Zoom");
        ApplyChip(OptWebcamBtn, _webcamWindow?.IsVisible == true, _webcamWindow?.IsVisible == true ? "Facecam: ON" : "Facecam");
        ApplyChip(OptAutoMinBtn, _settings.AutoMinimize, $"Auto-Hide: {(_settings.AutoMinimize ? "ON" : "OFF")}");
        ApplyChip(OptAutoToolsBtn, _settings.AutoShowTools, $"Show Bar: {(_settings.AutoShowTools ? "ON" : "OFF")}");
        ApplyChip(OptStartupBtn, _settings.RunAtStartup, $"Startup: {(_settings.RunAtStartup ? "ON" : "OFF")}");

        var ff = GraphicsCaptureEngine.FindFfmpegExecutable();
        if (ff != null)
        {
            var resolved = GraphicsCaptureEngine.ResolveEncoder(_settings.EncoderPreference);
            FfmpegStatusText.Text = $"Encoder: {resolved} Ready (Trim/GIF/Compress/Merge)";
            FfmpegStatusText.Foreground = (Brush)new BrushConverter().ConvertFromString("#22C55E")!;
        }
        else
        {
            FfmpegStatusText.Text = "Encoder: Fallback AVI (add ffmpeg.exe for MP4/Trim/GIF/Compress)";
            FfmpegStatusText.Foreground = (Brush)new BrushConverter().ConvertFromString("#F59E0B")!;
        }
        if (!UpdateRepoBox.IsFocused)
            UpdateRepoBox.Text = _settings.UpdateRepo ?? "";
        if (!FilePrefixBox.IsFocused)
            FilePrefixBox.Text = _settings.FilePrefix ?? "SR_Master";
        if (!WatermarkBox.IsFocused)
            WatermarkBox.Text = _settings.WatermarkText ?? "";

        _tray.UpdateState(_engine.IsRecording, _engine.IsPaused, _settings.RunAtStartup, _lastTimerText);
    }

    private void ApplyChip(Button btn, bool active, string label)
    {
        var idleBg = _settings.TransparentTheme ? "#2CFFFFFF" : "#24262C";
        var idleBd = _settings.TransparentTheme ? "#4DFFFFFF" : "#383A44";
        btn.Content = label;
        btn.Background = (Brush)new BrushConverter().ConvertFromString(active ? "#0EA5E9" : idleBg)!;
        btn.BorderBrush = (Brush)new BrushConverter().ConvertFromString(active ? "#0EA5E9" : idleBd)!;
        btn.Foreground = active ? Brushes.White : (Brush)new BrushConverter().ConvertFromString("#F5F5F7")!;
    }

    private void ApplyThemeInternal()
    {
        bool glass = _settings.TransparentTheme;
        var bc = new BrushConverter();
        RootBarBorder.Background = (Brush)bc.ConvertFromString(glass ? "#6616171C" : "#191A1E")!;
        RootBarBorder.BorderBrush = (Brush)bc.ConvertFromString(glass ? "#55FFFFFF" : "#323238")!;
        VideoListDrawer.Background = (Brush)bc.ConvertFromString(glass ? "#7716171C" : "#141519")!;
        SettingsDrawer.Background = (Brush)bc.ConvertFromString(glass ? "#7716171C" : "#141519")!;
        _floating.ApplyTheme(glass);
        _bubble.ApplyTheme(glass);
        _webcamWindow?.ApplyTheme(glass);
    }

    private void PopulateDeviceCombos()
    {
        _populatingCombos = true;
        try
        {
            MonitorCombo.Items.Clear();
            var monitors = GraphicsCaptureEngine.GetMonitors();
            foreach (var m in monitors) MonitorCombo.Items.Add(m.Label);
            if (monitors.Count > 0)
                MonitorCombo.SelectedIndex = Math.Clamp(_settings.MonitorIndex, 0, monitors.Count - 1);

            MicCombo.Items.Clear();
            var mics = GraphicsCaptureEngine.GetMicrophoneDevices();
            if (mics.Count == 0)
            {
                MicCombo.Items.Add("No microphone detected");
                MicCombo.SelectedIndex = 0;
            }
            else
            {
                foreach (var mic in mics) MicCombo.Items.Add(mic.Name);
                MicCombo.SelectedIndex = Math.Clamp(_settings.MicDeviceIndex, 0, mics.Count - 1);
            }
        }
        finally
        {
            _populatingCombos = false;
        }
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

            int baseBps = _settings.ResolutionHeight switch
            {
                720 => 1_800_000,
                1440 => 4_800_000,
                _ => 3_000_000
            };
            double qMult = _settings.Quality switch
            {
                "small" => 0.58,
                "high" => 1.75,
                _ => 1.0
            };
            double fpsMult = _settings.FrameRate switch
            {
                <= 15 => 0.65,
                <= 24 => 0.85,
                _ => 1.0
            };
            int targetBitrate = Math.Max(900_000, (int)Math.Round(baseBps * qMult * fpsMult));

            var captureBounds = ResolveActiveCaptureBounds();

            var options = new RecordingOptions(
                Width: w,
                Height: h,
                FrameRate: _settings.FrameRate,
                VideoBitrateBps: targetBitrate,
                OutputDirectory: EffectiveOutputDirectory(),
                CaptureSystemAudio: _settings.CaptureSystem,
                CaptureMicrophone: _settings.CaptureMic,
                MicDeviceName: null,
                ShowCursor: _settings.ShowCursor,
                RegionLeft: captureBounds.Left,
                RegionTop: captureBounds.Top,
                RegionWidth: captureBounds.Width,
                RegionHeight: captureBounds.Height,
                MicDeviceIndex: _settings.MicDeviceIndex,
                EncoderPreference: _settings.EncoderPreference,
                NoiseSuppression: _settings.NoiseSuppression,
                TargetWindowHandle: _settings.RegionMode == "window" ? _lockedWindowHandle : IntPtr.Zero,
                FilePrefix: _settings.FilePrefix,
                MaxDurationSeconds: _settings.AutoStopMinutes * 60);

            if (!string.IsNullOrWhiteSpace(_settings.WatermarkText))
            {
                _watermarkWindow ??= new WatermarkOverlayWindow();
                _watermarkWindow.UpdateText(_settings.WatermarkText);
            }
            else
            {
                _watermarkWindow?.Hide();
            }

            TimerText.Text = "00:00";

            if (_settings.CountdownSeconds > 0)
            {
                _countdownCts?.Cancel();
                _countdownCts = new CancellationTokenSource();
                bool go = await CountdownOverlayWindow.RunCountdownAsync(_settings.CountdownSeconds, _countdownCts.Token);
                if (!go) return;
            }

            if (_settings.AutoMinimize)
            {
                WindowState = WindowState.Minimized;
                await Task.Delay(220);
            }

            // Show blue recording boundary around Full Screen, Full Screen without Taskbar, or Custom Region
            _boundary.ShowForRecording(captureBounds);
            _inputFeedback.Configure(_settings.ShowClickRipples, _settings.ShowKeystrokes);

            if (_settings.AutoShowTools)
                _floating.OpenTools();

            await _engine.StartAsync(options);
            UpdateRecordingUi();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Start recording failed", ex);
            _inputFeedback.Configure(false, false);
            _boundary.HideBoundary();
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
        _inputFeedback.Configure(false, false);
        _watermarkWindow?.Hide();
        _boundary.HideBoundary();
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
        PauseBtn.BorderBrush = (Brush)new BrushConverter().ConvertFromString(paused ? "#F59E0B" : "#383A44")!;
        PauseBtn.ToolTip = paused ? "Resume Recording" : "Pause Recording";
        _bubble.UpdateState(rec, paused, rec ? _lastElapsedSeconds : 0);
    }

    // ================ SCREENSHOT & FOLDERS ================

    private void Screenshot_Click(object sender, RoutedEventArgs e) => CaptureCleanScreenshot();

    private void RegionScreenshot_Click(object sender, RoutedEventArgs e) => CaptureRegionScreenshot();

    private void CaptureCleanScreenshot()
    {
        System.Drawing.Rectangle? region = _settings.RegionMode == "fullscreen"
            ? null
            : ResolveActiveCaptureBounds();
        CaptureScreenshotAndCopy(region);
    }

    private void CaptureRegionScreenshot() => _ = CaptureRegionScreenshotAsync();

    private async Task CaptureRegionScreenshotAsync()
    {
        bool wasVisible = IsVisible;
        try
        {
            _boundary.HideBoundary();
            if (wasVisible) Hide();

            var selector = new RegionSelectorWindow("Drag to select screenshot region  ·  Esc to cancel");
            bool? ok = selector.ShowDialog();

            if (ok == true && selector.SelectedPhysicalBounds.HasValue)
            {
                // Allow DWM compositor to clear the selector overlay before reading screen pixels
                await Task.Delay(75);
                var r = selector.SelectedPhysicalBounds.Value;
                var rect = new System.Drawing.Rectangle(
                    (int)Math.Round(r.Left),
                    (int)Math.Round(r.Top),
                    Math.Max(2, (int)Math.Round(r.Width)),
                    Math.Max(2, (int)Math.Round(r.Height)));
                CaptureScreenshotAndCopy(rect);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Region screenshot failed: {ex.Message}", "SR Master", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            if (wasVisible)
            {
                Show();
                Activate();
            }
        }
    }

    private void CaptureScreenshotAndCopy(System.Drawing.Rectangle? region)
    {
        try
        {
            var (path, pngBytes) = GraphicsCaptureEngine.CaptureScreenshotWithBytes(GraphicsCaptureEngine.DefaultScreenshotDirectory, region);
            bool copied = CopyPngToClipboard(pngBytes);
            var fileName = Path.GetFileName(path);
            Title = copied ? $"SR Master · Copied & Saved {fileName}" : $"SR Master · Saved {fileName}";
            _tray.ShowNotice(
                copied ? "Screenshot copied to clipboard" : "Screenshot saved",
                copied ? $"Press Ctrl+V to paste into Photoshop, Paint, or chat. Saved {fileName}" : fileName,
                2400);
            RefreshVideoList();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Screenshot failed: {ex.Message}", "SR Master", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static bool CopyPngToClipboard(byte[] pngBytes)
    {
        if (pngBytes == null || pngBytes.Length == 0) return false;

        try
        {
            using var decodeStream = new MemoryStream(pngBytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = decodeStream;
            bitmap.EndInit();
            bitmap.Freeze();

            var data = new DataObject();
            // Standard DIB / Bitmap format for MS Paint, Word, legacy editors
            data.SetImage(bitmap);
            // Lossless PNG format for Photoshop, GIMP, Figma, browsers, and chat apps
            var pngStream = new MemoryStream(pngBytes, writable: false);
            data.SetData("PNG", pngStream, autoConvert: false);

            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    Clipboard.SetDataObject(data, copy: true);
                    return true;
                }
                catch
                {
                    System.Threading.Thread.Sleep(40);
                }
            }
        }
        catch { }

        return false;
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = EffectiveOutputDirectory();
        Directory.CreateDirectory(dir);
        OpenShell(dir);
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

    private void ToggleStartup_Click(object sender, RoutedEventArgs e) => ToggleStartupInternal();

    private void ToggleStartupInternal()
    {
        _settings.RunAtStartup = !_settings.RunAtStartup;
        StartupManager.SetEnabled(_settings.RunAtStartup);
        SaveSettings();
        SyncAllUi();
    }

    private void ApplyPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string preset) return;
        switch (preset)
        {
            case "tutorial":
                _settings.ResolutionHeight = 1080;
                _settings.FrameRate = 30;
                _settings.Quality = "balanced";
                _settings.CaptureMic = true;
                _settings.CaptureSystem = true;
                _settings.ShowCursor = true;
                _settings.ShowClickRipples = true;
                break;
            case "compact":
                _settings.ResolutionHeight = 720;
                _settings.FrameRate = 24;
                _settings.Quality = "small";
                _settings.CaptureMic = true;
                _settings.CaptureSystem = false;
                break;
            case "silent":
                _settings.ResolutionHeight = 1080;
                _settings.FrameRate = 30;
                _settings.Quality = "balanced";
                _settings.CaptureMic = false;
                _settings.CaptureSystem = false;
                break;
        }
        SaveSettings();
        SyncAllUi();
    }

    private void SetTheme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string t)
        {
            _settings.TransparentTheme = t == "glass";
            SaveSettings();
            ApplyThemeInternal();
            SyncAllUi();
        }
    }

    private void SetCountdown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag && int.TryParse(tag, out int sec))
        {
            _settings.CountdownSeconds = sec;
            SaveSettings();
            SyncAllUi();
        }
    }

    private void MonitorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_populatingCombos || MonitorCombo.SelectedIndex < 0) return;
        _settings.MonitorIndex = MonitorCombo.SelectedIndex;
        SaveSettings();
    }

    private void MicCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_populatingCombos || MicCombo.SelectedIndex < 0) return;
        _settings.MicDeviceIndex = MicCombo.SelectedIndex;
        SaveSettings();
    }

    private void ToggleRipples_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowClickRipples = !_settings.ShowClickRipples;
        SaveSettings();
        if (_engine.IsRecording) _inputFeedback.Configure(_settings.ShowClickRipples, _settings.ShowKeystrokes);
        SyncAllUi();
    }

    private void ToggleKeystrokes_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowKeystrokes = !_settings.ShowKeystrokes;
        SaveSettings();
        if (_engine.IsRecording) _inputFeedback.Configure(_settings.ShowClickRipples, _settings.ShowKeystrokes);
        SyncAllUi();
    }

    private void ToggleWebcam_Click(object sender, RoutedEventArgs e)
    {
        if (_webcamWindow == null)
        {
            _webcamWindow = new WebcamOverlayWindow();
            _webcamWindow.ApplyTheme(_settings.TransparentTheme);
            _webcamWindow.Show();
        }
        else if (_webcamWindow.IsVisible)
        {
            _webcamWindow.Hide();
        }
        else
        {
            _webcamWindow.ApplyTheme(_settings.TransparentTheme);
            _webcamWindow.Show();
        }
        SyncAllUi();
    }

    private void UpdateRepoBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _settings.UpdateRepo = UpdateRepoBox.Text.Trim();
        SaveSettings();
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        _settings.UpdateRepo = UpdateRepoBox.Text.Trim();
        SaveSettings();
        var res = await UpdateChecker.CheckAsync(_settings.UpdateRepo);
        if (res.UpdateAvailable && !string.IsNullOrWhiteSpace(res.ReleaseUrl))
        {
            var go = MessageBox.Show($"{res.Message}\n\nOpen the GitHub Releases page now?", "SR Master Updates", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (go == MessageBoxResult.Yes) OpenShell(res.ReleaseUrl);
        }
        else
        {
            MessageBox.Show(res.Message, "SR Master Updates", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void ExportLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = AppLogger.ExportSnapshot();
            _tray.ShowNotice("Diagnostic log exported", path, 2400);
            OpenShell(Path.GetDirectoryName(path) ?? path);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not export log: {ex.Message}", "SR Master", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SetEncoder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string enc)
        {
            _settings.EncoderPreference = enc;
            SaveSettings();
            SyncAllUi();
        }
    }

    private void SetAutoStop_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag && int.TryParse(tag, out int m))
        {
            _settings.AutoStopMinutes = m;
            SaveSettings();
            SyncAllUi();
        }
    }

    private void SetCleanup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag && int.TryParse(tag, out int d))
        {
            _settings.AutoCleanupDays = d;
            SaveSettings();
            SyncAllUi();
        }
    }

    private void ToggleNoiseSuppression_Click(object sender, RoutedEventArgs e)
    {
        _settings.NoiseSuppression = !_settings.NoiseSuppression;
        SaveSettings();
        SyncAllUi();
    }

    private void TogglePrivacyBox_Click(object sender, RoutedEventArgs e)
    {
        if (_privacyBox == null)
        {
            _privacyBox = new PrivacyBlurBoxWindow();
            _privacyBox.Show();
        }
        else if (_privacyBox.IsVisible)
        {
            _privacyBox.Hide();
        }
        else
        {
            _privacyBox.Show();
        }
        SyncAllUi();
    }

    private void ToggleSpotlight_Click(object sender, RoutedEventArgs e)
    {
        _spotlightWindow ??= new CursorSpotlightWindow();
        if (_spotlightWindow.IsVisible) _spotlightWindow.Disable();
        else _spotlightWindow.Enable();
        SyncAllUi();
    }

    private void ToggleZoom_Click(object sender, RoutedEventArgs e)
    {
        _zoomWindow ??= new QuickZoomWindow();
        if (_zoomWindow.IsVisible) _zoomWindow.Disable();
        else _zoomWindow.Enable();
        SyncAllUi();
    }

    private void FilePrefixBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _settings.FilePrefix = string.IsNullOrWhiteSpace(FilePrefixBox.Text) ? "SR_Master" : FilePrefixBox.Text.Trim();
        SaveSettings();
    }

    private void WatermarkBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _settings.WatermarkText = WatermarkBox.Text.Trim();
        SaveSettings();
        if (_engine.IsRecording)
        {
            if (!string.IsNullOrWhiteSpace(_settings.WatermarkText))
            {
                _watermarkWindow ??= new WatermarkOverlayWindow();
                _watermarkWindow.UpdateText(_settings.WatermarkText);
            }
            else
            {
                _watermarkWindow?.Hide();
            }
        }
    }

    private void PickOutputFolder_Click(object sender, RoutedEventArgs e)
    {
        using var fbd = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Choose where SR Master saves video recordings",
            SelectedPath = EffectiveOutputDirectory()
        };
        if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK && Directory.Exists(fbd.SelectedPath))
        {
            _settings.OutputDirectory = fbd.SelectedPath;
            SaveSettings();
            RefreshVideoList();
            _tray.ShowNotice("Output folder updated", fbd.SelectedPath, 2200);
        }
    }

    private void ScheduleRecording_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Window
        {
            Title = "Schedule Recording",
            Width = 300,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowStyle = WindowStyle.ToolWindow,
            ResizeMode = ResizeMode.NoResize,
            Owner = this,
            Background = new SolidColorBrush(Color.FromRgb(0x16, 0x18, 0x1F)),
            Foreground = Brushes.White
        };
        var p = new StackPanel { Margin = new Thickness(14) };
        p.Children.Add(new TextBlock { Text = "Start recording in how many minutes?", FontSize = 11.5, Margin = new Thickness(0, 0, 0, 8) });
        var box = new TextBox { Text = "5", Background = new SolidColorBrush(Color.FromRgb(0x24, 0x26, 0x2C)), Foreground = Brushes.White, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 10) };
        p.Children.Add(box);
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var goBtn = new Button { Content = "Schedule", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 6, 0), Background = new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9)), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
        var cancelBtn = new Button { Content = "Cancel Timer", Padding = new Thickness(10, 5, 10, 5), Background = new SolidColorBrush(Color.FromRgb(0x2E, 0x30, 0x38)), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
        cancelBtn.Click += (_, _) => { _scheduleCts?.Cancel(); Title = "SR Master"; dlg.Close(); };
        goBtn.Click += (_, _) =>
        {
            if (!double.TryParse(box.Text, out double mins) || mins <= 0) return;
            _scheduleCts?.Cancel();
            _scheduleCts = new CancellationTokenSource();
            var tok = _scheduleCts.Token;
            dlg.Close();
            Title = $"SR Master · Scheduled in {mins:0.#}m";
            _tray.ShowNotice("Recording scheduled", $"Will start in {mins:0.#} minute(s).", 2600);
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMinutes(mins), tok);
                    if (!tok.IsCancellationRequested)
                        await Dispatcher.InvokeAsync(() => RecBtn_Click(this, new RoutedEventArgs()));
                }
                catch { }
            }, tok);
        };
        btnRow.Children.Add(goBtn);
        btnRow.Children.Add(cancelBtn);
        p.Children.Add(btnRow);
        dlg.Content = p;
        dlg.ShowDialog();
    }

    private async void MergeVideos_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select 2 or more MP4 clips to merge (in order)",
            Filter = "MP4 Videos (*.mp4)|*.mp4",
            Multiselect = true,
            InitialDirectory = EffectiveOutputDirectory()
        };
        if (ofd.ShowDialog(this) != true || ofd.FileNames.Length < 2) return;
        Title = "SR Master · Merging clips...";
        var (ok, outPath, err) = await MediaTools.MergeVideosAsync(ofd.FileNames, EffectiveOutputDirectory());
        if (ok)
        {
            Title = $"SR Master · Merged {Path.GetFileName(outPath)}";
            RefreshVideoList();
            MessageBox.Show($"Merged {ofd.FileNames.Length} clips into:\n{Path.GetFileName(outPath)}", "SR Master", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        else
        {
            Title = "SR Master";
            MessageBox.Show($"Merge failed:\n{err}", "SR Master", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RefreshList_Click(object sender, RoutedEventArgs e) => RefreshVideoList();

    private void RefreshVideoList()
    {
        var entries = new List<MediaEntry>();
        ScanDir(EffectiveOutputDirectory(), entries);
        if (!string.Equals(EffectiveOutputDirectory(), GraphicsCaptureEngine.DefaultOutputDirectory, StringComparison.OrdinalIgnoreCase))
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
                Background = (Brush)new BrushConverter().ConvertFromString("#24262C")!,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 2, 0, 2)
            };

            var dock = new DockPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(actions, Dock.Right);

            var openBtn = new Button { Content = "Open", Style = (Style)Resources["ChipBtn"], Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 3, 0), FontSize = 10, Background = (Brush)new BrushConverter().ConvertFromString("#0EA5E9")!, Foreground = Brushes.White, BorderBrush = Brushes.Transparent };
            openBtn.Click += (_, _) => OpenShell(item.FullPath);

            actions.Children.Add(openBtn);
            if (item.Category == "video")
            {
                var editBtn = new Button { Content = "Trim", Style = (Style)Resources["ChipBtn"], Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 3, 0), FontSize = 10, ToolTip = "Quick Trim or Export GIF" };
                editBtn.Click += (_, _) =>
                {
                    var dlg = new MediaEditorDialog(item.FullPath) { Owner = this };
                    dlg.ShowDialog();
                    if (!string.IsNullOrEmpty(dlg.CreatedOutputPath))
                        RefreshVideoList();
                };
                actions.Children.Add(editBtn);
            }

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

            actions.Children.Add(delBtn);
            dock.Children.Add(actions);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = item.Name, FontSize = 10.5, FontWeight = FontWeights.Medium, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 178 });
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
