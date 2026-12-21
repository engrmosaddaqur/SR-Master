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
/// Manages the Windows vertical right-edge drawing toolbar (×, Cursor, Pen, Highlighter,
/// Rect, Circle, Arrow, Line, Text, Step 1-2-3, Board, Color, Thickness, Eraser, Undo, Clear).
///
/// The Vertical Toolbar and Color Picker apply Win32 WDA_EXCLUDEFROMCAPTURE so they NEVER appear
/// inside the recorded video or screenshots on Windows 10 2004+ / 11.
/// Meanwhile, AnnotationOverlayWindow is NOT excluded, so all live markings DO show in the video!
/// </summary>
public sealed class FloatingControlController : IDisposable
{
    private readonly Action<bool>? _onToolsVisibilityChanged;

    private Window? _toolbarWindow;
    private Window? _colorPopupWindow;
    private AnnotationOverlayWindow? _annotationWindow;

    private readonly Dictionary<OverlayTool, Button> _toolButtons = new();
    private Button? _boardButton;
    private Border? _colorSwatchInner;
    private Button? _thicknessButton;

    private bool _isToolsOpen;
    private bool _isColorPopupOpen;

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

    public bool IsToolsOpen => _isToolsOpen;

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
                UpdateToolButtonHighlights();
            };
            _annotationWindow.WhiteboardChanged += _ => UpdateToolButtonHighlights();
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
        try { _toolbarWindow?.Close(); } catch { }
        try { _annotationWindow?.Close(); } catch { }
        _colorPopupWindow = null;
        _toolbarWindow = null;
        _annotationWindow = null;
    }
}
