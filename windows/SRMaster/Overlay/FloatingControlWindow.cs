using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace SRMaster.Overlay;

/// <summary>
/// Manages the Windows draggable vertical right-edge drawing toolbar (Grip, ×, Cursor, Pen,
/// Highlighter, Rect, Circle, Arrow, Line, Text, Step 1-2-3, Board, Color Picker, Line Thickness
/// Picker + Slider, Eraser, Undo, Clear).
///
/// The Vertical Toolbar, Color Picker, and Thickness Picker ALL apply Win32 WDA_EXCLUDEFROMCAPTURE
/// so they NEVER appear inside recorded videos or screenshots on Windows 10 2004+ / 11.
/// Meanwhile, AnnotationOverlayWindow is NOT excluded, so all live markings DO show in the video!
/// </summary>
public sealed class FloatingControlController : IDisposable
{
    private readonly Action<bool>? _onToolsVisibilityChanged;

    private Window? _toolbarWindow;
    private Window? _colorPopupWindow;
    private Window? _thicknessPopupWindow;
    private AnnotationOverlayWindow? _annotationWindow;

    private readonly Dictionary<OverlayTool, Button> _toolButtons = new();
    private readonly List<(Color Color, Border Ring)> _colorSwatches = new();
    private readonly List<(double Size, Border Ring, Ellipse Dot)> _thicknessPresets = new();
    private readonly Rectangle[] _thicknessBarGlyphs = new Rectangle[3];

    private Button? _boardButton;
    private Button? _undoButton;
    private Button? _clearButton;
    private Border? _colorSwatchInner;
    private Button? _thicknessButton;
    private Slider? _thicknessSlider;
    private TextBlock? _thicknessValueText;
    private Ellipse? _thicknessLivePreview;

    private bool _isToolsOpen;
    private bool _isColorPopupOpen;
    private bool _isThicknessPopupOpen;
    private bool _hasCustomToolbarPos;
    private bool _isDraggingToolbar;
    private Point _dragStartScreen;
    private double _dragStartLeft;
    private double _dragStartTop;
    private bool _updatingSlider;

    private Color _activeColor = Color.FromRgb(0xFF, 0x3B, 0x4E);
    private OverlayTool _activeTool = OverlayTool.Pointer;
    private double _activeThickness = 4.0;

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
    public double ActiveThickness => _activeThickness;

    public FloatingControlController(Action<bool>? onToolsVisibilityChanged = null)
    {
        _onToolsVisibilityChanged = onToolsVisibilityChanged;
    }

    public void ToggleTools()
    {
        if (_isToolsOpen) CloseTools();
        else OpenTools();
    }

    public void OpenTools()
    {
        if (_annotationWindow == null)
        {
            _annotationWindow = new AnnotationOverlayWindow();
            _annotationWindow.ToolChanged += tool =>
            {
                _activeTool = tool;
                HidePopups();
                UpdateToolButtonHighlights();
            };
            _annotationWindow.WhiteboardChanged += _ =>
            {
                HidePopups();
                UpdateToolButtonHighlights();
            };
            _annotationWindow.DrawingsChanged += UpdateActionButtonStates;
        }
        _annotationWindow.UpdateVirtualBounds();
        _annotationWindow.Show();
        _annotationWindow.SetColor(_activeColor);
        _annotationWindow.SetThickness(_activeThickness);
        _annotationWindow.SetTool(_activeTool);

        if (_toolbarWindow == null) BuildToolbarWindow();
        if (!_hasCustomToolbarPos) PositionToolbarRightCenter();
        else ClampToolbarToWorkArea();
        _toolbarWindow!.Show();

        _isToolsOpen = true;
        UpdateToolButtonHighlights();
        UpdateActionButtonStates(_annotationWindow.HasDrawings);
        UpdateThicknessVisuals();
        _onToolsVisibilityChanged?.Invoke(true);
    }

    public void CloseTools()
    {
        HidePopups();
        _isToolsOpen = false;
        _toolbarWindow?.Hide();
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
        HidePopups();
        _activeTool = OverlayTool.Pointer;
        _annotationWindow?.ClearAll();
        if (_annotationWindow != null && _annotationWindow.IsWhiteboardActive)
            _annotationWindow.ToggleWhiteboard();
        _annotationWindow?.SetTool(OverlayTool.Pointer);
        _annotationWindow?.Hide();
        _toolbarWindow?.Hide();
        _isToolsOpen = false;
        _onToolsVisibilityChanged?.Invoke(false);
    }

    // ================ VERTICAL RIGHT-EDGE DRAWING TOOLBAR ================

    private void BuildToolbarWindow()
    {
        var win = new Window
        {
            Title = "SR Master Drawing Toolbar",
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize
        };

        var outer = new Border
        {
            Width = 46,
            CornerRadius = new CornerRadius(11),
            Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x1A, 0x1A, 0x1D)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x36, 0x36, 0x3C)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 4, 4, 6),
            Margin = new Thickness(6),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 18, ShadowDepth = 3, Opacity = 0.58 }
        };

        var col = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center };

        // 0. Drag Grip Handle (drag to move toolbar; double-click to reset to right-center)
        var grip = new Border
        {
            Width = 34,
            Height = 14,
            Background = Brushes.Transparent,
            Cursor = Cursors.SizeAll,
            ToolTip = "Drag to move toolbar (Double-click to dock right)",
            Margin = new Thickness(0, 1, 0, 2)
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
                Width = 3.5,
                Height = 3.5,
                Fill = new SolidColorBrush(Color.FromRgb(0x71, 0x71, 0x7A)),
                Margin = new Thickness(1.5, 0, 1.5, 0)
            });
        }
        grip.Child = gripDots;
        grip.MouseLeftButtonDown += (_, e) =>
        {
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
        };
        col.Children.Add(grip);

        // 1. Close (×)
        col.Children.Add(MakeIconBtn("Close Toolbar", "M6,6 L18,18 M18,6 L6,18", CloseTools, 12));

        col.Children.Add(MakeDivider());

        // 2-10. Drawing tools
        _toolButtons.Clear();
        AddToolButton(col, OverlayTool.Pointer, "Pointer (Pass-through)", "M5,3 L19,11 L12,13 L9,20 Z", fill: true);
        AddToolButton(col, OverlayTool.Pen, "Pen (ESC to cancel)", "M4,20 L8,19 L19,8 L16,5 L5,16 Z M13.5,7.5 L16.5,10.5");
        AddToolButton(col, OverlayTool.Highlight, "Highlighter (ESC to cancel)", "M15,4 L20,9 L11,18 L6,18 L6,13 Z M4,20 L13,20");
        AddToolButton(col, OverlayTool.Rect, "Rectangle (Shift = Square, ESC to cancel)", "M5,5 L19,5 L19,19 L5,19 Z");
        AddToolButton(col, OverlayTool.Circle, "Circle (Shift = Circle, ESC to cancel)", "M12,4 A8,8 0 1,1 11.99,4 Z");
        AddToolButton(col, OverlayTool.Arrow, "Arrow (Shift = 45° snap, ESC to cancel)", "M5,19 L19,5 M11,5 L19,5 L19,13");
        AddToolButton(col, OverlayTool.Line, "Line (Shift = 45° snap, ESC to cancel)", "M5,19 L19,5");
        AddTextToolButton(col, OverlayTool.Text, "Text (Enter = Save, ESC = Cancel)", "T");
        AddStepToolButton(col, OverlayTool.Step, "Step Badge 1, 2, 3 (ESC to cancel)");

        // 11. Whiteboard toggle
        _boardButton = MakeIconBtn("Toggle Blackboard (ESC to exit)", "M4,5 L20,5 L20,16 L4,16 Z M8,20 L12,16 L16,20", () =>
        {
            HidePopups();
            _annotationWindow?.ToggleWhiteboard();
            UpdateToolButtonHighlights();
        }, 15);
        col.Children.Add(_boardButton);

        col.Children.Add(MakeDivider());

        // 12. Color swatch (opens 8-color picker popup)
        _colorSwatchInner = new Border
        {
            Width = 16,
            Height = 16,
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(_activeColor),
            BorderBrush = Brushes.White,
            BorderThickness = new Thickness(1.5)
        };
        var colorBtn = new Button
        {
            Width = 34,
            Height = 30,
            Margin = new Thickness(0, 1, 0, 1),
            Cursor = Cursors.Hand,
            ToolTip = "Pick Drawing Color",
            Content = _colorSwatchInner,
            Template = BuildFlatBtnTemplate(Colors.Transparent, Color.FromRgb(0x2E, 0x2E, 0x33), Color.FromRgb(0x3A, 0x3A, 0x40), 7)
        };
        colorBtn.Click += (_, _) => ToggleColorPopup(colorBtn);
        col.Children.Add(colorBtn);

        // 13. Line Thickness button (opens presets + slider popup!)
        var barsPanel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        double[] barHeights = { 1.6, 3.0, 4.6 };
        for (int i = 0; i < 3; i++)
        {
            var bar = new Rectangle
            {
                Width = 16,
                Height = barHeights[i],
                RadiusX = barHeights[i] / 2.0,
                RadiusY = barHeights[i] / 2.0,
                Fill = new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xF0)),
                Margin = new Thickness(0, 1.5, 0, 1.5)
            };
            _thicknessBarGlyphs[i] = bar;
            barsPanel.Children.Add(bar);
        }
        _thicknessButton = new Button
        {
            Width = 34,
            Height = 30,
            Margin = new Thickness(0, 1, 0, 1),
            Cursor = Cursors.Hand,
            Content = barsPanel,
            Template = BuildFlatBtnTemplate(Colors.Transparent, Color.FromRgb(0x2E, 0x2E, 0x33), Color.FromRgb(0x3A, 0x3A, 0x40), 7)
        };
        _thicknessButton.Click += (_, _) => ToggleThicknessPopup(_thicknessButton);
        col.Children.Add(_thicknessButton);

        col.Children.Add(MakeDivider());

        // 14. Eraser
        AddToolButton(col, OverlayTool.Eraser, "Eraser (ESC to cancel)", "M16,4 L20,8 L11,17 L7,17 L4,14 Z M7,17 L19,17");

        // 15. Undo
        _undoButton = MakeIconBtn("Undo Last Drawing", "M9,14 L4,9 L9,4 M4,9 L15,9 C18,9 20,11 20,14 C20,17 18,19 15,19", () =>
        {
            HidePopups();
            _annotationWindow?.Undo();
        }, 14);
        col.Children.Add(_undoButton);

        // 16. Clear All (Trash)
        _clearButton = MakeIconBtn("Clear All Markings", "M4,7 L20,7 M9,7 L9,4 L15,4 L15,7 M6,7 L7,20 L17,20 L18,7", () =>
        {
            HidePopups();
            _annotationWindow?.ClearAll();
        }, 14);
        col.Children.Add(_clearButton);

        outer.Child = col;
        win.Content = outer;

        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.ExcludeFromCapture(win);
            if (!_hasCustomToolbarPos) PositionToolbarRightCenter();
        };
        win.SizeChanged += (_, _) =>
        {
            if (!_hasCustomToolbarPos) PositionToolbarRightCenter();
        };

        _toolbarWindow = win;
    }

    private static Border MakeDivider() => new()
    {
        Height = 1,
        Width = 26,
        Background = new SolidColorBrush(Color.FromRgb(0x36, 0x36, 0x3C)),
        Margin = new Thickness(0, 4, 0, 4)
    };

    private void PositionToolbarRightCenter()
    {
        if (_toolbarWindow == null) return;
        var area = SystemParameters.WorkArea;
        double w = _toolbarWindow.ActualWidth > 0 ? _toolbarWindow.ActualWidth : 58;
        double h = _toolbarWindow.ActualHeight > 0 ? _toolbarWindow.ActualHeight : 580;
        _toolbarWindow.Left = area.Right - w - 10;
        _toolbarWindow.Top = Math.Max(area.Top + 10, area.Top + (area.Height - h) / 2.0);
    }

    private void ClampToolbarToWorkArea()
    {
        if (_toolbarWindow == null) return;
        var area = SystemParameters.WorkArea;
        double w = _toolbarWindow.ActualWidth > 0 ? _toolbarWindow.ActualWidth : 58;
        double h = _toolbarWindow.ActualHeight > 0 ? _toolbarWindow.ActualHeight : 580;
        _toolbarWindow.Left = Math.Clamp(_toolbarWindow.Left, area.Left + 4, area.Right - w - 4);
        _toolbarWindow.Top = Math.Clamp(_toolbarWindow.Top, area.Top + 4, area.Bottom - h - 4);
    }

    private void AddToolButton(StackPanel parent, OverlayTool tool, string tooltip, string pathData, bool fill = false)
    {
        var btn = MakeIconBtn(tooltip, pathData, () =>
        {
            HidePopups();
            _activeTool = tool;
            _annotationWindow?.SetTool(tool);
            UpdateToolButtonHighlights();
        }, 15, fill);
        _toolButtons[tool] = btn;
        parent.Children.Add(btn);
    }

    private void AddTextToolButton(StackPanel parent, OverlayTool tool, string tooltip, string glyph)
    {
        var tb = new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Georgia"),
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xF0)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var btn = new Button
        {
            Width = 34,
            Height = 30,
            Margin = new Thickness(0, 1, 0, 1),
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            Content = tb,
            Template = BuildFlatBtnTemplate(Colors.Transparent, Color.FromRgb(0x2E, 0x2E, 0x33), Color.FromRgb(0x3A, 0x3A, 0x40), 7)
        };
        btn.Click += (_, _) =>
        {
            HidePopups();
            _activeTool = tool;
            _annotationWindow?.SetTool(tool);
            UpdateToolButtonHighlights();
        };
        _toolButtons[tool] = btn;
        parent.Children.Add(btn);
    }

    private void AddStepToolButton(StackPanel parent, OverlayTool tool, string tooltip)
    {
        var grid = new Grid { Width = 18, Height = 18 };
        grid.Children.Add(new Ellipse
        {
            Stroke = new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xF0)),
            StrokeThickness = 1.6
        });
        grid.Children.Add(new TextBlock
        {
            Text = "1",
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xF0)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
        var btn = new Button
        {
            Width = 34,
            Height = 30,
            Margin = new Thickness(0, 1, 0, 1),
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            Content = grid,
            Template = BuildFlatBtnTemplate(Colors.Transparent, Color.FromRgb(0x2E, 0x2E, 0x33), Color.FromRgb(0x3A, 0x3A, 0x40), 7)
        };
        btn.Click += (_, _) =>
        {
            HidePopups();
            _activeTool = tool;
            _annotationWindow?.SetTool(tool);
            UpdateToolButtonHighlights();
        };
        _toolButtons[tool] = btn;
        parent.Children.Add(btn);
    }

    private static Button MakeIconBtn(string tooltip, string pathData, Action onClick, double iconSize, bool fill = false)
    {
        var path = new Path
        {
            Data = Geometry.Parse(pathData),
            Width = iconSize,
            Height = iconSize,
            Stretch = Stretch.Uniform,
            Stroke = new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xF0)),
            StrokeThickness = fill ? 0.5 : 1.75,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Fill = fill ? new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xF0)) : Brushes.Transparent
        };
        var btn = new Button
        {
            Width = 34,
            Height = 30,
            Margin = new Thickness(0, 1, 0, 1),
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            Content = path,
            Template = BuildFlatBtnTemplate(Colors.Transparent, Color.FromRgb(0x2E, 0x2E, 0x33), Color.FromRgb(0x3A, 0x3A, 0x40), 7)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void UpdateToolButtonHighlights()
    {
        var activeBlue = Color.FromRgb(0x0E, 0xA5, 0xE9);
        var hover = Color.FromRgb(0x2E, 0x2E, 0x33);
        var press = Color.FromRgb(0x3A, 0x3A, 0x40);

        foreach (var (tool, btn) in _toolButtons)
        {
            bool active = tool == _activeTool;
            btn.Template = BuildFlatBtnTemplate(
                active ? activeBlue : Colors.Transparent,
                active ? Color.FromRgb(0x02, 0x84, 0xC7) : hover,
                active ? Color.FromRgb(0x03, 0x69, 0xA1) : press,
                7);
        }

        if (_boardButton != null)
        {
            bool boardOn = _annotationWindow?.IsWhiteboardActive == true;
            _boardButton.Template = BuildFlatBtnTemplate(
                boardOn ? activeBlue : Colors.Transparent,
                boardOn ? Color.FromRgb(0x02, 0x84, 0xC7) : hover,
                press,
                7);
        }
    }

    private void UpdateActionButtonStates(bool hasDrawings)
    {
        if (_undoButton != null)
        {
            _undoButton.IsEnabled = hasDrawings;
            _undoButton.Opacity = hasDrawings ? 1.0 : 0.36;
        }
        if (_clearButton != null)
        {
            _clearButton.IsEnabled = hasDrawings;
            _clearButton.Opacity = hasDrawings ? 1.0 : 0.36;
        }
    }

    private void UpdateThicknessVisuals()
    {
        var activeBrush = new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9));
        var normalBrush = new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xF0));
        var dimBrush = new SolidColorBrush(Color.FromRgb(0x71, 0x71, 0x7A));

        int tier = _activeThickness <= 3.0 ? 0 : (_activeThickness <= 7.0 ? 1 : 2);
        for (int i = 0; i < 3; i++)
        {
            if (_thicknessBarGlyphs[i] != null)
                _thicknessBarGlyphs[i].Fill = i == tier ? activeBrush : (i < tier ? normalBrush : dimBrush);
        }

        if (_thicknessButton != null)
        {
            string label = tier switch { 0 => "Thin", 2 => "Thick", _ => "Medium" };
            _thicknessButton.ToolTip = $"Line Thickness: {_activeThickness:0} px ({label})";
        }

        if (_thicknessValueText != null)
            _thicknessValueText.Text = $"{_activeThickness:0} px";

        if (_thicknessLivePreview != null)
        {
            double d = Math.Clamp(_activeThickness, 2.0, 18.0);
            _thicknessLivePreview.Width = d;
            _thicknessLivePreview.Height = d;
            _thicknessLivePreview.Fill = new SolidColorBrush(_activeColor);
        }

        if (_thicknessSlider != null && !_updatingSlider)
        {
            _updatingSlider = true;
            _thicknessSlider.Value = Math.Clamp(_activeThickness, _thicknessSlider.Minimum, _thicknessSlider.Maximum);
            _updatingSlider = false;
        }

        foreach (var (size, ring, dot) in _thicknessPresets)
        {
            bool selected = Math.Abs(size - _activeThickness) < 0.5;
            ring.BorderBrush = selected ? activeBrush : new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x42));
            ring.Background = selected
                ? new SolidColorBrush(Color.FromArgb(0x33, 0x0E, 0xA5, 0xE9))
                : Brushes.Transparent;
            dot.Fill = new SolidColorBrush(_activeColor);
        }
    }

    private void UpdateColorSwatchVisuals()
    {
        if (_colorSwatchInner != null)
            _colorSwatchInner.Background = new SolidColorBrush(_activeColor);

        var activeRing = new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9));
        foreach (var (c, ring) in _colorSwatches)
        {
            ring.BorderBrush = c == _activeColor ? activeRing : Brushes.Transparent;
        }

        UpdateThicknessVisuals();
    }

    // ================ POPUPS (COLOR & LINE THICKNESS) ================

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

        bool placeLeft = ax - pw - 12 >= area.Left + 8;
        double left = placeLeft ? ax - pw - 12 : ax + anchor.ActualWidth + 14;
        popup.Left = Math.Clamp(left, area.Left + 8, area.Right - pw - 8);
        popup.Top = Math.Clamp(ay - (ph - anchor.ActualHeight) / 2.0, area.Top + 8, area.Bottom - ph - 8);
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
            UpdateColorSwatchVisuals();
            _colorPopupWindow!.Show();
            _colorPopupWindow.UpdateLayout();
            PositionPopupBesideAnchor(_colorPopupWindow, anchor, 240, 44);
            _isColorPopupOpen = true;
        }
        catch { }
    }

    private void HideColorPopup()
    {
        _isColorPopupOpen = false;
        _colorPopupWindow?.Hide();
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
            Background = new SolidColorBrush(Color.FromArgb(0xF6, 0x1A, 0x1A, 0x1D)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x36, 0x36, 0x3C)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(7, 6, 7, 6),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 2, Opacity = 0.55 }
        };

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
                _activeColor = captured;
                _annotationWindow?.SetColor(captured);
                UpdateColorSwatchVisuals();
                HideColorPopup();
            };
            _colorSwatches.Add((c, ring));
            row.Children.Add(ring);
        }

        card.Child = row;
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
            UpdateThicknessVisuals();
            _thicknessPopupWindow!.Show();
            _thicknessPopupWindow.UpdateLayout();
            PositionPopupBesideAnchor(_thicknessPopupWindow, anchor, 210, 96);
            _isThicknessPopupOpen = true;
        }
        catch { }
    }

    private void HideThicknessPopup()
    {
        _isThicknessPopupOpen = false;
        _thicknessPopupWindow?.Hide();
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
            Background = new SolidColorBrush(Color.FromArgb(0xF6, 0x1A, 0x1A, 0x1D)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x36, 0x36, 0x3C)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(11, 9, 11, 10),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 2, Opacity = 0.55 }
        };

        var stack = new StackPanel();

        // Header row: Label + live pixel readout + live circular preview
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var title = new TextBlock
        {
            Text = "Line Thickness",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xD4, 0xD4, 0xD8)),
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(title, Dock.Left);
        header.Children.Add(title);

        var rightInfo = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        var previewSlot = new Grid { Width = 20, Height = 20, Margin = new Thickness(0, 0, 6, 0) };
        _thicknessLivePreview = new Ellipse
        {
            Width = _activeThickness,
            Height = _activeThickness,
            Fill = new SolidColorBrush(_activeColor),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        previewSlot.Children.Add(_thicknessLivePreview);
        rightInfo.Children.Add(previewSlot);

        _thicknessValueText = new TextBlock
        {
            Text = $"{_activeThickness:0} px",
            FontSize = 11.5,
            FontFamily = new FontFamily("Consolas"),
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9)),
            VerticalAlignment = VerticalAlignment.Center
        };
        rightInfo.Children.Add(_thicknessValueText);
        header.Children.Add(rightInfo);
        stack.Children.Add(header);

        // Preset buttons row (2, 4, 6, 9, 12 px)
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
                Fill = new SolidColorBrush(_activeColor),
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
                SetThickness(captured);
            };
            _thicknessPresets.Add((size, ring, dot));
            presetsRow.Children.Add(ring);
        }
        stack.Children.Add(presetsRow);

        // Fine-grain Slider (2px – 16px)
        _thicknessSlider = new Slider
        {
            Minimum = 2,
            Maximum = 16,
            Value = _activeThickness,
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
            SetThickness(Math.Round(e.NewValue));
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

    private void SetThickness(double px)
    {
        _activeThickness = Math.Clamp(px, 1.0, 20.0);
        _annotationWindow?.SetThickness(_activeThickness);
        UpdateThicknessVisuals();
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
        try { _thicknessPopupWindow?.Close(); } catch { }
        try { _colorPopupWindow?.Close(); } catch { }
        try { _toolbarWindow?.Close(); } catch { }
        try { _annotationWindow?.Close(); } catch { }
        _thicknessPopupWindow = null;
        _colorPopupWindow = null;
        _toolbarWindow = null;
        _annotationWindow = null;
    }
}
