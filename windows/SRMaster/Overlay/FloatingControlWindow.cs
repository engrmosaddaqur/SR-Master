using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SRMaster.Overlay;

/// <summary>
/// Manages the Windows draggable drawing toolbar sized to EXACTLY 0.5" x 3" (48 x 288 DIU at 96 DPI):
/// - All drawing tools fit cleanly inside 48 x 288 with zero scroll needed (2-col tool grid + full-width utility pills).
/// - Independent PER-TOOL Color and Line Thickness controls (each command remembers its own color &amp; thickness).
/// - Auto-Hide Mode: after 10 seconds of inactivity the toolbar automatically collapses into a compact
///   floating digital Draw-Tools button; click the floating button to restore the toolbar instantly.
///
/// The Toolbar, Popups, and Floating Draw-Tools Button ALL apply Win32 WDA_EXCLUDEFROMCAPTURE so they
/// NEVER appear in recorded videos or screenshots, while live markings on AnnotationOverlayWindow DO appear.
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

    private const double ToolbarWidthDiu = 48.0;   // 0.5 inch * 96 DIU/in
    private const double ToolbarHeightDiu = 288.0; // 3.0 inch * 96 DIU/in
    private const double AutoHideSeconds = 10.0;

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

        // Independent default color & line thickness for EVERY individual drawing command
        _toolStyles = new Dictionary<OverlayTool, ToolStyle>
        {
            [OverlayTool.Pen]       = new(Color.FromRgb(0xFF, 0x3B, 0x4E), 4.0),  // Red 4px
            [OverlayTool.Highlight] = new(Color.FromRgb(0xFA, 0xCC, 0x15), 8.0),  // Yellow marker
            [OverlayTool.Rect]      = new(Color.FromRgb(0x0E, 0xA5, 0xE9), 3.0),  // Blue 3px
            [OverlayTool.Circle]    = new(Color.FromRgb(0x22, 0xC5, 0x5E), 3.0),  // Green 3px
            [OverlayTool.Arrow]     = new(Color.FromRgb(0xFF, 0x3B, 0x4E), 4.0),  // Red 4px
            [OverlayTool.Line]      = new(Color.FromRgb(0xF9, 0x73, 0x16), 3.0),  // Orange 3px
            [OverlayTool.Text]      = new(Color.FromRgb(0xFF, 0xFF, 0xFF), 4.0),  // White text
            [OverlayTool.Step]      = new(Color.FromRgb(0x7C, 0x5C, 0xFF), 5.0),  // Violet badge
            [OverlayTool.Eraser]    = new(Color.FromRgb(0xA1, 0xA1, 0xAA), 10.0)  // Eraser size 10px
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
        OverlayTool.Text => "Text",
        OverlayTool.Step => "Step Badge",
        OverlayTool.Eraser => "Eraser",
        _ => "Pen"
    };

    private void TouchActivity()
    {
        _lastActivityUtc = DateTime.UtcNow;
        if (_autoHideProgressFill != null)
            _autoHideProgressFill.Width = 40.0;
    }

    private void AutoHideTimer_Tick(object? sender, EventArgs e)
    {
        if (!_isToolsOpen)
        {
            _autoHideTimer.Stop();
            return;
        }

        // Pause auto-hide while a color or thickness popup is open so it never disappears mid-edit
        if (_isColorPopupOpen || _isThicknessPopupOpen)
        {
            _lastActivityUtc = DateTime.UtcNow;
            if (_autoHideProgressFill != null) _autoHideProgressFill.Width = 40.0;
            return;
        }

        double elapsed = (DateTime.UtcNow - _lastActivityUtc).TotalSeconds;
        double remainingRatio = Math.Clamp(1.0 - (elapsed / AutoHideSeconds), 0.0, 1.0);
        if (_autoHideProgressFill != null)
            _autoHideProgressFill.Width = 40.0 * remainingRatio;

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
        if (!_hasCustomToolbarPos) PositionToolbarRightCenter();
        else ClampToolbarToWorkArea();

        _miniButtonWindow?.Hide();
        _isAutoHidden = false;
        _toolbarWindow!.Show();

        _isToolsOpen = true;
        UpdateToolButtonHighlights();
        UpdateStyleIndicators();
        UpdateActionButtonStates(_annotationWindow.HasDrawings);
        TouchActivity();
        _autoHideTimer.Start();
        _onToolsVisibilityChanged?.Invoke(true);
    }

    private void AutoHideToFloatingButton()
    {
        _autoHideTimer.Stop();
        HidePopups();
        _isToolsOpen = false;
        _isAutoHidden = true;
        _toolbarWindow?.Hide();

        // Keep existing live markings visible, just pass clicks through while collapsed
        if (_annotationWindow != null)
        {
            _annotationWindow.SetTool(OverlayTool.Pointer);
        }

        if (_miniButtonWindow == null) BuildMiniButtonWindow();
        PositionMiniButtonBesideToolbarEdge();
        _miniButtonWindow!.Show();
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

    // ================ EXACT 0.5" x 3" (48 x 288 DIU) VERTICAL DRAWING TOOLBAR ================

    private void BuildToolbarWindow()
    {
        var win = new Window
        {
            Title = "SR Master Drawing Toolbar",
            Width = ToolbarWidthDiu,
            Height = ToolbarHeightDiu,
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
            Height = ToolbarHeightDiu,
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x16, 0x17, 0x1C)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0x3A, 0x45)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(1, 2, 1, 2)
        };

        var col = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center };

        // 0. Drag Grip Handle (height: 9 + 1 = 10px)
        var grip = new Border
        {
            Width = 40,
            Height = 9,
            Background = Brushes.Transparent,
            Cursor = Cursors.SizeAll,
            ToolTip = "Drag toolbar (Double-click to dock right)",
            Margin = new Thickness(0, 0, 0, 1)
        };
        var gripDots = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        for (int i = 0; i < 3; i++)
        {
            gripDots.Children.Add(new Ellipse
            {
                Width = 3,
                Height = 3,
                Fill = new SolidColorBrush(Color.FromRgb(0x71, 0x71, 0x7A)),
                Margin = new Thickness(1.5, 0, 1.5, 0)
            });
        }
        grip.Child = gripDots;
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

        // 1. Close (×) button (full width: 42 x 18 + margin 2 = 20px)
        col.Children.Add(MakeIconBtn("Close Toolbar", "M6,6 L18,18 M18,6 L6,18", CloseTools, 10, width: 42, height: 18));

        col.Children.Add(MakeDivider());

        // 2-11. Drawing Tools in crisp 2-column grid (5 rows x 26px = 130px)
        _toolButtons.Clear();
        var row1 = MakeToolRow();
        AddToolButton(row1, OverlayTool.Pointer, "Pointer (Pass-through)", "M5,3 L19,11 L12,13 L9,20 Z", fill: true, iconSize: 11);
        AddToolButton(row1, OverlayTool.Pen, "Pen (Own color & thickness)", "M4,20 L8,19 L19,8 L16,5 L5,16 Z M13.5,7.5 L16.5,10.5", iconSize: 11.5);
        col.Children.Add(row1);

        var row2 = MakeToolRow();
        AddToolButton(row2, OverlayTool.Highlight, "Highlighter (Own color & thickness)", "M15,4 L20,9 L11,18 L6,18 L6,13 Z M4,20 L13,20", iconSize: 11.5);
        AddToolButton(row2, OverlayTool.Rect, "Rectangle (Shift=Square, own style)", "M5,5 L19,5 L19,19 L5,19 Z", iconSize: 11);
        col.Children.Add(row2);

        var row3 = MakeToolRow();
        AddToolButton(row3, OverlayTool.Circle, "Circle (Shift=Circle, own style)", "M12,4 A8,8 0 1,1 11.99,4 Z", iconSize: 11);
        AddToolButton(row3, OverlayTool.Arrow, "Arrow (Shift=45°, own style)", "M5,19 L19,5 M11,5 L19,5 L19,13", iconSize: 11.5);
        col.Children.Add(row3);

        var row4 = MakeToolRow();
        AddToolButton(row4, OverlayTool.Line, "Line (Shift=45°, own style)", "M5,19 L19,5", iconSize: 11);
        AddTextToolButton(row4, OverlayTool.Text, "Text (Enter=Save, own color & size)", "T");
        col.Children.Add(row4);

        var row5 = MakeToolRow();
        AddStepToolButton(row5, OverlayTool.Step, "Step Badge 1-2-3 (own color & size)");
        _boardButton = MakeIconBtn("Toggle Blackboard (ESC to exit)", "M4,5 L20,5 L20,16 L4,16 Z M8,20 L12,16 L16,20", () =>
        {
            HidePopups();
            _annotationWindow?.ToggleWhiteboard();
            UpdateToolButtonHighlights();
            TouchActivity();
        }, 11.5, width: 21, height: 24);
        _boardButton.Margin = new Thickness(0.5, 1, 0.5, 1);
        row5.Children.Add(_boardButton);
        col.Children.Add(row5);

        col.Children.Add(MakeDivider());

        // 12. Individual Command Color Control (full width: 42 x 23 + margin 2 = 25px)
        _colorSwatchInner = new Border
        {
            Width = 14,
            Height = 14,
            CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(ActiveStyle.Color),
            BorderBrush = Brushes.White,
            BorderThickness = new Thickness(1.2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _colorButton = new Button
        {
            Width = 42,
            Height = 23,
            Margin = new Thickness(0, 1, 0, 1),
            Cursor = Cursors.Hand,
            ToolTip = "Pen Color",
            Content = _colorSwatchInner,
            Template = BuildFlatBtnTemplate(Colors.Transparent, Color.FromRgb(0x2E, 0x2E, 0x35), Color.FromRgb(0x3A, 0x3A, 0x42), 5)
        };
        _colorButton.Click += (_, _) =>
        {
            TouchActivity();
            ToggleColorPopup(_colorButton);
        };
        col.Children.Add(_colorButton);

        // 13. Individual Command Line Thickness Control (full width: 42 x 23 + margin 2 = 25px)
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
        double[] barHeights = { 1.3, 2.2, 3.2 };
        for (int i = 0; i < 3; i++)
        {
            var bar = new Rectangle
            {
                Width = 11,
                Height = barHeights[i],
                RadiusX = barHeights[i] / 2.0,
                RadiusY = barHeights[i] / 2.0,
                Fill = new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xF0)),
                Margin = new Thickness(0, 1, 0, 1)
            };
            _thicknessBarGlyphs[i] = bar;
            barsPanel.Children.Add(bar);
        }
        _thicknessMiniLabel = new TextBlock
        {
            Text = "4",
            FontSize = 9.5,
            FontFamily = new FontFamily("Consolas"),
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9)),
            VerticalAlignment = VerticalAlignment.Center
        };
        thickContent.Children.Add(barsPanel);
        thickContent.Children.Add(_thicknessMiniLabel);

        _thicknessButton = new Button
        {
            Width = 42,
            Height = 23,
            Margin = new Thickness(0, 1, 0, 1),
            Cursor = Cursors.Hand,
            Content = thickContent,
            Template = BuildFlatBtnTemplate(Colors.Transparent, Color.FromRgb(0x2E, 0x2E, 0x35), Color.FromRgb(0x3A, 0x3A, 0x42), 5)
        };
        _thicknessButton.Click += (_, _) =>
        {
            TouchActivity();
            ToggleThicknessPopup(_thicknessButton);
        };
        col.Children.Add(_thicknessButton);

        col.Children.Add(MakeDivider());

        // 14-15. Eraser & Undo (2-column row: 26px)
        var rowUtil = MakeToolRow();
        AddToolButton(rowUtil, OverlayTool.Eraser, "Eraser (own brush size)", "M16,4 L20,8 L11,17 L7,17 L4,14 Z M7,17 L19,17", iconSize: 11);
        _undoButton = MakeIconBtn("Undo Last Drawing", "M9,14 L4,9 L9,4 M4,9 L15,9 C18,9 20,11 20,14 C20,17 18,19 15,19", () =>
        {
            HidePopups();
            _annotationWindow?.Undo();
            TouchActivity();
        }, 11, width: 21, height: 24);
        _undoButton.Margin = new Thickness(0.5, 1, 0.5, 1);
        rowUtil.Children.Add(_undoButton);
        col.Children.Add(rowUtil);

        // 16. Clear All (Trash) (full width: 42 x 19 + margin 2 = 21px)
        _clearButton = MakeIconBtn("Clear All Markings", "M4,7 L20,7 M9,7 L9,4 L15,4 L15,7 M6,7 L7,20 L17,20 L18,7", () =>
        {
            HidePopups();
            _annotationWindow?.ClearAll();
            TouchActivity();
        }, 11, width: 42, height: 19);
        col.Children.Add(_clearButton);

        // 17. Subtle 10s auto-hide progress indicator line (height: 2 + margin 2 = 4px)
        var track = new Border
        {
            Width = 40,
            Height = 2,
            CornerRadius = new CornerRadius(1),
            Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
            Margin = new Thickness(0, 2, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _autoHideProgressFill = new Border
        {
            Width = 40,
            Height = 2,
            CornerRadius = new CornerRadius(1),
            Background = new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9)),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        track.Child = _autoHideProgressFill;
        col.Children.Add(track);

        outer.Child = col;
        win.Content = outer;

        win.PreviewMouseMove += (_, _) => TouchActivity();
        win.PreviewMouseDown += (_, _) => TouchActivity();

        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.ExcludeFromCapture(win);
            if (!_hasCustomToolbarPos) PositionToolbarRightCenter();
        };

        _toolbarWindow = win;
    }

    // ================ AUTO-HIDE FLOATING DRAW TOOLS BUTTON ================

    private void BuildMiniButtonWindow()
    {
        var win = new Window
        {
            Title = "SR Master Draw Tools Button",
            Width = 40,
            Height = 40,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize
        };

        var root = new Grid { Width = 40, Height = 40, Cursor = Cursors.Hand, ToolTip = "Click to show Drawing Toolbar (Drag to move)" };
        root.Children.Add(new Ellipse
        {
            Width = 38,
            Height = 38,
            Fill = new SolidColorBrush(Color.FromArgb(0xEE, 0x10, 0x13, 0x1A)),
            Stroke = new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9)),
            StrokeThickness = 1.8
        });
        root.Children.Add(new Ellipse
        {
            Width = 30,
            Height = 30,
            Stroke = new SolidColorBrush(Color.FromArgb(0x40, 0x38, 0xBD, 0xF8)),
            StrokeThickness = 1
        });
        root.Children.Add(new Path
        {
            Data = Geometry.Parse("M4,20 L8,19 L19,8 L16,5 L5,16 Z M13.5,7.5 L16.5,10.5"),
            Width = 15,
            Height = 15,
            Stretch = Stretch.Uniform,
            Stroke = new SolidColorBrush(Color.FromRgb(0xE0, 0xF2, 0xFE)),
            StrokeThickness = 1.9,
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

    private void PositionMiniButtonBesideToolbarEdge()
    {
        if (_miniButtonWindow == null) return;
        var area = SystemParameters.WorkArea;
        if (_toolbarWindow != null)
        {
            double midY = _toolbarWindow.Top + ToolbarHeightDiu / 2.0 - 20.0;
            bool onRight = (_toolbarWindow.Left + ToolbarWidthDiu / 2.0) >= (area.Left + area.Width / 2.0);
            _miniButtonWindow.Left = onRight ? area.Right - 46 : area.Left + 6;
            _miniButtonWindow.Top = Math.Clamp(midY, area.Top + 10, area.Bottom - 46);
        }
        else
        {
            _miniButtonWindow.Left = area.Right - 46;
            _miniButtonWindow.Top = area.Top + (area.Height - 40) / 2.0;
        }
    }

    private static StackPanel MakeToolRow() => new()
    {
        Orientation = Orientation.Horizontal,
        HorizontalAlignment = HorizontalAlignment.Center
    };

    private static Border MakeDivider() => new()
    {
        Height = 1,
        Width = 34,
        Background = new SolidColorBrush(Color.FromRgb(0x32, 0x34, 0x3D)),
        Margin = new Thickness(0, 2, 0, 2)
    };

    private void PositionToolbarRightCenter()
    {
        if (_toolbarWindow == null) return;
        var area = SystemParameters.WorkArea;
        _toolbarWindow.Left = area.Right - ToolbarWidthDiu - 6;
        _toolbarWindow.Top = Math.Max(area.Top + 8, area.Top + (area.Height - ToolbarHeightDiu) / 2.0);
    }

    private void ClampToolbarToWorkArea()
    {
        if (_toolbarWindow == null) return;
        var area = SystemParameters.WorkArea;
        _toolbarWindow.Left = Math.Clamp(_toolbarWindow.Left, area.Left + 2, area.Right - ToolbarWidthDiu - 2);
        _toolbarWindow.Top = Math.Clamp(_toolbarWindow.Top, area.Top + 2, area.Bottom - ToolbarHeightDiu - 2);
    }

    private void AddToolButton(StackPanel parent, OverlayTool tool, string tooltip, string pathData, bool fill = false, double iconSize = 11.5)
    {
        var btn = MakeIconBtn(tooltip, pathData, () => SelectTool(tool), iconSize, fill, width: 21, height: 24);
        btn.Margin = new Thickness(0.5, 1, 0.5, 1);
        _toolButtons[tool] = btn;
        parent.Children.Add(btn);
    }

    private void AddTextToolButton(StackPanel parent, OverlayTool tool, string tooltip, string glyph)
    {
        var tb = new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Georgia"),
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xF0)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var btn = new Button
        {
            Width = 21,
            Height = 24,
            Margin = new Thickness(0.5, 1, 0.5, 1),
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            Content = tb,
            Template = BuildFlatBtnTemplate(Colors.Transparent, Color.FromRgb(0x2E, 0x2E, 0x35), Color.FromRgb(0x3A, 0x3A, 0x42), 5)
        };
        btn.Click += (_, _) => SelectTool(tool);
        _toolButtons[tool] = btn;
        parent.Children.Add(btn);
    }

    private void AddStepToolButton(StackPanel parent, OverlayTool tool, string tooltip)
    {
        var grid = new Grid { Width = 13.5, Height = 13.5 };
        grid.Children.Add(new Ellipse
        {
            Stroke = new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xF0)),
            StrokeThickness = 1.35
        });
        grid.Children.Add(new TextBlock
        {
            Text = "1",
            FontSize = 8,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xF0)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
        var btn = new Button
        {
            Width = 21,
            Height = 24,
            Margin = new Thickness(0.5, 1, 0.5, 1),
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            Content = grid,
            Template = BuildFlatBtnTemplate(Colors.Transparent, Color.FromRgb(0x2E, 0x2E, 0x35), Color.FromRgb(0x3A, 0x3A, 0x42), 5)
        };
        btn.Click += (_, _) => SelectTool(tool);
        _toolButtons[tool] = btn;
        parent.Children.Add(btn);
    }

    private static Button MakeIconBtn(string tooltip, string pathData, Action onClick, double iconSize, bool fill = false, double width = 21, double height = 24)
    {
        var path = new Path
        {
            Data = Geometry.Parse(pathData),
            Width = iconSize,
            Height = iconSize,
            Stretch = Stretch.Uniform,
            Stroke = new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xF0)),
            StrokeThickness = fill ? 0.45 : 1.65,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Fill = fill ? new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xF0)) : Brushes.Transparent
        };
        var btn = new Button
        {
            Width = width,
            Height = height,
            Margin = new Thickness(0, 1, 0, 1),
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            Content = path,
            Template = BuildFlatBtnTemplate(Colors.Transparent, Color.FromRgb(0x2E, 0x2E, 0x35), Color.FromRgb(0x3A, 0x3A, 0x42), 5)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void UpdateToolButtonHighlights()
    {
        var activeBlue = Color.FromRgb(0x0E, 0xA5, 0xE9);
        var hover = Color.FromRgb(0x2E, 0x2E, 0x35);
        var press = Color.FromRgb(0x3A, 0x3A, 0x42);

        foreach (var (tool, btn) in _toolButtons)
        {
            bool active = tool == _activeTool;
            btn.Template = BuildFlatBtnTemplate(
                active ? activeBlue : Colors.Transparent,
                active ? Color.FromRgb(0x02, 0x84, 0xC7) : hover,
                active ? Color.FromRgb(0x03, 0x69, 0xA1) : press,
                5);
        }

        if (_boardButton != null)
        {
            bool boardOn = _annotationWindow?.IsWhiteboardActive == true;
            _boardButton.Template = BuildFlatBtnTemplate(
                boardOn ? activeBlue : Colors.Transparent,
                boardOn ? Color.FromRgb(0x02, 0x84, 0xC7) : hover,
                press,
                5);
        }
    }

    private void UpdateActionButtonStates(bool hasDrawings)
    {
        if (_undoButton != null)
        {
            _undoButton.IsEnabled = hasDrawings;
            _undoButton.Opacity = hasDrawings ? 1.0 : 0.34;
        }
        if (_clearButton != null)
        {
            _clearButton.IsEnabled = hasDrawings;
            _clearButton.Opacity = hasDrawings ? 1.0 : 0.34;
        }
    }

    private void UpdateStyleIndicators()
    {
        var toolName = GetToolDisplayName(StyleToolKey);
        var style = ActiveStyle;
        var activeBrush = new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9));
        var normalBrush = new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xF0));
        var dimBrush = new SolidColorBrush(Color.FromRgb(0x71, 0x71, 0x7A));

        if (_colorSwatchInner != null)
            _colorSwatchInner.Background = new SolidColorBrush(style.Color);
        if (_colorButton != null)
            _colorButton.ToolTip = $"{toolName} Color";
        if (_colorPopupTitle != null)
            _colorPopupTitle.Text = $"{toolName} Color";

        var activeRing = new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9));
        foreach (var (c, ring) in _colorSwatches)
            ring.BorderBrush = c == style.Color ? activeRing : Brushes.Transparent;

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

    // ================ INDIVIDUAL COMMAND COLOR & THICKNESS POPUPS ================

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

        bool placeLeft = ax - pw - 10 >= area.Left + 6;
        double left = placeLeft ? ax - pw - 10 : ax + anchor.ActualWidth + 10;
        popup.Left = Math.Clamp(left, area.Left + 6, area.Right - pw - 6);
        popup.Top = Math.Clamp(ay - (ph - anchor.ActualHeight) / 2.0, area.Top + 6, area.Bottom - ph - 6);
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
            _colorPopupWindow!.Show();
            _colorPopupWindow.UpdateLayout();
            PositionPopupBesideAnchor(_colorPopupWindow, anchor, 240, 62);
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
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(0xF6, 0x16, 0x17, 0x1C)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0x3A, 0x45)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 7, 8, 8),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 2, Opacity = 0.55 }
        };

        var stack = new StackPanel();
        _colorPopupTitle = new TextBlock
        {
            Text = "Pen Color",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xA1, 0xA1, 0xAA)),
            Margin = new Thickness(2, 0, 0, 5)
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
                Margin = new Thickness(1, 0, 1, 0),
                Padding = new Thickness(2),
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
            _thicknessPopupWindow!.Show();
            _thicknessPopupWindow.UpdateLayout();
            PositionPopupBesideAnchor(_thicknessPopupWindow, anchor, 210, 96);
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
            Width = 204,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(0xF6, 0x16, 0x17, 0x1C)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0x3A, 0x45)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(11, 9, 11, 10),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 2, Opacity = 0.55 }
        };

        var stack = new StackPanel();

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        _thicknessPopupTitle = new TextBlock
        {
            Text = "Pen Thickness",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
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
        var previewSlot = new Grid { Width = 20, Height = 20, Margin = new Thickness(0, 0, 6, 0) };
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
            Foreground = new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9)),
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
                BorderThickness = new Thickness(1.5),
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
