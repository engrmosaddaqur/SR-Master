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
/// Manages the Windows slim movable transparent glass drawing toolbar matched 1:1 to Android:
/// - Width 64 DIU, auto-fit Height (zero empty top/bottom padding), draggable by the top grip pill.
/// - Exact 4 tool pairs (Pointer, Pen, HL, Rect, Circle, Arrow, Line, Step Badge) + full-width Blackboard.
/// - Independent per-tool Color ("CLR" pill) and Line Thickness (3 graduated bars + live px readout) glass popups.
/// - Eraser removed; centered full-width Undo directly above Delete/Clear All.
/// - Tappable 10s auto-hide timeline bar (blue = ON, amber = OFF) collapsing into a translucent floating button.
///
/// The Toolbar, Popups, and Floating Button ALL apply Win32 WDA_EXCLUDEFROMCAPTURE so they NEVER
/// appear in recorded videos or screenshots, while live markings on AnnotationOverlayWindow DO appear.
/// </summary>
public sealed class FloatingControlController : IDisposable
{
    private sealed class ToolStyle
    {
        public Color Color { get; set; }
        public double Thickness { get; set; }
        public ToolStyle(Color color, double thickness)
        {
            Color = color;
            Thickness = thickness;
        }
    }

    private const double ToolbarWidthDiu = 48.0; // Exact 0.5 inch at 96 DPI
    private const double AutoHideTrackWidthDiu = 38.0;
    private const double AutoHideSeconds = 10.0;

    private static readonly Color GlassToolbarBg = Color.FromArgb(0x55, 0x16, 0x17, 0x1C);
    private static readonly Color GlassPopupBg = Color.FromArgb(0x66, 0x16, 0x17, 0x1C);
    private static readonly Color GlassPillBg = Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF);
    private static readonly Color GlassPillHover = Color.FromArgb(0x42, 0xFF, 0xFF, 0xFF);
    private static readonly Color GlassPillPress = Color.FromArgb(0x58, 0xFF, 0xFF, 0xFF);
    private static readonly Color GlassBorder = Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF);
    private static readonly Color ActiveBlue = Color.FromRgb(0x0E, 0xA5, 0xE9);
    private static readonly Color AutoHideOffAmber = Color.FromRgb(0xF5, 0x9E, 0x0B);
    private static readonly Color InkLight = Color.FromRgb(0xE4, 0xE4, 0xE7);

    private readonly Action<bool>? _onToolsVisibilityChanged;
    private readonly Dictionary<OverlayTool, ToolStyle> _toolStyles;
    private readonly Dictionary<OverlayTool, Button> _toolButtons = new();
    private readonly List<(Color Color, Border Ring)> _colorSwatches = new();
    private readonly List<(double Size, Border Ring, Ellipse Dot)> _thicknessPresets = new();
    private readonly Rectangle[] _thicknessBarGlyphs = new Rectangle[3];

    private Window? _toolbarWindow;
    private Window? _miniButtonWindow;
    private Window? _colorPopupWindow;
    private Window? _thicknessPopupWindow;
    private AnnotationOverlayWindow? _annotationWindow;

    private readonly DispatcherTimer _autoHideTimer;
    private DateTime _lastActivityUtc = DateTime.UtcNow;
    private bool _autoHideEnabled = true;
    private Border? _autoHideHitArea;
    private Border? _autoHideProgressFill;

    private Button? _boardButton;
    private Button? _undoButton;
    private Button? _clearButton;
    private Button? _colorButton;
    private Border? _colorSwatchInner;
    private Button? _thicknessButton;
    private TextBlock? _thicknessMiniLabel;
    private TextBlock? _colorPopupTitle;
    private TextBlock? _thicknessPopupTitle;
    private Slider? _thicknessSlider;
    private TextBlock? _thicknessValueText;
    private Ellipse? _thicknessLivePreview;

    private bool _isToolsOpen;
    private bool _isAutoHidden;
    private bool _isColorPopupOpen;
    private bool _isThicknessPopupOpen;
    private bool _hasCustomToolbarPos;
    private bool _isDraggingToolbar;
    private bool _isDraggingMini;
    private bool _miniMoved;
    private Point _dragStartScreen;
    private double _dragStartLeft;
    private double _dragStartTop;
    private bool _updatingSlider;

    private OverlayTool _activeTool = OverlayTool.Pointer;
    private OverlayTool _lastStyleTool = OverlayTool.Pen;

    private static readonly double[] ThicknessPresetValues = { 2.0, 4.0, 6.0, 9.0, 12.0 };

    private static readonly Color[] PaletteColors =
    {
        Color.FromRgb(0xFF, 0x3B, 0x4E), // Red
        Color.FromRgb(0xF9, 0x73, 0x16), // Orange
        Color.FromRgb(0xFA, 0xCC, 0x15), // Yellow
        Color.FromRgb(0x22, 0xC5, 0x5E), // Green
        Color.FromRgb(0x00, 0xC9, 0xA7), // Teal
        Color.FromRgb(0x0E, 0xA5, 0xE9), // Blue
        Color.FromRgb(0x7C, 0x5C, 0xFF), // Violet
        Color.FromRgb(0xFF, 0xFF, 0xFF)  // White
    };

    public bool IsToolsOpen => _isToolsOpen;
    public bool IsAutoHidden => _isAutoHidden;

    public FloatingControlController(Action<bool>? onToolsVisibilityChanged = null)
    {
        _onToolsVisibilityChanged = onToolsVisibilityChanged;

        // Independent default color & line thickness for every drawing tool (matched to Android)
        _toolStyles = new Dictionary<OverlayTool, ToolStyle>
        {
            [OverlayTool.Pen]       = new(Color.FromRgb(0xFF, 0x3B, 0x4E), 4.0),  // Red 4px
            [OverlayTool.Highlight] = new(Color.FromRgb(0xFA, 0xCC, 0x15), 8.0),  // Yellow marker
            [OverlayTool.Rect]      = new(Color.FromRgb(0x0E, 0xA5, 0xE9), 3.0),  // Blue 3px
            [OverlayTool.Circle]    = new(Color.FromRgb(0x22, 0xC5, 0x5E), 3.0),  // Green 3px
            [OverlayTool.Arrow]     = new(Color.FromRgb(0xFF, 0x3B, 0x4E), 4.0),  // Red 4px
            [OverlayTool.Line]      = new(Color.FromRgb(0xF9, 0x73, 0x16), 3.0),  // Orange 3px
            [OverlayTool.Step]      = new(Color.FromRgb(0x7C, 0x5C, 0xFF), 5.0),  // Violet badge
            [OverlayTool.Text]      = new(Color.FromRgb(0xFF, 0xFF, 0xFF), 4.0),  // Retained for enum safety
            [OverlayTool.Eraser]    = new(Color.FromRgb(0xA1, 0xA1, 0xAA), 10.0)  // Retained for enum safety
        };

        _autoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _autoHideTimer.Tick += AutoHideTimer_Tick;
    }

    private ToolStyle ActiveStyle
    {
        get
        {
            var key = _activeTool == OverlayTool.Pointer ? _lastStyleTool : _activeTool;
            if (!_toolStyles.TryGetValue(key, out var style))
            {
                style = new ToolStyle(Color.FromRgb(0xFF, 0x3B, 0x4E), 4.0);
                _toolStyles[key] = style;
            }
            return style;
        }
    }

    private OverlayTool StyleToolKey => _activeTool == OverlayTool.Pointer ? _lastStyleTool : _activeTool;

    private static string GetToolDisplayName(OverlayTool tool) => tool switch
    {
        OverlayTool.Pen => "Pen",
        OverlayTool.Highlight => "Highlighter",
        OverlayTool.Rect => "Rectangle",
        OverlayTool.Circle => "Circle",
        OverlayTool.Arrow => "Arrow",
        OverlayTool.Line => "Line",
        OverlayTool.Step => "Step Badge",
        _ => "Pen"
    };

    private void RefreshAutoHideBarStyle()
    {
        if (_autoHideProgressFill != null)
        {
            _autoHideProgressFill.Background = new SolidColorBrush(
                _autoHideEnabled ? ActiveBlue : AutoHideOffAmber);
        }
        if (_autoHideHitArea != null)
        {
            _autoHideHitArea.ToolTip = _autoHideEnabled
                ? "Auto-hide ON (10s) — Click to turn OFF"
                : "Auto-hide OFF — Click to turn ON";
        }
    }

    private void ToggleAutoHide()
    {
        _autoHideEnabled = !_autoHideEnabled;
        RefreshAutoHideBarStyle();
        if (_autoHideEnabled)
        {
            TouchActivity();
            if (_isToolsOpen) _autoHideTimer.Start();
        }
        else
        {
            _autoHideTimer.Stop();
            if (_autoHideProgressFill != null)
                _autoHideProgressFill.Width = AutoHideTrackWidthDiu;
        }
    }

    private void TouchActivity()
    {
        _lastActivityUtc = DateTime.UtcNow;
        if (_autoHideProgressFill != null)
            _autoHideProgressFill.Width = AutoHideTrackWidthDiu;
    }

    private void AutoHideTimer_Tick(object? sender, EventArgs e)
    {
        if (!_isToolsOpen || !_autoHideEnabled)
        {
            _autoHideTimer.Stop();
            return;
        }

        // Pause auto-hide while a color or thickness popup is open so it never disappears mid-edit
        if (_isColorPopupOpen || _isThicknessPopupOpen)
        {
            TouchActivity();
            return;
        }

        double elapsed = (DateTime.UtcNow - _lastActivityUtc).TotalSeconds;
        double remainingRatio = Math.Clamp(1.0 - (elapsed / AutoHideSeconds), 0.0, 1.0);
        if (_autoHideProgressFill != null)
            _autoHideProgressFill.Width = AutoHideTrackWidthDiu * remainingRatio;

        if (elapsed >= AutoHideSeconds)
        {
            AutoHideToFloatingButton();
        }
    }

    public void ToggleTools()
    {
        if (_isToolsOpen) CloseTools();
        else OpenTools();
    }

    public void OpenTools()
    {
        EnsureAnnotationWindow();
        _annotationWindow!.UpdateVirtualBounds();
        _annotationWindow.Show();
        ApplyActiveToolStyle();
        _annotationWindow.SetTool(_activeTool);

        if (_toolbarWindow == null) BuildToolbarWindow();
        _toolbarWindow!.UpdateLayout();
        if (!_hasCustomToolbarPos) PositionToolbarRightCenter();
        else ClampToolbarToWorkArea();

        _miniButtonWindow?.Hide();
        _isAutoHidden = false;
        _toolbarWindow.Opacity = 0.0;
        _toolbarWindow.Show();
        _toolbarWindow.UpdateLayout();
        if (!_hasCustomToolbarPos) PositionToolbarRightCenter();
        else ClampToolbarToWorkArea();
        AnimateWindowOpacity(_toolbarWindow, 0.0, 1.0, 160);

        _isToolsOpen = true;
        UpdateToolButtonHighlights();
        UpdateStyleIndicators();
        UpdateActionButtonStates(_annotationWindow.HasDrawings);
        RefreshAutoHideBarStyle();
        TouchActivity();
        if (_autoHideEnabled) _autoHideTimer.Start();
        else _autoHideTimer.Stop();
        _onToolsVisibilityChanged?.Invoke(true);
    }

    private void AutoHideToFloatingButton()
    {
        _autoHideTimer.Stop();
        HidePopups();
        _isToolsOpen = false;
        _isAutoHidden = true;
        _toolbarWindow?.Hide();

        // Keep existing live markings visible; let clicks pass straight through while collapsed
        _annotationWindow?.SetTool(OverlayTool.Pointer);

        if (_miniButtonWindow == null) BuildMiniButtonWindow();
        PositionMiniButtonBesideToolbarEdge();
        _miniButtonWindow!.Opacity = 0.0;
        _miniButtonWindow.Show();
        AnimateWindowOpacity(_miniButtonWindow, 0.0, 1.0, 180);
        _onToolsVisibilityChanged?.Invoke(false);
    }

    public void CloseTools()
    {
        _autoHideTimer.Stop();
        HidePopups();
        _isToolsOpen = false;
        _isAutoHidden = false;
        _toolbarWindow?.Hide();
        _miniButtonWindow?.Hide();
        if (_annotationWindow != null)
        {
            if (_annotationWindow.IsWhiteboardActive)
                _annotationWindow.ToggleWhiteboard();
            _annotationWindow.SetTool(OverlayTool.Pointer);
            if (!_annotationWindow.HasDrawings)
            {
                _annotationWindow.Hide();
            }
        }
        _onToolsVisibilityChanged?.Invoke(false);
    }

    public void ClearDrawingsAndHide()
    {
        _autoHideTimer.Stop();
        HidePopups();
        _activeTool = OverlayTool.Pointer;
        _annotationWindow?.ClearAll();
        if (_annotationWindow != null && _annotationWindow.IsWhiteboardActive)
            _annotationWindow.ToggleWhiteboard();
        _annotationWindow?.SetTool(OverlayTool.Pointer);
        _annotationWindow?.Hide();
        _toolbarWindow?.Hide();
        _miniButtonWindow?.Hide();
        _isToolsOpen = false;
        _isAutoHidden = false;
        _onToolsVisibilityChanged?.Invoke(false);
    }

    private void EnsureAnnotationWindow()
    {
        if (_annotationWindow != null) return;
        _annotationWindow = new AnnotationOverlayWindow();
        _annotationWindow.ToolChanged += tool =>
        {
            _activeTool = tool;
            if (tool != OverlayTool.Pointer) _lastStyleTool = tool;
            HidePopups();
            ApplyActiveToolStyle();
            UpdateToolButtonHighlights();
            UpdateStyleIndicators();
            TouchActivity();
        };
        _annotationWindow.WhiteboardChanged += _ =>
        {
            HidePopups();
            UpdateToolButtonHighlights();
            TouchActivity();
        };
        _annotationWindow.DrawingsChanged += has =>
        {
            UpdateActionButtonStates(has);
            TouchActivity();
        };
        _annotationWindow.UserInteracted += TouchActivity;
    }

    private void ApplyActiveToolStyle()
    {
        if (_annotationWindow == null) return;
        var st = ActiveStyle;
        _annotationWindow.SetColor(st.Color);
        _annotationWindow.SetThickness(st.Thickness);
    }

    private void SelectTool(OverlayTool tool)
    {
        HidePopups();
        _activeTool = tool;
        if (tool != OverlayTool.Pointer)
            _lastStyleTool = tool;
        ApplyActiveToolStyle();
        _annotationWindow?.SetTool(tool);
        UpdateToolButtonHighlights();
        UpdateStyleIndicators();
        TouchActivity();
    }

    private static void AnimateWindowOpacity(Window win, double from, double to, double ms)
    {
        var anim = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        win.BeginAnimation(UIElement.OpacityProperty, anim);
    }

    // ================ SLIM MOVABLE TRANSPARENT VERTICAL TOOLBAR (MATCHED TO ANDROID) ================

    private void BuildToolbarWindow()
    {
        var win = new Window
        {
            Title = "SR Master Drawing Toolbar",
            Width = ToolbarWidthDiu,
            SizeToContent = SizeToContent.Height,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize
        };

        var outer = new Border
        {
            Width = ToolbarWidthDiu,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(GlassToolbarBg),
            BorderBrush = new SolidColorBrush(GlassBorder),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(2, 3, 2, 4)
        };

        var col = new StackPanel
        {
            Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        // 0. Top drag grip pill (move toolbar anywhere on screen; double-click to dock right)
        var grip = new Border
        {
            Width = 42,
            Height = 12,
            Background = Brushes.Transparent,
            Cursor = Cursors.SizeAll,
            ToolTip = "Drag toolbar (Double-click to dock right)",
            Margin = new Thickness(0, 0, 0, 1),
            Child = new Border
            {
                Width = 22,
                Height = 3.5,
                CornerRadius = new CornerRadius(1.75),
                Background = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        grip.MouseLeftButtonDown += (_, e) =>
        {
            TouchActivity();
            if (e.ClickCount == 2)
            {
                _hasCustomToolbarPos = false;
                PositionToolbarRightCenter();
                HidePopups();
                return;
            }
            _isDraggingToolbar = true;
            _dragStartScreen = win.PointToScreen(e.GetPosition(win));
            _dragStartLeft = win.Left;
            _dragStartTop = win.Top;
            HidePopups();
            grip.CaptureMouse();
        };
        grip.MouseMove += (_, e) =>
        {
            if (!_isDraggingToolbar) return;
            TouchActivity();
            var cur = win.PointToScreen(e.GetPosition(win));
            var dpi = VisualTreeHelper.GetDpi(win);
            win.Left = _dragStartLeft + (cur.X - _dragStartScreen.X) / dpi.DpiScaleX;
            win.Top = _dragStartTop + (cur.Y - _dragStartScreen.Y) / dpi.DpiScaleY;
            _hasCustomToolbarPos = true;
        };
        grip.MouseLeftButtonUp += (_, _) =>
        {
            if (!_isDraggingToolbar) return;
            _isDraggingToolbar = false;
            grip.ReleaseMouseCapture();
            ClampToolbarToWorkArea();
            TouchActivity();
        };
        col.Children.Add(grip);

        // 1. Close (×)
        col.Children.Add(MakeIconBtn("Close Toolbar", "M6,6 L18,18 M18,6 L6,18", CloseTools, 10.5, width: 42, height: 20));

        col.Children.Add(MakeDivider(36));

        // 2. Exact Android 4-pair 2-column tool grid (8 tools)
        _toolButtons.Clear();

        var row1 = MakeToolRow();
        AddToolButton(row1, OverlayTool.Pointer, "Pointer (Pass-through)", "M5,3 L19,11 L12,13 L9,20 Z", fill: true, iconSize: 11);
        AddToolButton(row1, OverlayTool.Pen, "Pen (Own color & thickness)", "M4,20 L8,19 L19,8 L16,5 L5,16 Z M13.5,7.5 L16.5,10.5", iconSize: 11);
        col.Children.Add(row1);

        var row2 = MakeToolRow();
        AddTextToolButton(row2, OverlayTool.Highlight, "Highlighter (Own color & thickness)", "HL", fontSize: 8.5);
        AddToolButton(row2, OverlayTool.Rect, "Rectangle (Shift=Square, own style)", "M5,5 L19,5 L19,19 L5,19 Z", iconSize: 10.5);
        col.Children.Add(row2);

        var row3 = MakeToolRow();
        AddToolButton(row3, OverlayTool.Circle, "Circle (Shift=Circle, own style)", "M12,4 A8,8 0 1,1 11.99,4 Z", iconSize: 10.5);
        AddToolButton(row3, OverlayTool.Arrow, "Arrow (Shift=45°, own style)", "M5,19 L19,5 M11,5 L19,5 L19,13", iconSize: 11);
        col.Children.Add(row3);

        var row4 = MakeToolRow();
        AddToolButton(row4, OverlayTool.Line, "Line (Shift=45°, own style)", "M5,19 L19,5", iconSize: 10.5);
        AddStepToolButton(row4, OverlayTool.Step, "Step Badge 1-2-3 (own color & size)");
        col.Children.Add(row4);

        // 3. Full-width Blackboard toggle (matched to Android)
        _boardButton = MakeIconBtn("Toggle Blackboard (ESC to exit)", "M4,5 L20,5 L20,16 L4,16 Z M8,20 L12,16 L16,20", () =>
        {
            HidePopups();
            _annotationWindow?.ToggleWhiteboard();
            UpdateToolButtonHighlights();
            TouchActivity();
        }, 12, width: 42, height: 22);
        _boardButton.Margin = new Thickness(0, 1, 0, 1);
        col.Children.Add(_boardButton);

        col.Children.Add(MakeDivider(36));

        // 4. Individual Command Color Control ("swatch + CLR" glass pill)
        var colorContent = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _colorSwatchInner = new Border
        {
            Width = 10,
            Height = 10,
            CornerRadius = new CornerRadius(2.5),
            Background = new SolidColorBrush(ActiveStyle.Color),
            BorderBrush = Brushes.White,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 3, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        var colorTag = new TextBlock
        {
            Text = "CLR",
            FontSize = 7.5,
            FontFamily = new FontFamily("Consolas"),
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(InkLight),
            VerticalAlignment = VerticalAlignment.Center
        };
        colorContent.Children.Add(_colorSwatchInner);
        colorContent.Children.Add(colorTag);

        _colorButton = new Button
        {
            Width = 42,
            Height = 24,
            Margin = new Thickness(0, 0, 0, 2),
            Cursor = Cursors.Hand,
            ToolTip = "Pen Color",
            Content = colorContent,
            Template = BuildFlatBtnTemplate(GlassPillBg, GlassPillHover, GlassPillPress, 5)
        };
        _colorButton.Click += (_, _) =>
        {
            TouchActivity();
            ToggleColorPopup(_colorButton);
        };
        col.Children.Add(_colorButton);

        // 5. Individual Command Line Thickness Control (3 graduated bars + live px readout inside glass pill)
        var thickContent = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var barsPanel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 3, 0)
        };
        double[] barHeights = { 1.6, 2.4, 3.2 };
        for (int i = 0; i < 3; i++)
        {
            var bar = new Rectangle
            {
                Width = 10,
                Height = barHeights[i],
                RadiusX = 1.2,
                RadiusY = 1.2,
                Fill = new SolidColorBrush(InkLight),
                Margin = new Thickness(0, 0.8, 0, 0.8)
            };
            _thicknessBarGlyphs[i] = bar;
            barsPanel.Children.Add(bar);
        }
        _thicknessMiniLabel = new TextBlock
        {
            Text = "4",
            FontSize = 8.5,
            FontFamily = new FontFamily("Consolas"),
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(ActiveBlue),
            VerticalAlignment = VerticalAlignment.Center
        };
        thickContent.Children.Add(barsPanel);
        thickContent.Children.Add(_thicknessMiniLabel);

        _thicknessButton = new Button
        {
            Width = 42,
            Height = 24,
            Margin = new Thickness(0, 0, 0, 2),
            Cursor = Cursors.Hand,
            Content = thickContent,
            Template = BuildFlatBtnTemplate(GlassPillBg, GlassPillHover, GlassPillPress, 5)
        };
        _thicknessButton.Click += (_, _) =>
        {
            TouchActivity();
            ToggleThicknessPopup(_thicknessButton);
        };
        col.Children.Add(_thicknessButton);

        col.Children.Add(MakeDivider(36));

        // 6. Centered Undo directly above Delete (Eraser removed to match Android)
        _undoButton = MakeIconBtn("Undo Last Drawing", "M9,14 L4,9 L9,4 M4,9 L15,9 C18,9 20,11 20,14 C20,17 18,19 15,19", () =>
        {
            HidePopups();
            _annotationWindow?.Undo();
            TouchActivity();
        }, 12, width: 42, height: 24);
        col.Children.Add(_undoButton);

        _clearButton = MakeIconBtn("Clear All Markings", "M4,7 L20,7 M9,7 L9,4 L15,4 L15,7 M6,7 L7,20 L17,20 L18,7", () =>
        {
            HidePopups();
            _annotationWindow?.ClearAll();
            TouchActivity();
        }, 11.5, width: 42, height: 22);
        col.Children.Add(_clearButton);

        // 7. Tappable 10s auto-hide timeline bar (click to toggle Auto-Hide ON/OFF)
        var track = new Border
        {
            Width = AutoHideTrackWidthDiu,
            Height = 3.5,
            CornerRadius = new CornerRadius(1.75),
            Background = new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _autoHideProgressFill = new Border
        {
            Width = AutoHideTrackWidthDiu,
            Height = 3.5,
            CornerRadius = new CornerRadius(1.75),
            Background = new SolidColorBrush(_autoHideEnabled ? ActiveBlue : AutoHideOffAmber),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        track.Child = _autoHideProgressFill;

        _autoHideHitArea = new Border
        {
            Width = 42,
            Height = 14,
            Margin = new Thickness(0, 1, 0, 0),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = track
        };
        _autoHideHitArea.MouseLeftButtonDown += (_, _) => ToggleAutoHide();
        RefreshAutoHideBarStyle();
        col.Children.Add(_autoHideHitArea);

        outer.Child = col;
        win.Content = outer;

        win.PreviewMouseMove += (_, _) =>
        {
            if (_autoHideEnabled) TouchActivity();
        };
        win.PreviewMouseDown += (_, e) =>
        {
            if (_autoHideEnabled && !IsInsideAutoHideBar(e.OriginalSource as DependencyObject))
                TouchActivity();
        };

        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.ExcludeFromCapture(win);
            if (!_hasCustomToolbarPos) PositionToolbarRightCenter();
        };

        _toolbarWindow = win;
    }

    private bool IsInsideAutoHideBar(DependencyObject? source)
    {
        while (source != null)
        {
            if (ReferenceEquals(source, _autoHideHitArea)) return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    // ================ AUTO-HIDE TRANSLUCENT FLOATING BUTTON ================

    private void BuildMiniButtonWindow()
    {
        var win = new Window
        {
            Title = "SR Master Draw Tools Button",
            Width = 36,
            Height = 36,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize
        };

        var root = new Grid
        {
            Width = 36,
            Height = 36,
            Cursor = Cursors.Hand,
            ToolTip = "Click to show Drawing Toolbar (Drag to move)"
        };
        root.Children.Add(new Ellipse
        {
            Width = 34,
            Height = 34,
            Fill = new SolidColorBrush(Color.FromArgb(0x36, 0x0E, 0x11, 0x17)),
            Stroke = new SolidColorBrush(Color.FromArgb(0xCC, 0x0E, 0xA5, 0xE9)),
            StrokeThickness = 1.5
        });
        root.Children.Add(new Ellipse
        {
            Width = 28,
            Height = 28,
            Stroke = new SolidColorBrush(Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF)),
            StrokeThickness = 0.8
        });
        root.Children.Add(new Path
        {
            Data = Geometry.Parse("M4,20 L8,19 L19,8 L16,5 L5,16 Z M13.5,7.5 L16.5,10.5"),
            Width = 14,
            Height = 14,
            Stretch = Stretch.Uniform,
            Stroke = new SolidColorBrush(Color.FromRgb(0xE0, 0xF2, 0xFE)),
            StrokeThickness = 1.8,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });

        root.MouseLeftButtonDown += (_, e) =>
        {
            _isDraggingMini = true;
            _miniMoved = false;
            _dragStartScreen = win.PointToScreen(e.GetPosition(win));
            _dragStartLeft = win.Left;
            _dragStartTop = win.Top;
            root.CaptureMouse();
        };
        root.MouseMove += (_, e) =>
        {
            if (!_isDraggingMini) return;
            var cur = win.PointToScreen(e.GetPosition(win));
            if (Math.Abs(cur.X - _dragStartScreen.X) > 4 || Math.Abs(cur.Y - _dragStartScreen.Y) > 4)
                _miniMoved = true;
            if (!_miniMoved) return;
            var dpi = VisualTreeHelper.GetDpi(win);
            win.Left = _dragStartLeft + (cur.X - _dragStartScreen.X) / dpi.DpiScaleX;
            win.Top = _dragStartTop + (cur.Y - _dragStartScreen.Y) / dpi.DpiScaleY;
        };
        root.MouseLeftButtonUp += (_, _) =>
        {
            if (!_isDraggingMini) return;
            _isDraggingMini = false;
            root.ReleaseMouseCapture();
            if (!_miniMoved)
            {
                OpenTools();
            }
        };

        win.Content = root;
        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.ExcludeFromCapture(win);
        };

        _miniButtonWindow = win;
    }

    private double CurrentToolbarHeight =>
        _toolbarWindow != null && _toolbarWindow.ActualHeight > 0 ? _toolbarWindow.ActualHeight : 330.0;

    private void PositionMiniButtonBesideToolbarEdge()
    {
        if (_miniButtonWindow == null) return;
        var area = SystemParameters.WorkArea;
        if (_toolbarWindow != null)
        {
            double midY = _toolbarWindow.Top + CurrentToolbarHeight / 2.0 - 18.0;
            bool onRight = (_toolbarWindow.Left + ToolbarWidthDiu / 2.0) >= (area.Left + area.Width / 2.0);
            _miniButtonWindow.Left = onRight ? area.Right - 42 : area.Left + 6;
            _miniButtonWindow.Top = Math.Clamp(midY, area.Top + 10, area.Bottom - 42);
        }
        else
        {
            _miniButtonWindow.Left = area.Right - 42;
            _miniButtonWindow.Top = area.Top + (area.Height - 36) / 2.0;
        }
    }

    private static StackPanel MakeToolRow() => new()
    {
        Orientation = Orientation.Horizontal,
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(0, 0, 0, 2)
    };

    private static Border MakeDivider(double width = 36) => new()
    {
        Height = 1,
        Width = width,
        Background = new SolidColorBrush(Color.FromRgb(0x32, 0x34, 0x3D)),
        Margin = new Thickness(0, 2, 0, 2)
    };

    private void PositionToolbarRightCenter()
    {
        if (_toolbarWindow == null) return;
        var area = SystemParameters.WorkArea;
        double h = CurrentToolbarHeight;
        _toolbarWindow.Left = area.Right - ToolbarWidthDiu - 6;
        _toolbarWindow.Top = Math.Max(area.Top + 8, area.Top + (area.Height - h) / 2.0);
    }

    private void ClampToolbarToWorkArea()
    {
        if (_toolbarWindow == null) return;
        var area = SystemParameters.WorkArea;
        double h = CurrentToolbarHeight;
        _toolbarWindow.Left = Math.Clamp(_toolbarWindow.Left, area.Left + 2, area.Right - ToolbarWidthDiu - 2);
        _toolbarWindow.Top = Math.Clamp(_toolbarWindow.Top, area.Top + 2, Math.Max(area.Top + 2, area.Bottom - h - 2));
    }

    private void AddToolButton(StackPanel parent, OverlayTool tool, string tooltip, string pathData, bool fill = false, double iconSize = 11)
    {
        var btn = MakeIconBtn(tooltip, pathData, () => SelectTool(tool), iconSize, fill, width: 20, height: 23);
        btn.Margin = new Thickness(0.5, 0, 0.5, 0);
        _toolButtons[tool] = btn;
        parent.Children.Add(btn);
    }

    private void AddTextToolButton(StackPanel parent, OverlayTool tool, string tooltip, string glyph, double fontSize = 8.5)
    {
        var tb = new TextBlock
        {
            Text = glyph,
            FontSize = fontSize,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(InkLight),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var btn = new Button
        {
            Width = 20,
            Height = 23,
            Margin = new Thickness(0.5, 0, 0.5, 0),
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            Content = tb,
            Template = BuildFlatBtnTemplate(Colors.Transparent, GlassPillBg, GlassPillHover, 5)
        };
        btn.Click += (_, _) => SelectTool(tool);
        _toolButtons[tool] = btn;
        parent.Children.Add(btn);
    }

    private void AddStepToolButton(StackPanel parent, OverlayTool tool, string tooltip)
    {
        var grid = new Grid { Width = 13, Height = 13 };
        grid.Children.Add(new Ellipse
        {
            Stroke = new SolidColorBrush(InkLight),
            StrokeThickness = 1.3
        });
        grid.Children.Add(new TextBlock
        {
            Text = "1",
            FontSize = 7.5,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(InkLight),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
        var btn = new Button
        {
            Width = 20,
            Height = 23,
            Margin = new Thickness(0.5, 0, 0.5, 0),
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            Content = grid,
            Template = BuildFlatBtnTemplate(Colors.Transparent, GlassPillBg, GlassPillHover, 5)
        };
        btn.Click += (_, _) => SelectTool(tool);
        _toolButtons[tool] = btn;
        parent.Children.Add(btn);
    }

    private static Button MakeIconBtn(string tooltip, string pathData, Action onClick, double iconSize, bool fill = false, double width = 20, double height = 23)
    {
        var path = new Path
        {
            Data = Geometry.Parse(pathData),
            Width = iconSize,
            Height = iconSize,
            Stretch = Stretch.Uniform,
            Stroke = new SolidColorBrush(InkLight),
            StrokeThickness = fill ? 0.45 : 1.7,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Fill = fill ? new SolidColorBrush(InkLight) : Brushes.Transparent
        };
        var btn = new Button
        {
            Width = width,
            Height = height,
            Margin = new Thickness(0, 1, 0, 1),
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            Content = path,
            Template = BuildFlatBtnTemplate(Colors.Transparent, GlassPillBg, GlassPillHover, 7)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void UpdateToolButtonHighlights()
    {
        foreach (var (tool, btn) in _toolButtons)
        {
            bool active = tool == _activeTool;
            btn.Template = BuildFlatBtnTemplate(
                active ? ActiveBlue : Colors.Transparent,
                active ? Color.FromRgb(0x02, 0x84, 0xC7) : GlassPillBg,
                active ? Color.FromRgb(0x03, 0x69, 0xA1) : GlassPillHover,
                7);
        }

        if (_boardButton != null)
        {
            bool boardOn = _annotationWindow?.IsWhiteboardActive == true;
            _boardButton.Template = BuildFlatBtnTemplate(
                boardOn ? ActiveBlue : Colors.Transparent,
                boardOn ? Color.FromRgb(0x02, 0x84, 0xC7) : GlassPillBg,
                GlassPillHover,
                7);
        }
    }

    private void UpdateActionButtonStates(bool hasDrawings)
    {
        if (_undoButton != null)
        {
            _undoButton.IsEnabled = hasDrawings;
            _undoButton.Opacity = hasDrawings ? 1.0 : 0.35;
        }
        if (_clearButton != null)
        {
            _clearButton.IsEnabled = hasDrawings;
            _clearButton.Opacity = hasDrawings ? 1.0 : 0.35;
        }
    }

    private void UpdateStyleIndicators()
    {
        var toolName = GetToolDisplayName(StyleToolKey);
        var style = ActiveStyle;
        var activeBrush = new SolidColorBrush(ActiveBlue);
        var normalBrush = new SolidColorBrush(InkLight);
        var dimBrush = new SolidColorBrush(Color.FromRgb(0x71, 0x71, 0x7A));

        if (_colorSwatchInner != null)
            _colorSwatchInner.Background = new SolidColorBrush(style.Color);
        if (_colorButton != null)
            _colorButton.ToolTip = $"{toolName} Color";
        if (_colorPopupTitle != null)
            _colorPopupTitle.Text = $"{toolName} Color";

        foreach (var (c, ring) in _colorSwatches)
            ring.BorderBrush = c == style.Color ? activeBrush : Brushes.Transparent;

        int tier = style.Thickness <= 3.0 ? 0 : (style.Thickness <= 7.0 ? 1 : 2);
        for (int i = 0; i < 3; i++)
        {
            if (_thicknessBarGlyphs[i] != null)
                _thicknessBarGlyphs[i].Fill = i == tier ? activeBrush : (i < tier ? normalBrush : dimBrush);
        }

        if (_thicknessMiniLabel != null)
            _thicknessMiniLabel.Text = $"{style.Thickness:0}";
        if (_thicknessButton != null)
            _thicknessButton.ToolTip = $"{toolName} Thickness: {style.Thickness:0} px";
        if (_thicknessPopupTitle != null)
            _thicknessPopupTitle.Text = $"{toolName} Thickness";
        if (_thicknessValueText != null)
            _thicknessValueText.Text = $"{style.Thickness:0} px";

        if (_thicknessLivePreview != null)
        {
            double d = Math.Clamp(style.Thickness, 2.0, 18.0);
            _thicknessLivePreview.Width = d;
            _thicknessLivePreview.Height = d;
            _thicknessLivePreview.Fill = new SolidColorBrush(style.Color);
        }

        if (_thicknessSlider != null && !_updatingSlider)
        {
            _updatingSlider = true;
            _thicknessSlider.Value = Math.Clamp(style.Thickness, _thicknessSlider.Minimum, _thicknessSlider.Maximum);
            _updatingSlider = false;
        }

        foreach (var (size, ring, dot) in _thicknessPresets)
        {
            bool selected = Math.Abs(size - style.Thickness) < 0.5;
            ring.BorderBrush = selected ? activeBrush : new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x42));
            ring.Background = selected
                ? new SolidColorBrush(Color.FromArgb(0x33, 0x0E, 0xA5, 0xE9))
                : Brushes.Transparent;
            dot.Fill = new SolidColorBrush(style.Color);
        }
    }

    // ================ GLASS PER-TOOL COLOR & THICKNESS POPUPS ================

    private void HidePopups()
    {
        HideColorPopup();
        HideThicknessPopup();
    }

    private void PositionPopupBesideAnchor(Window popup, Button anchor, double fallbackWidth, double fallbackHeight)
    {
        var anchorTopLeft = anchor.PointToScreen(new Point(0, 0));
        var dpi = VisualTreeHelper.GetDpi(anchor);
        var area = SystemParameters.WorkArea;
        double ax = anchorTopLeft.X / dpi.DpiScaleX;
        double ay = anchorTopLeft.Y / dpi.DpiScaleY;
        double pw = popup.ActualWidth > 0 ? popup.ActualWidth : fallbackWidth;
        double ph = popup.ActualHeight > 0 ? popup.ActualHeight : fallbackHeight;

        bool placeLeft = ax - pw - 6 >= area.Left + 8;
        double left = placeLeft ? ax - pw - 6 : ax + anchor.ActualWidth + 6;
        popup.Left = Math.Clamp(left, area.Left + 8, Math.Max(area.Left + 8, area.Right - pw - 8));
        popup.Top = Math.Clamp(ay - (ph - anchor.ActualHeight) / 2.0, area.Top + 8, Math.Max(area.Top + 8, area.Bottom - ph - 8));
    }

    private void ToggleColorPopup(Button anchor)
    {
        if (_isColorPopupOpen)
        {
            HideColorPopup();
            return;
        }
        HideThicknessPopup();
        if (_colorPopupWindow == null) BuildColorPopupWindow();

        try
        {
            UpdateStyleIndicators();
            _colorPopupWindow!.Opacity = 0.0;
            _colorPopupWindow.Show();
            _colorPopupWindow.UpdateLayout();
            PositionPopupBesideAnchor(_colorPopupWindow, anchor, 248, 66);
            AnimateWindowOpacity(_colorPopupWindow, 0.0, 1.0, 140);
            _isColorPopupOpen = true;
            TouchActivity();
        }
        catch { }
    }

    private void HideColorPopup()
    {
        _isColorPopupOpen = false;
        _colorPopupWindow?.Hide();
        TouchActivity();
    }

    private void BuildColorPopupWindow()
    {
        var win = new Window
        {
            Title = "SR Master Color Picker",
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize
        };

        var card = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(GlassPopupBg),
            BorderBrush = new SolidColorBrush(GlassBorder),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 8, 9, 8),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 2, Opacity = 0.45 }
        };

        var stack = new StackPanel();
        _colorPopupTitle = new TextBlock
        {
            Text = "Pen Color",
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xA1, 0xA1, 0xAA)),
            Margin = new Thickness(2, 0, 0, 6)
        };
        stack.Children.Add(_colorPopupTitle);

        _colorSwatches.Clear();
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in PaletteColors)
        {
            var captured = c;
            var ring = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                Margin = new Thickness(2, 0, 2, 0),
                Padding = new Thickness(1.5),
                Cursor = Cursors.Hand
            };
            ring.Child = new Ellipse
            {
                Fill = new SolidColorBrush(c),
                Stroke = new SolidColorBrush(Color.FromArgb(0xAA, 0xFF, 0xFF, 0xFF)),
                StrokeThickness = 1
            };
            ring.MouseLeftButtonDown += (_, _) =>
            {
                var st = ActiveStyle;
                st.Color = captured;
                if (_activeTool == OverlayTool.Pointer || _activeTool == OverlayTool.Eraser)
                    SelectTool(_lastStyleTool == OverlayTool.Eraser ? OverlayTool.Pen : _lastStyleTool);
                else
                    ApplyActiveToolStyle();
                UpdateStyleIndicators();
                HideColorPopup();
            };
            _colorSwatches.Add((c, ring));
            row.Children.Add(ring);
        }

        stack.Children.Add(row);
        card.Child = stack;
        win.Content = card;

        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.ExcludeFromCapture(win);
        };

        _colorPopupWindow = win;
    }

    private void ToggleThicknessPopup(Button anchor)
    {
        if (_isThicknessPopupOpen)
        {
            HideThicknessPopup();
            return;
        }
        HideColorPopup();
        if (_thicknessPopupWindow == null) BuildThicknessPopupWindow();

        try
        {
            UpdateStyleIndicators();
            _thicknessPopupWindow!.Opacity = 0.0;
            _thicknessPopupWindow.Show();
            _thicknessPopupWindow.UpdateLayout();
            PositionPopupBesideAnchor(_thicknessPopupWindow, anchor, 218, 102);
            AnimateWindowOpacity(_thicknessPopupWindow, 0.0, 1.0, 140);
            _isThicknessPopupOpen = true;
            TouchActivity();
        }
        catch { }
    }

    private void HideThicknessPopup()
    {
        _isThicknessPopupOpen = false;
        _thicknessPopupWindow?.Hide();
        TouchActivity();
    }

    private void BuildThicknessPopupWindow()
    {
        var win = new Window
        {
            Title = "SR Master Line Thickness",
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize
        };

        var card = new Border
        {
            Width = 218,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(GlassPopupBg),
            BorderBrush = new SolidColorBrush(GlassBorder),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 10, 12, 10),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 2, Opacity = 0.45 }
        };

        var stack = new StackPanel();

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        _thicknessPopupTitle = new TextBlock
        {
            Text = "Pen Thickness",
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xD4, 0xD4, 0xD8)),
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(_thicknessPopupTitle, Dock.Left);
        header.Children.Add(_thicknessPopupTitle);

        var rightInfo = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        var previewSlot = new Grid { Width = 22, Height = 22, Margin = new Thickness(0, 0, 6, 0) };
        _thicknessLivePreview = new Ellipse
        {
            Width = 4,
            Height = 4,
            Fill = new SolidColorBrush(ActiveStyle.Color),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        previewSlot.Children.Add(_thicknessLivePreview);
        rightInfo.Children.Add(previewSlot);

        _thicknessValueText = new TextBlock
        {
            Text = "4 px",
            FontSize = 11.5,
            FontFamily = new FontFamily("Consolas"),
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(ActiveBlue),
            VerticalAlignment = VerticalAlignment.Center
        };
        rightInfo.Children.Add(_thicknessValueText);
        header.Children.Add(rightInfo);
        stack.Children.Add(header);

        _thicknessPresets.Clear();
        var presetsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8)
        };
        foreach (var size in ThicknessPresetValues)
        {
            var captured = size;
            var dot = new Ellipse
            {
                Width = Math.Clamp(size + 1.5, 4, 15),
                Height = Math.Clamp(size + 1.5, 4, 15),
                Fill = new SolidColorBrush(ActiveStyle.Color),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var ring = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(15),
                BorderThickness = new Thickness(2),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x42)),
                Margin = new Thickness(3, 0, 3, 0),
                Cursor = Cursors.Hand,
                ToolTip = $"{size:0} px",
                Child = dot
            };
            ring.MouseLeftButtonDown += (_, _) =>
            {
                SetThicknessForActiveTool(captured);
                TouchActivity();
            };
            _thicknessPresets.Add((size, ring, dot));
            presetsRow.Children.Add(ring);
        }
        stack.Children.Add(presetsRow);

        _thicknessSlider = new Slider
        {
            Minimum = 2,
            Maximum = 16,
            Value = 4,
            IsSnapToTickEnabled = true,
            TickFrequency = 1,
            SmallChange = 1,
            LargeChange = 2,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center
        };
        _thicknessSlider.ValueChanged += (_, e) =>
        {
            if (_updatingSlider) return;
            SetThicknessForActiveTool(Math.Round(e.NewValue));
            TouchActivity();
        };
        stack.Children.Add(_thicknessSlider);

        card.Child = stack;
        win.Content = card;

        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.ExcludeFromCapture(win);
        };

        _thicknessPopupWindow = win;
    }

    private void SetThicknessForActiveTool(double px)
    {
        var st = ActiveStyle;
        st.Thickness = Math.Clamp(px, 1.0, 20.0);
        ApplyActiveToolStyle();
        UpdateStyleIndicators();
    }

    private static ControlTemplate BuildFlatBtnTemplate(Color normal, Color hover, Color pressed, double radius)
    {
        var template = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border), "bd");
        bd.SetValue(Border.BackgroundProperty, new SolidColorBrush(normal));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
        bd.AppendChild(content);
        template.VisualTree = bd;

        var hoverTr = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTr.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(hover), "bd"));
        template.Triggers.Add(hoverTr);

        var pressTr = new Trigger { Property = Button.IsPressedProperty, Value = true };
        pressTr.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(pressed), "bd"));
        template.Triggers.Add(pressTr);

        return template;
    }

    public void Dispose()
    {
        _autoHideTimer.Stop();
        try { _thicknessPopupWindow?.Close(); } catch { }
        try { _colorPopupWindow?.Close(); } catch { }
        try { _miniButtonWindow?.Close(); } catch { }
        try { _toolbarWindow?.Close(); } catch { }
        try { _annotationWindow?.Close(); } catch { }
        _thicknessPopupWindow = null;
        _colorPopupWindow = null;
        _miniButtonWindow = null;
        _toolbarWindow = null;
        _annotationWindow = null;
    }
}
