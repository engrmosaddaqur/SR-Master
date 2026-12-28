using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SRMaster.Overlay;

/// <summary>
/// Android-style solid dark floating HUD bubble for Windows:
/// - 32x32 DIU dark circle with outer glow ring, 4 cardinal dial ticks, sweeping progress arc,
///   and live REC / timer / paused indicator.
/// - Draggable anywhere on screen with snap-to-edge on release.
/// - Keeps a dark solid appearance at idle (slight dim to 85% opacity); wakes to 100% on hover or click.
/// - Double-click: instantly hides bubble, takes clean full screenshot &amp; copies to clipboard, restores after 1s.
/// - Single-click: blooms a 180-degree semicircular 5-icon radial menu with smooth springy open/collapse animations:
///   1. Record / Stop  2. Screenshot (Full / Select Manual card)  3. Open App  4. Draw Tools  5. Hide Bubble.
/// - Applies Win32 WDA_EXCLUDEFROMCAPTURE so the bubble, radial menu, and screenshot card NEVER appear in recordings.
/// </summary>
public sealed class FloatingBubbleController : IDisposable
{
    private const double BubbleSizeDiu = 32.0;
    private const double IdleFadeSeconds = 10.0;
    private static double IdleOpacity = 0.85;
    private const double RadialRadiusDiu = 64.0;
    private const double RadialBtnSizeDiu = 38.0;
    private const double RadialPadDiu = 8.0;

    private static Color GlassBodyColor = Color.FromRgb(0x0E, 0x11, 0x17);
    private static Color GlassRimColor = Color.FromRgb(0x3A, 0x3F, 0x4B);
    private static Color GlassMenuFill = Color.FromRgb(0x16, 0x18, 0x1F);
    private static Color GlassCardFill = Color.FromRgb(0x18, 0x1A, 0x22);
    private static readonly Color AccentBlue = Color.FromRgb(0x0E, 0xA5, 0xE9);
    private static readonly Color AccentSky = Color.FromRgb(0x38, 0xBD, 0xF8);
    private static readonly Color AccentTeal = Color.FromRgb(0x00, 0xC9, 0xA7);
    private static readonly Color RecordRed = Color.FromRgb(0xFF, 0x2D, 0x55);
    private static readonly Color PauseAmber = Color.FromRgb(0xF5, 0x9E, 0x0B);

    private sealed class RadialBtnRef
    {
        public FrameworkElement Element { get; }
        public TranslateTransform Translate { get; }
        public ScaleTransform Scale { get; }
        public RotateTransform Rotate { get; }
        public double OffsetX { get; }
        public double OffsetY { get; }

        public RadialBtnRef(FrameworkElement element, TranslateTransform translate, ScaleTransform scale, RotateTransform rotate, double offsetX, double offsetY)
        {
            Element = element;
            Translate = translate;
            Scale = scale;
            Rotate = rotate;
            OffsetX = offsetX;
            OffsetY = offsetY;
        }
    }

    private readonly Action _onToggleRecord;
    private readonly Action _onFullScreenshot;
    private readonly Action _onRegionScreenshot;
    private readonly Action _onOpenApp;
    private readonly Action _onToggleDrawTools;
    private readonly Func<bool> _isDrawToolsOpen;
    private readonly Action<bool>? _onVisibilityChanged;

    private Window? _bubbleWindow;
    private ScaleTransform? _bubbleScale;
    private BubbleHudCanvas? _hudCanvas;
    private Window? _radialWindow;
    private Window? _shotCardWindow;
    private readonly List<RadialBtnRef> _radialButtons = new();

    private readonly DispatcherTimer _idleFadeTimer;
    private readonly DispatcherTimer _singleClickTimer;
    private readonly DispatcherTimer _restoreTimer;
    private readonly DispatcherTimer _pulseTimer;
    private DispatcherTimer? _menuCloseTimer;

    private bool _isBubbleVisible;
    private bool _menuOpen;
    private bool _menuClosing;
    private bool _menuOpenLeft = true;
    private bool _isDragging;
    private bool _moved;
    private Point _dragStartScreen;
    private double _dragStartLeft;
    private double _dragStartTop;
    private double? _savedLeft;
    private double? _savedTop;
    private DateTime _lastClickUtc = DateTime.MinValue;
    private bool _isRecording;
    private bool _isPaused;
    private long _elapsedSeconds;
    private double _pulsePhase;
    private bool _screenshotPending;

    public bool IsVisible => _isBubbleVisible;

    public void ApplyTheme(bool transparentGlass)
    {
        if (transparentGlass)
        {
            IdleOpacity = 0.30;
            GlassBodyColor = Color.FromArgb(0x48, 0x0E, 0x11, 0x17);
            GlassRimColor = Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF);
            GlassMenuFill = Color.FromArgb(0x88, 0x10, 0x13, 0x1A);
            GlassCardFill = Color.FromArgb(0x99, 0x10, 0x13, 0x1A);
        }
        else
        {
            IdleOpacity = 0.85;
            GlassBodyColor = Color.FromRgb(0x0E, 0x11, 0x17);
            GlassRimColor = Color.FromRgb(0x3A, 0x3F, 0x4B);
            GlassMenuFill = Color.FromRgb(0x16, 0x18, 0x1F);
            GlassCardFill = Color.FromRgb(0x18, 0x1A, 0x22);
        }
        _hudCanvas?.InvalidateVisual();
    }

    public FloatingBubbleController(
        Action onToggleRecord,
        Action onFullScreenshot,
        Action onRegionScreenshot,
        Action onOpenApp,
        Action onToggleDrawTools,
        Func<bool> isDrawToolsOpen,
        Action<bool>? onVisibilityChanged = null)
    {
        _onToggleRecord = onToggleRecord;
        _onFullScreenshot = onFullScreenshot;
        _onRegionScreenshot = onRegionScreenshot;
        _onOpenApp = onOpenApp;
        _onToggleDrawTools = onToggleDrawTools;
        _isDrawToolsOpen = isDrawToolsOpen;
        _onVisibilityChanged = onVisibilityChanged;

        _idleFadeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(IdleFadeSeconds) };
        _idleFadeTimer.Tick += (_, _) =>
        {
            _idleFadeTimer.Stop();
            if (_menuOpen || _isDrawToolsOpen() || _bubbleWindow == null) return;
            AnimateOpacity(_bubbleWindow, _bubbleWindow.Opacity, IdleOpacity, 400);
        };

        _singleClickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        _singleClickTimer.Tick += (_, _) =>
        {
            _singleClickTimer.Stop();
            _lastClickUtc = DateTime.MinValue;
            if (_menuOpen && !_menuClosing) CloseMenu();
            else OpenMenu();
        };

        _restoreTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
        _restoreTimer.Tick += (_, _) =>
        {
            _restoreTimer.Stop();
            _screenshotPending = false;
            ShowBubble();
        };

        _pulseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
        _pulseTimer.Tick += (_, _) =>
        {
            _pulsePhase = (_pulsePhase + 0.035) % 1.0;
            _hudCanvas?.UpdateState(_isRecording, _isPaused, _elapsedSeconds, _pulsePhase);
        };
    }

    public void UpdateState(bool isRecording, bool isPaused, long elapsedSeconds)
    {
        bool stateChanged = isRecording != _isRecording || isPaused != _isPaused;
        _isRecording = isRecording;
        _isPaused = isPaused;
        _elapsedSeconds = elapsedSeconds;

        if (_isRecording && !_isPaused) _pulseTimer.Start();
        else
        {
            _pulseTimer.Stop();
            _pulsePhase = 0;
        }

        _hudCanvas?.UpdateState(_isRecording, _isPaused, _elapsedSeconds, _pulsePhase);

        if (stateChanged && _menuOpen && !_menuClosing)
        {
            CloseMenu(immediate: true);
            OpenMenu();
        }
    }

    public void ShowBubble()
    {
        _restoreTimer.Stop();
        _screenshotPending = false;

        if (_bubbleWindow == null)
            BuildBubbleWindow();

        PositionBubble();
        _bubbleWindow!.BeginAnimation(UIElement.OpacityProperty, null);
        _bubbleWindow.Opacity = 1.0;
        _bubbleWindow.Show();
        _isBubbleVisible = true;
        _hudCanvas?.UpdateState(_isRecording, _isPaused, _elapsedSeconds, _pulsePhase);
        ScheduleIdleFade();
        _onVisibilityChanged?.Invoke(true);
    }

    public void HideBubble()
    {
        _singleClickTimer.Stop();
        _idleFadeTimer.Stop();
        _restoreTimer.Stop();
        CloseMenu(immediate: true);
        _bubbleWindow?.BeginAnimation(UIElement.OpacityProperty, null);
        _bubbleWindow?.Hide();
        _isBubbleVisible = false;
        _onVisibilityChanged?.Invoke(false);
    }

    public void ToggleBubble()
    {
        if (_isBubbleVisible) HideBubble();
        else ShowBubble();
    }

    public void NotifyToolsVisibilityChanged()
    {
        if (_isDrawToolsOpen()) _idleFadeTimer.Stop();
        else ScheduleIdleFade();
    }

    private void ScheduleIdleFade()
    {
        _idleFadeTimer.Stop();
        if (!_isBubbleVisible || _menuOpen || _isDrawToolsOpen()) return;
        _idleFadeTimer.Start();
    }

    private void WakeBubble()
    {
        _idleFadeTimer.Stop();
        if (_bubbleWindow == null) return;
        _bubbleWindow.BeginAnimation(UIElement.OpacityProperty, null);
        _bubbleWindow.Opacity = 1.0;
    }

    private void PositionBubble()
    {
        if (_bubbleWindow == null) return;
        var area = SystemParameters.WorkArea;
        double defaultLeft = area.Right - BubbleSizeDiu - 10;
        double defaultTop = area.Top + 120;
        double left = _savedLeft ?? defaultLeft;
        double top = _savedTop ?? defaultTop;
        _bubbleWindow.Left = Math.Clamp(left, area.Left + 4, area.Right - BubbleSizeDiu - 4);
        _bubbleWindow.Top = Math.Clamp(top, area.Top + 4, area.Bottom - BubbleSizeDiu - 4);
    }

    private void BuildBubbleWindow()
    {
        var win = new Window
        {
            Title = "SR Master Floating Bubble",
            Width = BubbleSizeDiu,
            Height = BubbleSizeDiu,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize
        };

        var scale = new ScaleTransform(1.0, 1.0);
        _bubbleScale = scale;

        var hud = new BubbleHudCanvas
        {
            Width = BubbleSizeDiu,
            Height = BubbleSizeDiu,
            Cursor = Cursors.Hand,
            ToolTip = "Click: Menu · Double-click: Full Screenshot · Drag: Move",
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = scale
        };
        _hudCanvas = hud;

        hud.MouseEnter += (_, _) => WakeBubble();
        hud.MouseLeave += (_, _) => ScheduleIdleFade();

        hud.MouseLeftButtonDown += (_, e) =>
        {
            WakeBubble();
            _isDragging = true;
            _moved = false;
            _dragStartScreen = win.PointToScreen(e.GetPosition(win));
            _dragStartLeft = win.Left;
            _dragStartTop = win.Top;
            hud.CaptureMouse();
            e.Handled = true;
        };

        hud.MouseMove += (_, e) =>
        {
            if (!_isDragging) return;
            var cur = win.PointToScreen(e.GetPosition(win));
            if (Math.Abs(cur.X - _dragStartScreen.X) > 5 || Math.Abs(cur.Y - _dragStartScreen.Y) > 5)
            {
                _moved = true;
                _singleClickTimer.Stop();
                _lastClickUtc = DateTime.MinValue;
            }
            if (!_moved) return;
            var dpi = VisualTreeHelper.GetDpi(win);
            var area = SystemParameters.WorkArea;
            double nl = _dragStartLeft + (cur.X - _dragStartScreen.X) / dpi.DpiScaleX;
            double nt = _dragStartTop + (cur.Y - _dragStartScreen.Y) / dpi.DpiScaleY;
            win.Left = Math.Clamp(nl, area.Left + 4, area.Right - BubbleSizeDiu - 4);
            win.Top = Math.Clamp(nt, area.Top + 4, area.Bottom - BubbleSizeDiu - 4);
            _savedLeft = win.Left;
            _savedTop = win.Top;
            if (_menuOpen) CloseMenu(immediate: true);
        };

        hud.MouseLeftButtonUp += (_, _) =>
        {
            if (!_isDragging) return;
            _isDragging = false;
            hud.ReleaseMouseCapture();

            if (!_moved)
            {
                var now = DateTime.UtcNow;
                if ((now - _lastClickUtc).TotalMilliseconds <= 280)
                {
                    _singleClickTimer.Stop();
                    _lastClickUtc = DateTime.MinValue;
                    StartBubbleScreenshot(selectRegion: false);
                    return;
                }
                _lastClickUtc = now;
                _singleClickTimer.Stop();
                _singleClickTimer.Start();
            }
            else
            {
                // Snap cleanly to nearest left or right work-area edge
                var area = SystemParameters.WorkArea;
                double midX = area.Left + area.Width / 2.0;
                win.Left = (win.Left + BubbleSizeDiu / 2.0 >= midX)
                    ? area.Right - BubbleSizeDiu - 10
                    : area.Left + 10;
                _savedLeft = win.Left;
                _savedTop = win.Top;
            }
            ScheduleIdleFade();
        };

        win.Content = hud;
        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.ExcludeFromCapture(win);
        };

        _bubbleWindow = win;
    }

    private void PulseBubble(double targetScale)
    {
        if (_bubbleScale == null) return;
        var up = new DoubleAnimation(1.0, targetScale, TimeSpan.FromMilliseconds(90))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        up.Completed += (_, _) =>
        {
            var down = new DoubleAnimation(targetScale, 1.0, TimeSpan.FromMilliseconds(150))
            {
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.55 }
            };
            _bubbleScale?.BeginAnimation(ScaleTransform.ScaleXProperty, down);
            _bubbleScale?.BeginAnimation(ScaleTransform.ScaleYProperty, down);
        };
        _bubbleScale.BeginAnimation(ScaleTransform.ScaleXProperty, up);
        _bubbleScale.BeginAnimation(ScaleTransform.ScaleYProperty, up);
    }

    private void StartBubbleScreenshot(bool selectRegion)
    {
        if (_screenshotPending) return;
        _screenshotPending = true;
        _singleClickTimer.Stop();
        _idleFadeTimer.Stop();
        _restoreTimer.Stop();
        if (_bubbleWindow != null)
        {
            _savedLeft = _bubbleWindow.Left;
            _savedTop = _bubbleWindow.Top;
        }
        CloseMenu(immediate: true);
        _bubbleWindow?.Hide();
        _isBubbleVisible = false;

        var delayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(130) };
        delayTimer.Tick += (_, _) =>
        {
            delayTimer.Stop();
            try
            {
                if (selectRegion) _onRegionScreenshot();
                else _onFullScreenshot();
            }
            catch { }
            finally
            {
                _restoreTimer.Stop();
                _restoreTimer.Start();
            }
        };
        delayTimer.Start();
    }

    // ================ 180-DEGREE SEMICIRCULAR 5-ICON RADIAL MENU ================

    private sealed record RadialItem(
        string Tooltip,
        string PathData,
        Color Tint,
        Color BorderColor,
        Color FillColor,
        bool FillGlyph,
        Action OnClick);

    private void OpenMenu()
    {
        if (_bubbleWindow == null) return;
        if (_menuOpen && !_menuClosing) return;
        if (_menuClosing) CloseMenu(immediate: true);

        CloseShotCard(immediate: true);
        _idleFadeTimer.Stop();
        WakeBubble();
        PulseBubble(1.16);

        var area = SystemParameters.WorkArea;
        double bcx = _bubbleWindow.Left + BubbleSizeDiu / 2.0;
        double bcy = _bubbleWindow.Top + BubbleSizeDiu / 2.0;
        bool openLeft = bcx >= (area.Left + area.Width / 2.0);
        _menuOpenLeft = openLeft;

        double winW = RadialRadiusDiu + RadialBtnSizeDiu + RadialPadDiu * 2.0;
        double winH = RadialRadiusDiu * 2.0 + RadialBtnSizeDiu + RadialPadDiu * 2.0;
        double anchorX = openLeft ? winW - RadialBtnSizeDiu / 2.0 - RadialPadDiu : RadialBtnSizeDiu / 2.0 + RadialPadDiu;
        double anchorY = winH / 2.0;

        double targetLeft = Math.Clamp(bcx - anchorX, area.Left + 2, area.Right - winW - 2);
        double targetTop = Math.Clamp(bcy - anchorY, area.Top + 4, area.Bottom - winH - 4);

        bool toolsOn = _isDrawToolsOpen();
        // Exact Android order: Record/Stop -> Screenshot -> Open App -> Draw Tools -> Hide Bubble
        var items = new List<RadialItem>
        {
            new(
                _isRecording ? "Stop Recording" : "Start Recording",
                _isRecording ? "M6,6 L18,6 L18,18 L6,18 Z" : "M12,6 A6,6 0 1,1 11.99,6 Z",
                RecordRed,
                Color.FromArgb(0x99, 0xFF, 0x2D, 0x55),
                GlassMenuFill,
                FillGlyph: true,
                () =>
                {
                    CloseMenu(immediate: true);
                    _onToggleRecord();
                }),
            new(
                "Screenshot (Full / Select Manual)",
                "M4,7 L7.5,7 L9.5,4.5 L14.5,4.5 L16.5,7 L20,7 L20,19 L4,19 Z M12,10 A3,3 0 1,1 12,16 A3,3 0 1,1 12,10",
                AccentSky,
                Color.FromArgb(0x99, 0x38, 0xBD, 0xF8),
                GlassMenuFill,
                FillGlyph: false,
                () =>
                {
                    if (_shotCardWindow != null) CloseShotCard();
                    else ShowShotChoiceCard(openLeft, targetLeft, targetTop, winW, anchorY);
                }),
            new(
                "Open SR Master",
                "M4,11 L12,4 L20,11 M6,10 L6,20 L18,20 L18,10",
                Color.FromRgb(0xF5, 0xF5, 0xF7),
                Color.FromRgb(0x4A, 0x4E, 0x5A),
                GlassMenuFill,
                FillGlyph: false,
                () =>
                {
                    CloseMenu(immediate: true);
                    _onOpenApp();
                }),
            new(
                toolsOn ? "Hide Draw Tools" : "Draw Tools",
                "M4,20 L8,19 L19,8 L16,5 L5,16 Z M13.5,7.5 L16.5,10.5",
                toolsOn ? AccentBlue : AccentTeal,
                toolsOn ? Color.FromRgb(0x0E, 0xA5, 0xE9) : Color.FromRgb(0x00, 0xC9, 0xA7),
                toolsOn ? Color.FromRgb(0x1D, 0x2E, 0x3B) : GlassMenuFill,
                FillGlyph: false,
                () =>
                {
                    CloseMenu();
                    _onToggleDrawTools();
                }),
            new(
                "Hide Bubble",
                "M6,6 L18,18 M18,6 L6,18",
                Color.FromRgb(0xD4, 0xD4, 0xD8),
                Color.FromRgb(0x4A, 0x4E, 0x5A),
                GlassMenuFill,
                FillGlyph: false,
                HideBubble)
        };

        var win = new Window
        {
            Title = "SR Master Bubble Menu",
            Width = winW,
            Height = winH,
            Left = targetLeft,
            Top = targetTop,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize
        };

        var canvas = new Canvas
        {
            Width = winW,
            Height = winH,
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0))
        };
        canvas.MouseLeftButtonDown += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, canvas))
                CloseMenu();
        };

        _radialButtons.Clear();
        double startAngle = openLeft ? 25.0 : -25.0;

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            double deg = openLeft ? (-90.0 - i * 45.0) : (-90.0 + i * 45.0);
            double rad = deg * Math.PI / 180.0;
            double cx = anchorX + RadialRadiusDiu * Math.Cos(rad);
            double cy = anchorY + RadialRadiusDiu * Math.Sin(rad);
            double offX = anchorX - cx;
            double offY = anchorY - cy;

            var translate = new TranslateTransform(offX, offY);
            var scale = new ScaleTransform(0.25, 0.25);
            var rotate = new RotateTransform(startAngle);
            var group = new TransformGroup();
            group.Children.Add(scale);
            group.Children.Add(rotate);
            group.Children.Add(translate);

            var btn = new Border
            {
                Width = RadialBtnSizeDiu,
                Height = RadialBtnSizeDiu,
                CornerRadius = new CornerRadius(RadialBtnSizeDiu / 2.0),
                Background = new SolidColorBrush(item.FillColor),
                BorderBrush = new SolidColorBrush(item.BorderColor),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = item.Tooltip,
                Opacity = 0.0,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = group,
                Child = new Path
                {
                    Data = Geometry.Parse(item.PathData),
                    Width = 16,
                    Height = 16,
                    Stretch = Stretch.Uniform,
                    Fill = item.FillGlyph ? new SolidColorBrush(item.Tint) : Brushes.Transparent,
                    Stroke = item.FillGlyph ? Brushes.Transparent : new SolidColorBrush(item.Tint),
                    StrokeThickness = 1.8,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            var capturedAction = item.OnClick;
            btn.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                capturedAction();
            };

            Canvas.SetLeft(btn, cx - RadialBtnSizeDiu / 2.0);
            Canvas.SetTop(btn, cy - RadialBtnSizeDiu / 2.0);
            canvas.Children.Add(btn);

            var btnRef = new RadialBtnRef(btn, translate, scale, rotate, offX, offY);
            _radialButtons.Add(btnRef);

            // Staggered springy bloom animation matching Android OvershootInterpolator
            var delay = TimeSpan.FromMilliseconds(i * 28.0);
            var dur = TimeSpan.FromMilliseconds(260);
            var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 };

            translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(offX, 0, dur) { BeginTime = delay, EasingFunction = ease });
            translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offY, 0, dur) { BeginTime = delay, EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.25, 1.0, dur) { BeginTime = delay, EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.25, 1.0, dur) { BeginTime = delay, EasingFunction = ease });
            rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(startAngle, 0, dur) { BeginTime = delay, EasingFunction = ease });
            btn.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(200)) { BeginTime = delay });
        }

        win.Content = canvas;
        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.ExcludeFromCapture(win);
        };

        _radialWindow = win;
        _menuOpen = true;
        _menuClosing = false;
        win.Show();
        // Keep the bubble cleanly above the transparent radial menu container
        if (_bubbleWindow != null)
        {
            _bubbleWindow.Topmost = false;
            _bubbleWindow.Topmost = true;
        }
    }

    private void CloseMenu(bool immediate = false)
    {
        _menuCloseTimer?.Stop();
        _menuCloseTimer = null;
        CloseShotCard(immediate: immediate);

        var win = _radialWindow;
        if (win == null)
        {
            _radialButtons.Clear();
            _menuOpen = false;
            _menuClosing = false;
            return;
        }

        if (immediate || _radialButtons.Count == 0)
        {
            _radialButtons.Clear();
            try { win.Close(); } catch { }
            _radialWindow = null;
            _menuOpen = false;
            _menuClosing = false;
            ScheduleIdleFade();
            return;
        }

        if (_menuClosing) return;
        _menuClosing = true;
        PulseBubble(0.88);

        int lastIdx = _radialButtons.Count - 1;
        double endAngle = _menuOpenLeft ? 25.0 : -25.0;
        var easeIn = new QuadraticEase { EasingMode = EasingMode.EaseIn };
        var dur = TimeSpan.FromMilliseconds(190);

        for (int i = 0; i < _radialButtons.Count; i++)
        {
            var btnRef = _radialButtons[i];
            var delay = TimeSpan.FromMilliseconds((lastIdx - i) * 20.0);

            btnRef.Translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(btnRef.OffsetX, dur) { BeginTime = delay, EasingFunction = easeIn });
            btnRef.Translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(btnRef.OffsetY, dur) { BeginTime = delay, EasingFunction = easeIn });
            btnRef.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.25, dur) { BeginTime = delay, EasingFunction = easeIn });
            btnRef.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.25, dur) { BeginTime = delay, EasingFunction = easeIn });
            btnRef.Rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(endAngle, dur) { BeginTime = delay, EasingFunction = easeIn });
            btnRef.Element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, dur) { BeginTime = delay, EasingFunction = easeIn });
        }

        double totalMs = lastIdx * 20.0 + 215.0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(totalMs) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _menuCloseTimer = null;
            _radialButtons.Clear();
            try { win.Close(); } catch { }
            if (ReferenceEquals(_radialWindow, win)) _radialWindow = null;
            _menuOpen = false;
            _menuClosing = false;
            ScheduleIdleFade();
        };
        _menuCloseTimer = timer;
        timer.Start();
    }

    // ================ SCREENSHOT 2-OPTION GLASS CARD (FULL / SELECT MANUAL) ================

    private void ShowShotChoiceCard(bool openLeft, double radialLeft, double radialTop, double radialW, double anchorY)
    {
        CloseShotCard(immediate: true);
        var area = SystemParameters.WorkArea;
        const double cardW = 158.0;

        var win = new Window
        {
            Title = "SR Master Screenshot Options",
            Width = cardW,
            SizeToContent = SizeToContent.Height,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize
        };

        var stack = new StackPanel();
        stack.Children.Add(MakeShotRow(
            "Full Screenshot",
            "M4,7 L7.5,7 L9.5,4.5 L14.5,4.5 L16.5,7 L20,7 L20,19 L4,19 Z M12,10 A3,3 0 1,1 12,16 A3,3 0 1,1 12,10",
            AccentSky,
            () => StartBubbleScreenshot(selectRegion: false)));

        stack.Children.Add(MakeShotRow(
            "Select Manual",
            "M4,8 L4,4 L8,4 M16,4 L20,4 L20,8 M20,16 L20,20 L16,20 M8,20 L4,20 L4,16",
            AccentTeal,
            () => StartBubbleScreenshot(selectRegion: true)));

        var slide = new TranslateTransform(openLeft ? 12 : -12, 0);
        var scale = new ScaleTransform(0.85, 0.85);
        var tGroup = new TransformGroup();
        tGroup.Children.Add(scale);
        tGroup.Children.Add(slide);

        var card = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(GlassCardFill),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(7),
            Opacity = 0.0,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = tGroup,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 2, Opacity = 0.45 },
            Child = stack
        };

        double left = openLeft ? radialLeft - cardW - 6 : radialLeft + radialW + 6;
        win.Left = Math.Clamp(left, area.Left + 8, area.Right - cardW - 8);
        win.Top = Math.Clamp(radialTop + anchorY - 56, area.Top + 12, area.Bottom - 104);

        win.Content = card;
        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.ExcludeFromCapture(win);
        };

        _shotCardWindow = win;
        win.Show();

        var easeOut = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(190);
        card.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = easeOut });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.85, 1.0, dur) { EasingFunction = easeOut });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.85, 1.0, dur) { EasingFunction = easeOut });
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(openLeft ? 12 : -12, 0, dur) { EasingFunction = easeOut });
    }

    private void CloseShotCard(bool immediate = false)
    {
        var win = _shotCardWindow;
        if (win == null) return;
        _shotCardWindow = null;

        if (immediate || win.Content is not FrameworkElement card)
        {
            try { win.Close(); } catch { }
            return;
        }

        var anim = new DoubleAnimation(card.Opacity, 0.0, TimeSpan.FromMilliseconds(130));
        anim.Completed += (_, _) => { try { win.Close(); } catch { } };
        card.BeginAnimation(UIElement.OpacityProperty, anim);
    }

    private static Border MakeShotRow(string label, string iconPath, Color tint, Action onClick)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new Path
        {
            Data = Geometry.Parse(iconPath),
            Width = 15,
            Height = 15,
            Stretch = Stretch.Uniform,
            Stroke = new SolidColorBrush(tint),
            StrokeThickness = 1.7,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        row.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF7)),
            VerticalAlignment = VerticalAlignment.Center
        });

        var border = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromRgb(0x26, 0x28, 0x30)),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, 3),
            Cursor = Cursors.Hand,
            Child = row
        };
        border.MouseEnter += (_, _) => border.Background = new SolidColorBrush(Color.FromRgb(0x34, 0x37, 0x42));
        border.MouseLeave += (_, _) => border.Background = new SolidColorBrush(Color.FromRgb(0x26, 0x28, 0x30));
        border.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return border;
    }

    private static void AnimateOpacity(Window win, double from, double to, double ms)
    {
        var anim = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        win.BeginAnimation(UIElement.OpacityProperty, anim);
    }

    // ================ ANDROID DIGITAL HUD BUBBLE RENDERER ================

    private sealed class BubbleHudCanvas : FrameworkElement
    {
        private bool _isRec;
        private bool _isPaused;
        private long _elapsed;
        private double _pulse;

        public void UpdateState(bool rec, bool paused, long elapsed, double pulse)
        {
            _isRec = rec;
            _isPaused = paused;
            _elapsed = elapsed;
            _pulse = pulse;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            double w = ActualWidth > 0 ? ActualWidth : BubbleSizeDiu;
            double h = ActualHeight > 0 ? ActualHeight : BubbleSizeDiu;
            double cx = w / 2.0;
            double cy = h / 2.0;
            var center = new Point(cx, cy);
            double minDim = Math.Min(w, h);
            double outerR = minDim / 2.0 - 1.5;
            double bodyR = outerR - 1.4;

            var accent = _isRec ? (_isPaused ? PauseAmber : RecordRed) : AccentBlue;
            double wave = 0.5 + 0.5 * Math.Sin(_pulse * Math.PI * 2.0);

            // 1. Subtle outer glow ring
            byte glowAlpha = (byte)(_isRec && !_isPaused ? 65 + 75 * wave : 110);
            var glowPen = new Pen(new SolidColorBrush(Color.FromArgb(glowAlpha, accent.R, accent.G, accent.B)),
                _isRec && !_isPaused ? 1.5 + 0.6 * wave : 1.2);
            dc.DrawEllipse(null, glowPen, center, outerR, outerR);

            // 2. Solid dark body + subtle slate rim
            dc.DrawEllipse(new SolidColorBrush(GlassBodyColor), null, center, bodyR, bodyR);
            dc.DrawEllipse(null, new Pen(new SolidColorBrush(GlassRimColor), 0.8), center, bodyR - 0.6, bodyR - 0.6);

            // 3. 4 minimal cardinal dial ticks
            var tickPen = new Pen(new SolidColorBrush(Color.FromArgb(190, accent.R, accent.G, accent.B)), 1.0)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            double tickOut = bodyR - 1.3;
            double tickIn = bodyR - 3.0;
            for (int i = 0; i < 4; i++)
            {
                double ang = (i * 90.0 - 90.0) * Math.PI / 180.0;
                dc.DrawLine(
                    tickPen,
                    new Point(cx + tickOut * Math.Cos(ang), cy + tickOut * Math.Sin(ang)),
                    new Point(cx + tickIn * Math.Cos(ang), cy + tickIn * Math.Sin(ang)));
            }

            // 4. Sweeping arc bezel
            double arcR = bodyR - 0.5;
            var arcPen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(_isRec ? 235 : 195), accent.R, accent.G, accent.B)), 1.4)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            if (_isRec)
            {
                double sweep = Math.Max(24.0, (_elapsed % 60L) * 6.0);
                DrawArc(dc, arcPen, center, arcR, -90.0, sweep);
            }
            else
            {
                DrawArc(dc, arcPen, center, arcR, -65.0, 110.0);
                DrawArc(dc, arcPen, center, arcR, 115.0, 110.0);
            }

            // 5. Center readout / glyph
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            if (_isRec && _isPaused)
            {
                var amberBrush = new SolidColorBrush(PauseAmber);
                dc.DrawRoundedRectangle(amberBrush, null, new Rect(cx - 4.2, cy - 6.8, 2.8, 7.2), 1.0, 1.0);
                dc.DrawRoundedRectangle(amberBrush, null, new Rect(cx + 1.4, cy - 6.8, 2.8, 7.2), 1.0, 1.0);
                DrawCenteredText(dc, FormatMiniTime(_elapsed), 6.2, Color.FromRgb(0xFD, 0xE6, 0x8A), cx, cy + 5.5, dpi);
            }
            else if (_isRec)
            {
                double dotR = 2.6 + 0.7 * wave;
                dc.DrawEllipse(new SolidColorBrush(RecordRed), null, new Point(cx, cy - 4.5), dotR, dotR);
                dc.DrawEllipse(Brushes.White, null, new Point(cx, cy - 4.5), dotR * 0.42, dotR * 0.42);
                DrawCenteredText(dc, FormatMiniTime(_elapsed), 6.2, Colors.White, cx, cy + 5.5, dpi);
            }
            else
            {
                dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(0x99, 0x0E, 0xA5, 0xE9)), 1.0), center, 7.2, 7.2);
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0x2D, 0x55)), null, new Point(cx, cy - 2.3), 2.8, 2.8);
                DrawCenteredText(dc, "REC", 5.8, Color.FromRgb(0xE0, 0xF2, 0xFE), cx, cy + 5.3, dpi);
            }
        }

        private static string FormatMiniTime(long sec)
        {
            long total = Math.Max(0, sec);
            long m = total / 60;
            long s = total % 60;
            return m >= 100 ? $"{m}m" : $"{m:00}:{s:00}";
        }

        private static void DrawCenteredText(DrawingContext dc, string text, double fontSize, Color color, double cx, double cy, double dpi)
        {
            var ft = new FormattedText(
                text,
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                fontSize,
                new SolidColorBrush(color),
                dpi);
            dc.DrawText(ft, new Point(cx - ft.Width / 2.0, cy - ft.Height / 2.0));
        }

        private static void DrawArc(DrawingContext dc, Pen pen, Point center, double radius, double startDeg, double sweepDeg)
        {
            if (sweepDeg <= 0.1) return;
            double clamped = Math.Min(359.5, sweepDeg);
            double sRad = startDeg * Math.PI / 180.0;
            double eRad = (startDeg + clamped) * Math.PI / 180.0;
            var startPt = new Point(center.X + radius * Math.Cos(sRad), center.Y + radius * Math.Sin(sRad));
            var endPt = new Point(center.X + radius * Math.Cos(eRad), center.Y + radius * Math.Sin(eRad));

            var geom = new StreamGeometry();
            using (var ctx = geom.Open())
            {
                ctx.BeginFigure(startPt, isFilled: false, isClosed: false);
                ctx.ArcTo(endPt, new Size(radius, radius), 0, clamped > 180.0, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
            }
            geom.Freeze();
            dc.DrawGeometry(null, pen, geom);
        }
    }

    public void Dispose()
    {
        _idleFadeTimer.Stop();
        _singleClickTimer.Stop();
        _restoreTimer.Stop();
        _pulseTimer.Stop();
        _menuCloseTimer?.Stop();
        CloseMenu(immediate: true);
        try { _bubbleWindow?.Close(); } catch { }
        _bubbleWindow = null;
        _hudCanvas = null;
    }
}
