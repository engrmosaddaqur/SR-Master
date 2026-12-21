using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace SRMaster.Overlay;

/// <summary>
/// Manages the Windows floating recording controls matching the simple MiniTool-style layout:
/// - Vertical right-edge drawing toolbar (×, Cursor, Pen, Highlighter, Rect, Circle, Arrow,
///   Line, Text, Step 1-2-3, Board, Color, Thickness, Eraser, Undo, Clear)
/// - Draggable floating red REC/Pause bubble + quick menu (Pause/Resume, Stop, Tools, Shot, Studio, Hide)
///
/// Bubble, Menu, and Vertical Toolbar ALL apply Win32 WDA_EXCLUDEFROMCAPTURE so they NEVER appear
/// inside the recorded video or screenshots on Windows 10 2004+ / 11.
/// Meanwhile, AnnotationOverlayWindow is NOT excluded, so all live markings DO show in the video!
/// </summary>
public sealed class FloatingControlController : IDisposable
{
    private readonly Action _onPauseResume;
    private readonly Action _onStop;
    private readonly Action _onScreenshot;
    private readonly Action _onOpenStudio;
    private readonly Action<bool>? _onToolsVisibilityChanged;

    private Window? _bubbleWindow;
    private Window? _menuWindow;
    private Window? _toolbarWindow;
    private Window? _colorPopupWindow;
    private AnnotationOverlayWindow? _annotationWindow;

    private Ellipse? _bubbleBg;
    private FrameworkElement? _bubbleGlyph;
    private TextBlock? _menuStatusText;
    private TextBlock? _menuTimerText;
    private Button? _menuPauseBtn;
    private TextBlock? _menuPauseLabel;

    private readonly Dictionary<OverlayTool, Button> _toolButtons = new();
    private Button? _boardButton;
    private Border? _colorSwatchInner;
    private Button? _thicknessButton;

    private bool _isRecording;
    private bool _isPaused;
    private bool _isMenuOpen;
    private bool _isToolsOpen;
    private bool _isColorPopupOpen;
    private bool _isDraggingBubble;
    private bool _bubbleDragMoved;
    private Point _dragStartScreen;
    private double _dragStartLeft;
    private double _dragStartTop;

    private Color _activeColor = Color.FromRgb(0xFF, 0x3B, 0x4E);
    private OverlayTool _activeTool = OverlayTool.Pointer;
    private int _thicknessIndex = 1; // 0=3px, 1=5px, 2=8px
    private static readonly double[] ThicknessValues = { 3.0, 5.0, 8.0 };

    private static readonly Color[] PaletteColors =
    {
        Color.FromRgb(0xFF, 0x3B, 0x4E), // Red
        Color.FromRgb(0xFA, 0xCC, 0x15), // Yellow
        Color.FromRgb(0x00, 0xC9, 0xA7), // Teal
        Color.FromRgb(0x0E, 0xA5, 0xE9), // Blue
        Color.FromRgb(0x7C, 0x5C, 0xFF), // Violet
        Color.FromRgb(0xFF, 0xFF, 0xFF)  // White
    };

    public bool IsVisible => _bubbleWindow?.IsVisible == true;
    public bool IsToolsOpen => _isToolsOpen;

    public FloatingControlController(
        Action onPauseResume,
        Action onStop,
        Action onScreenshot,
        Action onOpenStudio,
        Action<bool>? onToolsVisibilityChanged = null)
    {
        _onPauseResume = onPauseResume;
        _onStop = onStop;
        _onScreenshot = onScreenshot;
        _onOpenStudio = onOpenStudio;
        _onToolsVisibilityChanged = onToolsVisibilityChanged;
    }

    public void ShowBubble()
    {
        if (_bubbleWindow == null) BuildBubbleWindow();
        PositionBubbleNextToToolbar();
        _bubbleWindow!.Show();
        UpdateBubbleVisuals();
    }

    public void HideBubble()
    {
        HideMenu();
        _bubbleWindow?.Hide();
    }

    public void ToggleTools()
    {
        if (_isToolsOpen) CloseTools();
        else OpenTools();
    }

    public void OpenTools()
    {
        HideMenu();
        if (_annotationWindow == null)
        {
            _annotationWindow = new AnnotationOverlayWindow();
        }
        _annotationWindow.Show();
        _annotationWindow.SetColor(_activeColor);
        _annotationWindow.SetThickness(ThicknessValues[_thicknessIndex]);
        _annotationWindow.SetTool(_activeTool);

        if (_toolbarWindow == null) BuildToolbarWindow();
        PositionToolbarRightCenter();
        _toolbarWindow!.Show();

        _isToolsOpen = true;
        UpdateToolButtonHighlights();
        _onToolsVisibilityChanged?.Invoke(true);
    }

    public void CloseTools()
    {
        HideColorPopup();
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

    public void UpdateRecordingState(bool isRecording, bool isPaused)
    {
        _isRecording = isRecording;
        _isPaused = isPaused;
        UpdateBubbleVisuals();

        if (_menuStatusText != null)
        {
            _menuStatusText.Text = !isRecording ? "READY" : (isPaused ? "PAUSED" : "REC");
            _menuStatusText.Foreground = new SolidColorBrush(
                !isRecording ? Color.FromRgb(0x0E, 0xA5, 0xE9) :
                isPaused ? Color.FromRgb(0xFA, 0xCC, 0x15) :
                Color.FromRgb(0xE1, 0x36, 0x4A));
        }
        if (_menuPauseBtn != null)
        {
            _menuPauseBtn.IsEnabled = isRecording;
            _menuPauseBtn.Opacity = isRecording ? 1.0 : 0.45;
        }
        if (_menuPauseLabel != null)
        {
            _menuPauseLabel.Text = isPaused ? "Resume" : "Pause";
        }
    }

    public void UpdateTimer(TimeSpan elapsed)
    {
        if (_menuTimerText != null)
        {
            _menuTimerText.Text = elapsed.ToString(@"hh\:mm\:ss");
        }
    }

    public void ClearDrawingsAndHide()
    {
        HideColorPopup();
        _activeTool = OverlayTool.Pointer;
        _annotationWindow?.ClearAll();
        if (_annotationWindow != null && _annotationWindow.IsWhiteboardActive)
            _annotationWindow.ToggleWhiteboard();
        _annotationWindow?.SetTool(OverlayTool.Pointer);
        _annotationWindow?.Hide();
        _toolbarWindow?.Hide();
        _bubbleWindow?.Hide();
        HideMenu();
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
            Width = 44,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x1A, 0x1A, 0x1D)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x32, 0x32, 0x36)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 6, 4, 6),
            Margin = new Thickness(6),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 16, ShadowDepth = 3, Opacity = 0.55 }
        };

        var col = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center };

        // 1. Close (×)
        col.Children.Add(MakeIconBtn("Close Toolbar", "M6,6 L18,18 M18,6 L6,18", CloseTools, 13));

        // 2-10. Drawing tools matching reference image order
        _toolButtons.Clear();
        AddToolButton(col, OverlayTool.Pointer, "Pointer (Pass-through)", "M5,3 L19,11 L12,13 L9,20 Z", fill: true);
        AddToolButton(col, OverlayTool.Pen, "Pen", "M4,20 L8,19 L19,8 L16,5 L5,16 Z M13.5,7.5 L16.5,10.5");
        AddToolButton(col, OverlayTool.Highlight, "Highlighter", "M15,4 L20,9 L11,18 L6,18 L6,13 Z M4,20 L13,20");
        AddToolButton(col, OverlayTool.Rect, "Rectangle", "M5,5 L19,5 L19,19 L5,19 Z");
        AddToolButton(col, OverlayTool.Circle, "Circle", "M12,4 A8,8 0 1,1 11.99,4 Z");
        AddToolButton(col, OverlayTool.Arrow, "Arrow", "M5,19 L19,5 M11,5 L19,5 L19,13");
        AddToolButton(col, OverlayTool.Line, "Line", "M5,19 L19,5");
        AddTextToolButton(col, OverlayTool.Text, "Text", "T");
        AddStepToolButton(col, OverlayTool.Step, "Step Badge (1, 2, 3)");

        // 11. Whiteboard toggle
        _boardButton = MakeIconBtn("Toggle Blackboard", "M4,5 L20,5 L20,16 L4,16 Z M8,20 L12,16 L16,20", () =>
        {
            _annotationWindow?.ToggleWhiteboard();
            UpdateToolButtonHighlights();
        }, 15);
        col.Children.Add(_boardButton);

        // Divider
        col.Children.Add(new Border
        {
            Height = 1,
            Width = 26,
            Background = new SolidColorBrush(Color.FromRgb(0x36, 0x36, 0x3A)),
            Margin = new Thickness(0, 5, 0, 5)
        });

        // 12. Color swatch (opens 6-color picker)
        _colorSwatchInner = new Border
        {
            Width = 14,
            Height = 14,
            CornerRadius = new CornerRadius(2),
            Background = new SolidColorBrush(_activeColor),
            BorderBrush = Brushes.White,
            BorderThickness = new Thickness(1.2)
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

        // 13. Stroke thickness (cycles 3px / 5px / 8px)
        _thicknessButton = MakeIconBtn("Stroke Size (Thin/Med/Thick)", "M4,7 L20,7 M4,12 L20,12 M4,17 L20,17", () =>
        {
            _thicknessIndex = (_thicknessIndex + 1) % ThicknessValues.Length;
            _annotationWindow?.SetThickness(ThicknessValues[_thicknessIndex]);
            UpdateThicknessTooltip();
        }, 15);
        UpdateThicknessTooltip();
        col.Children.Add(_thicknessButton);

        // 14. Eraser
        AddToolButton(col, OverlayTool.Eraser, "Eraser", "M16,4 L20,8 L11,17 L7,17 L4,14 Z M7,17 L19,17");

        // 15. Undo
        col.Children.Add(MakeIconBtn("Undo", "M9,14 L4,9 L9,4 M4,9 L15,9 C18,9 20,11 20,14 C20,17 18,19 15,19", () => _annotationWindow?.Undo(), 14));

        // 16. Clear All (Trash)
        col.Children.Add(MakeIconBtn("Clear All Markings", "M4,7 L20,7 M9,7 L9,4 L15,4 L15,7 M6,7 L7,20 L17,20 L18,7", () => _annotationWindow?.ClearAll(), 14));

        outer.Child = col;
        win.Content = outer;

        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.ExcludeFromCapture(win);
            PositionToolbarRightCenter();
        };
        win.SizeChanged += (_, _) => PositionToolbarRightCenter();

        _toolbarWindow = win;
    }

    private void PositionToolbarRightCenter()
    {
        if (_toolbarWindow == null) return;
        var area = SystemParameters.WorkArea;
        double w = _toolbarWindow.ActualWidth > 0 ? _toolbarWindow.ActualWidth : 56;
        double h = _toolbarWindow.ActualHeight > 0 ? _toolbarWindow.ActualHeight : 540;
        _toolbarWindow.Left = area.Right - w - 12;
        _toolbarWindow.Top = Math.Max(area.Top + 12, area.Top + (area.Height - h) / 2.0);
    }

    private void AddToolButton(StackPanel parent, OverlayTool tool, string tooltip, string pathData, bool fill = false)
    {
        var btn = MakeIconBtn(tooltip, pathData, () =>
        {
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

    private void UpdateThicknessTooltip()
    {
        if (_thicknessButton != null)
        {
            string label = _thicknessIndex switch { 0 => "Thin (3px)", 2 => "Thick (8px)", _ => "Medium (5px)" };
            _thicknessButton.ToolTip = $"Stroke Size: {label}";
        }
    }

    // ================ COLOR PICKER POPUP ================

    private void ToggleColorPopup(Button anchor)
    {
        if (_isColorPopupOpen)
        {
            HideColorPopup();
            return;
        }
        if (_colorPopupWindow == null) BuildColorPopupWindow();

        try
        {
            var anchorTopLeft = anchor.PointToScreen(new Point(0, 0));
            var dpi = VisualTreeHelper.GetDpi(anchor);
            var area = SystemParameters.WorkArea;
            double ax = anchorTopLeft.X / dpi.DpiScaleX;
            double ay = anchorTopLeft.Y / dpi.DpiScaleY;

            _colorPopupWindow!.Left = Math.Clamp(ax - 196, area.Left + 8, area.Right - 204);
            _colorPopupWindow.Top = Math.Clamp(ay - 4, area.Top + 8, area.Bottom - 46);
            _colorPopupWindow.Show();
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
            Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x1A, 0x1A, 0x1D)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x36, 0x36, 0x3A)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 6, 8, 6),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 12, ShadowDepth = 2, Opacity = 0.5 }
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in PaletteColors)
        {
            var captured = c;
            var dot = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Background = new SolidColorBrush(c),
                BorderBrush = Brushes.White,
                BorderThickness = new Thickness(1.5),
                Margin = new Thickness(3, 0, 3, 0),
                Cursor = Cursors.Hand
            };
            dot.MouseLeftButtonDown += (_, _) =>
            {
                _activeColor = captured;
                _annotationWindow?.SetColor(captured);
                if (_colorSwatchInner != null)
                    _colorSwatchInner.Background = new SolidColorBrush(captured);
                HideColorPopup();
            };
            row.Children.Add(dot);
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

    // ================ FLOATING RED REC BUBBLE & MENU ================

    private void BuildBubbleWindow()
    {
        const double size = 50;
        var win = new Window
        {
            Title = "SR Master Floating Record Button",
            Width = size + 14,
            Height = size + 14,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
            Cursor = Cursors.Hand,
            Opacity = 0.94
        };

        var root = new Grid { Width = size + 14, Height = size + 14 };
        var outer = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 12, ShadowDepth = 2, Opacity = 0.5 }
        };

        var inner = new Grid();
        _bubbleBg = new Ellipse
        {
            Fill = new SolidColorBrush(Color.FromRgb(0xE1, 0x36, 0x4A)),
            Stroke = Brushes.White,
            StrokeThickness = 2.5
        };
        inner.Children.Add(_bubbleBg);
        _bubbleGlyph = BuildRecordGlyph();
        inner.Children.Add(_bubbleGlyph);
        outer.Child = inner;
        root.Children.Add(outer);
        win.Content = root;

        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.ExcludeFromCapture(win);
        };

        win.MouseLeftButtonDown += (_, e) =>
        {
            _isDraggingBubble = true;
            _bubbleDragMoved = false;
            _dragStartScreen = win.PointToScreen(e.GetPosition(win));
            _dragStartLeft = win.Left;
            _dragStartTop = win.Top;
            win.CaptureMouse();
        };

        win.MouseMove += (_, e) =>
        {
            if (!_isDraggingBubble) return;
            var cur = win.PointToScreen(e.GetPosition(win));
            double dx = cur.X - _dragStartScreen.X;
            double dy = cur.Y - _dragStartScreen.Y;
            if (Math.Abs(dx) > 5 || Math.Abs(dy) > 5)
            {
                _bubbleDragMoved = true;
                HideMenu();
            }
            var dpi = VisualTreeHelper.GetDpi(win);
            win.Left = _dragStartLeft + dx / dpi.DpiScaleX;
            win.Top = _dragStartTop + dy / dpi.DpiScaleY;
        };

        win.MouseLeftButtonUp += (_, _) =>
        {
            if (!_isDraggingBubble) return;
            _isDraggingBubble = false;
            win.ReleaseMouseCapture();
            if (_bubbleDragMoved)
                SnapBubbleToNearestEdge();
            else
                ToggleMenu();
        };

        _bubbleWindow = win;
    }

    private void PositionBubbleNextToToolbar()
    {
        if (_bubbleWindow == null) return;
        var area = SystemParameters.WorkArea;
        _bubbleWindow.Left = area.Right - _bubbleWindow.Width - 68;
        _bubbleWindow.Top = area.Top + 18;
    }

    private void SnapBubbleToNearestEdge()
    {
        if (_bubbleWindow == null) return;
        var area = SystemParameters.WorkArea;
        double centerX = _bubbleWindow.Left + _bubbleWindow.Width / 2.0;
        _bubbleWindow.Left = centerX < (area.Left + area.Width / 2.0)
            ? area.Left + 10
            : area.Right - _bubbleWindow.Width - 68;
        _bubbleWindow.Top = Math.Clamp(_bubbleWindow.Top, area.Top + 12, area.Bottom - _bubbleWindow.Height - 12);
    }

    private void UpdateBubbleVisuals()
    {
        if (_bubbleBg == null) return;
        var parent = (Grid)_bubbleBg.Parent;
        if (_bubbleGlyph != null) parent.Children.Remove(_bubbleGlyph);

        if (!_isRecording)
        {
            _bubbleBg.Fill = new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9));
            _bubbleGlyph = BuildIdleGlyph();
        }
        else if (_isPaused)
        {
            _bubbleBg.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            _bubbleGlyph = BuildPauseGlyph();
        }
        else
        {
            _bubbleBg.Fill = new SolidColorBrush(Color.FromRgb(0xE1, 0x36, 0x4A));
            _bubbleGlyph = BuildRecordGlyph();
        }
        parent.Children.Add(_bubbleGlyph);
    }

    private static FrameworkElement BuildRecordGlyph() => new Ellipse
    {
        Width = 16,
        Height = 16,
        Fill = Brushes.White,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static FrameworkElement BuildPauseGlyph()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new Rectangle { Width = 4.5, Height = 16, Fill = Brushes.White, RadiusX = 1.5, RadiusY = 1.5, Margin = new Thickness(0, 0, 4, 0) });
        panel.Children.Add(new Rectangle { Width = 4.5, Height = 16, Fill = Brushes.White, RadiusX = 1.5, RadiusY = 1.5 });
        return panel;
    }

    private static FrameworkElement BuildIdleGlyph()
    {
        var grid = new Grid { Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(new Ellipse { Stroke = Brushes.White, StrokeThickness = 2.2 });
        grid.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x4E)) });
        return grid;
    }

    private void ToggleMenu()
    {
        if (_isMenuOpen) HideMenu();
        else ShowMenu();
    }

    private void ShowMenu()
    {
        if (_menuWindow == null) BuildMenuWindow();
        if (_bubbleWindow == null) return;

        var area = SystemParameters.WorkArea;
        bool onRight = (_bubbleWindow.Left + _bubbleWindow.Width / 2.0) >= (area.Left + area.Width / 2.0);
        double menuW = 190;
        double left = onRight ? _bubbleWindow.Left - menuW - 6 : _bubbleWindow.Left + _bubbleWindow.Width + 6;
        double top = Math.Clamp(_bubbleWindow.Top, area.Top + 12, area.Bottom - 260);

        _menuWindow!.Left = left;
        _menuWindow.Top = top;
        UpdateRecordingState(_isRecording, _isPaused);
        _menuWindow.Show();
        _isMenuOpen = true;
    }

    private void HideMenu()
    {
        _isMenuOpen = false;
        _menuWindow?.Hide();
    }

    private void BuildMenuWindow()
    {
        var win = new Window
        {
            Title = "SR Master Quick Controls",
            Width = 190,
            SizeToContent = SizeToContent.Height,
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
            Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x1A, 0x1A, 0x1D)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x32, 0x32, 0x36)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 16, ShadowDepth = 3, Opacity = 0.55 }
        };

        var stack = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(4, 2, 4, 7) };
        _menuStatusText = new TextBlock { Text = "REC", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(0xE1, 0x36, 0x4A)), VerticalAlignment = VerticalAlignment.Center };
        _menuTimerText = new TextBlock { Text = "00:00:00", FontSize = 12, FontFamily = new FontFamily("Consolas"), FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(_menuStatusText, Dock.Left);
        header.Children.Add(_menuStatusText);
        header.Children.Add(_menuTimerText);
        stack.Children.Add(header);

        stack.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x34)), Margin = new Thickness(0, 0, 0, 5) });

        (_menuPauseBtn, _menuPauseLabel) = MakeMenuBtn("Pause", Color.FromRgb(0xFA, 0xCC, 0x15), () => { HideMenu(); _onPauseResume(); });
        stack.Children.Add(_menuPauseBtn);
        stack.Children.Add(MakeMenuBtn("Stop & Save", Color.FromRgb(0xE1, 0x36, 0x4A), () => { HideMenu(); _onStop(); }).Btn);
        stack.Children.Add(MakeMenuBtn("Draw Tools", Color.FromRgb(0x0E, 0xA5, 0xE9), ToggleTools).Btn);
        stack.Children.Add(MakeMenuBtn("Screenshot", Color.FromRgb(0x00, 0xC9, 0xA7), () => { HideMenu(); _onScreenshot(); }).Btn);
        stack.Children.Add(MakeMenuBtn("Open Studio", Color.FromRgb(0xA3, 0xAA, 0xB5), () => { HideMenu(); _onOpenStudio(); }).Btn);
        stack.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x34)), Margin = new Thickness(0, 4, 0, 4) });
        stack.Children.Add(MakeMenuBtn("Hide Bubble", Color.FromRgb(0x74, 0x7D, 0x8C), HideBubble).Btn);

        card.Child = stack;
        win.Content = card;

        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.ExcludeFromCapture(win);
        };

        _menuWindow = win;
    }

    private static (Button Btn, TextBlock Label) MakeMenuBtn(string text, Color dotColor, Action onClick)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(dotColor), Margin = new Thickness(2, 0, 9, 0) });
        var label = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
        row.Children.Add(label);

        var btn = new Button
        {
            Content = row,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(9, 7, 9, 7),
            Margin = new Thickness(0, 1, 0, 1),
            Cursor = Cursors.Hand,
            Template = BuildFlatBtnTemplate(Colors.Transparent, Color.FromRgb(0x2E, 0x2E, 0x33), Color.FromRgb(0x3A, 0x3A, 0x40), 7)
        };
        btn.Click += (_, _) => onClick();
        return (btn, label);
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
        try { _colorPopupWindow?.Close(); } catch { }
        try { _menuWindow?.Close(); } catch { }
        try { _toolbarWindow?.Close(); } catch { }
        try { _annotationWindow?.Close(); } catch { }
        try { _bubbleWindow?.Close(); } catch { }
        _colorPopupWindow = null;
        _menuWindow = null;
        _toolbarWindow = null;
        _annotationWindow = null;
        _bubbleWindow = null;
    }
}
