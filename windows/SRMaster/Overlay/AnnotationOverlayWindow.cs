using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SRMaster.Overlay;

public enum OverlayTool
{
    Pointer,
    Pen,
    Highlight,
    Rect,
    Circle,
    Arrow,
    Line,
    Text,
    Step,
    Eraser
}

/// <summary>
/// Full-screen transparent annotation canvas for live screen marking.
/// Intentionally NOT excluded from capture so every drawing (pen, highlighter,
/// rectangle, circle, arrow, line, text, step badge, whiteboard) IS genuinely
/// captured inside the recorded video!
/// In Pointer mode, WS_EX_TRANSPARENT lets mouse clicks pass straight through.
/// </summary>
public sealed class AnnotationOverlayWindow : Window
{
    private readonly Canvas _canvas;
    private readonly List<FrameworkElement> _elements = new();
    private OverlayTool _tool = OverlayTool.Pointer;
    private Color _color = Color.FromRgb(0xFF, 0x3B, 0x4E);
    private double _strokeThickness = 4.0;
    private bool _whiteboardActive;
    private int _stepCounter = 1;
    private bool _isDrawing;
    private Point _startPoint;
    private Point _lastPoint;
    private Polyline? _activePolyline;
    private FrameworkElement? _activeShape;
    private TextBox? _activeTextBox;

    private const int EscHotkeyId = 0x5352; // "SR"
    private HwndSource? _hwndSource;
    private bool _escHotkeyRegistered;

    public event Action<OverlayTool>? ToolChanged;
    public event Action<bool>? WhiteboardChanged;
    public event Action<bool>? DrawingsChanged;
    public event Action? UserInteracted;

    public bool HasDrawings => _elements.Count > 0;
    public OverlayTool CurrentTool => _tool;
    public bool IsWhiteboardActive => _whiteboardActive;
    public Color CurrentColor => _color;
    public double CurrentThickness => _strokeThickness;

    public AnnotationOverlayWindow()
    {
        Title = "SR Master Annotation Canvas";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = true;
        Cursor = Cursors.Arrow;
        SnapsToDevicePixels = false;
        UpdateVirtualBounds();

        _canvas = new Canvas
        {
            Background = Brushes.Transparent,
            IsHitTestVisible = true,
            Focusable = true,
            SnapsToDevicePixels = false
        };
        Content = _canvas;

        SourceInitialized += (_, _) =>
        {
            // Keep focus enabled when typing text annotations or pressing ESC
            NativeMethods.ConfigureFloatingToolWindow(this, noActivate: false);
            // Intentionally do NOT call ExcludeFromCapture(this) so live markings
            // ARE visible inside the recorded video!
            var hwnd = new WindowInteropHelper(this).Handle;
            _hwndSource = HwndSource.FromHwnd(hwnd);
            _hwndSource?.AddHook(WndProc);
            ApplyToolInteractivity();
        };

        IsVisibleChanged += (_, _) => UpdateEscapeHotkey();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (HandleEscapeKey())
                    e.Handled = true;
            }
        };
        Closed += (_, _) =>
        {
            UnregisterEscapeHotkey();
            if (_hwndSource != null)
            {
                _hwndSource.RemoveHook(WndProc);
                _hwndSource = null;
            }
        };

        _canvas.MouseLeftButtonDown += OnCanvasMouseDown;
        _canvas.MouseMove += OnCanvasMouseMove;
        _canvas.MouseLeftButtonUp += OnCanvasMouseUp;
        _canvas.MouseRightButtonDown += OnCanvasRightMouseDown;
    }

    public void UpdateVirtualBounds()
    {
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
    }

    public void SetTool(OverlayTool tool)
    {
        CommitActiveTextBox();
        CancelActiveStroke();
        _tool = tool;
        ApplyToolInteractivity();
    }

    public void SetColor(Color color)
    {
        _color = color;
    }

    public void SetThickness(double thickness)
    {
        _strokeThickness = Math.Clamp(thickness, 1.0, 20.0);
    }

    public void ToggleWhiteboard()
    {
        _whiteboardActive = !_whiteboardActive;
        ApplyToolInteractivity();
    }

    public void Undo()
    {
        CommitActiveTextBox();
        if (_elements.Count == 0) return;
        var last = _elements[^1];
        _elements.RemoveAt(_elements.Count - 1);
        _canvas.Children.Remove(last);
        if (_stepCounter > 1 && last.Tag as string == "step")
            _stepCounter--;
        DrawingsChanged?.Invoke(_elements.Count > 0);
    }

    public void ClearAll()
    {
        CommitActiveTextBox();
        CancelActiveStroke();
        _elements.Clear();
        _canvas.Children.Clear();
        _stepCounter = 1;
        DrawingsChanged?.Invoke(false);
    }

    private void ApplyToolInteractivity()
    {
        bool passThrough = _tool == OverlayTool.Pointer && !_whiteboardActive;
        NativeMethods.SetClickThrough(this, passThrough);

        if (_whiteboardActive)
        {
            _canvas.Background = new SolidColorBrush(Color.FromRgb(0x16, 0x18, 0x1D));
        }
        else if (passThrough)
        {
            _canvas.Background = Brushes.Transparent;
        }
        else
        {
            // Virtually invisible 1/255 alpha fill receives mouse input reliably everywhere
            _canvas.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        }

        Cursor = passThrough
            ? Cursors.Arrow
            : _tool == OverlayTool.Eraser
                ? Cursors.No
                : _tool == OverlayTool.Text
                    ? Cursors.IBeam
                    : Cursors.Cross;

        UpdateEscapeHotkey();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == EscHotkeyId)
        {
            if (HandleEscapeKey())
                handled = true;
        }
        return IntPtr.Zero;
    }

    private void UpdateEscapeHotkey()
    {
        bool shouldRegister = IsVisible && (_tool != OverlayTool.Pointer || _whiteboardActive);
        if (shouldRegister)
            RegisterEscapeHotkey();
        else
            UnregisterEscapeHotkey();
    }

    private void RegisterEscapeHotkey()
    {
        if (_escHotkeyRegistered) return;
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            _escHotkeyRegistered = NativeMethods.RegisterHotKey(
                hwnd,
                EscHotkeyId,
                NativeMethods.MOD_NOREPEAT,
                NativeMethods.VK_ESCAPE);
        }
        catch { }
    }

    private void UnregisterEscapeHotkey()
    {
        if (!_escHotkeyRegistered) return;
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
                NativeMethods.UnregisterHotKey(hwnd, EscHotkeyId);
        }
        catch { }
        _escHotkeyRegistered = false;
    }

    private void CancelActiveTextBox()
    {
        if (_activeTextBox == null) return;
        var tb = _activeTextBox;
        _activeTextBox = null;
        _canvas.Children.Remove(tb);
    }

    private void CancelActiveStroke()
    {
        if (!_isDrawing) return;
        _isDrawing = false;
        if (_canvas.IsMouseCaptured)
            _canvas.ReleaseMouseCapture();
        if (_activeShape != null)
        {
            _canvas.Children.Remove(_activeShape);
            _activeShape = null;
        }
        _activePolyline = null;
    }

    private bool HandleEscapeKey()
    {
        if (_activeTextBox != null)
        {
            CancelActiveTextBox();
            return true;
        }
        if (_isDrawing)
        {
            CancelActiveStroke();
            return true;
        }
        if (_tool != OverlayTool.Pointer)
        {
            _tool = OverlayTool.Pointer;
            ApplyToolInteractivity();
            ToolChanged?.Invoke(_tool);
            return true;
        }
        if (_whiteboardActive)
        {
            _whiteboardActive = false;
            ApplyToolInteractivity();
            WhiteboardChanged?.Invoke(false);
            return true;
        }
        return false;
    }

    private void OnCanvasRightMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_isDrawing || _activeTextBox != null)
        {
            HandleEscapeKey();
            e.Handled = true;
        }
    }

    private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_tool == OverlayTool.Pointer) return;
        UserInteracted?.Invoke();
        Focus();
        var pt = e.GetPosition(_canvas);

        if (_tool == OverlayTool.Text)
        {
            CommitActiveTextBox();
            SpawnTextBox(pt);
            return;
        }

        if (_tool == OverlayTool.Step)
        {
            AddStepBadge(pt, _stepCounter++);
            DrawingsChanged?.Invoke(true);
            return;
        }

        if (_tool == OverlayTool.Eraser)
        {
            EraseAt(pt);
            _isDrawing = true;
            _canvas.CaptureMouse();
            return;
        }

        _isDrawing = true;
        _startPoint = pt;
        _lastPoint = pt;
        _canvas.CaptureMouse();

        if (_tool == OverlayTool.Pen || _tool == OverlayTool.Highlight)
        {
            bool isHighlight = _tool == OverlayTool.Highlight;
            var strokeColor = isHighlight
                ? Color.FromArgb(105, _color.R, _color.G, _color.B)
                : _color;

            var poly = new Polyline
            {
                Stroke = new SolidColorBrush(strokeColor),
                StrokeThickness = isHighlight ? Math.Max(10.0, _strokeThickness * 2.2) : _strokeThickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = true
            };
            poly.Points.Add(pt);
            _activePolyline = poly;
            _activeShape = poly;
            _canvas.Children.Add(poly);
        }
        else
        {
            var shape = BuildPreviewShape(pt, pt);
            _activeShape = shape;
            if (shape != null) _canvas.Children.Add(shape);
        }
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDrawing || _tool == OverlayTool.Pointer) return;
        UserInteracted?.Invoke();
        var pt = e.GetPosition(_canvas);

        if (_tool == OverlayTool.Eraser)
        {
            EraseAt(pt);
            return;
        }

        if (_activePolyline != null)
        {
            // Skip duplicate sub-pixel points for smoother curves & better perf
            double dx = pt.X - _lastPoint.X;
            double dy = pt.Y - _lastPoint.Y;
            if (dx * dx + dy * dy >= 2.25)
            {
                _activePolyline.Points.Add(pt);
                _lastPoint = pt;
            }
            return;
        }

        bool constrain = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        var adjusted = constrain ? ConstrainPoint(_startPoint, pt, _tool) : pt;
        _lastPoint = adjusted;

        if (_activeShape != null) _canvas.Children.Remove(_activeShape);
        _activeShape = BuildPreviewShape(_startPoint, adjusted);
        if (_activeShape != null) _canvas.Children.Add(_activeShape);
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDrawing) return;
        _isDrawing = false;
        if (_canvas.IsMouseCaptured)
            _canvas.ReleaseMouseCapture();

        if (_activeShape != null && _tool != OverlayTool.Eraser)
        {
            bool isShape = _tool is OverlayTool.Rect or OverlayTool.Circle or OverlayTool.Line or OverlayTool.Arrow;
            double dist = (_lastPoint - _startPoint).Length;
            if (isShape && dist < 4.0)
            {
                // Ignore accidental single-click zero-size shapes
                _canvas.Children.Remove(_activeShape);
            }
            else
            {
                _elements.Add(_activeShape);
                DrawingsChanged?.Invoke(true);
            }
        }
        _activePolyline = null;
        _activeShape = null;
    }

    private static Point ConstrainPoint(Point start, Point end, OverlayTool tool)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;

        if (tool is OverlayTool.Rect or OverlayTool.Circle)
        {
            double side = Math.Max(Math.Abs(dx), Math.Abs(dy));
            return new Point(start.X + Math.Sign(dx == 0 ? 1 : dx) * side, start.Y + Math.Sign(dy == 0 ? 1 : dy) * side);
        }

        if (tool is OverlayTool.Line or OverlayTool.Arrow)
        {
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1.0) return end;
            double angle = Math.Atan2(dy, dx);
            double snapped = Math.Round(angle / (Math.PI / 4.0)) * (Math.PI / 4.0);
            return new Point(start.X + Math.Cos(snapped) * len, start.Y + Math.Sin(snapped) * len);
        }

        return end;
    }

    private void SpawnTextBox(Point pt)
    {
        double fontSize = Math.Max(14, _strokeThickness * 3.0 + 6);
        var tb = new TextBox
        {
            MinWidth = 110,
            FontSize = fontSize,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(_color),
            Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x16, 0x18, 0x1D)),
            BorderBrush = new SolidColorBrush(_color),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 2, 6, 2),
            AcceptsReturn = false
        };
        Canvas.SetLeft(tb, pt.X);
        Canvas.SetTop(tb, pt.Y - fontSize * 0.65);
        tb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitActiveTextBox();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CancelActiveTextBox();
                e.Handled = true;
            }
        };
        tb.TextChanged += (_, _) => UserInteracted?.Invoke();
        tb.LostFocus += (_, _) => CommitActiveTextBox();

        _activeTextBox = tb;
        _canvas.Children.Add(tb);
        Activate();
        tb.Focus();
    }

    private void CommitActiveTextBox()
    {
        if (_activeTextBox == null) return;
        var tb = _activeTextBox;
        _activeTextBox = null;

        double left = Canvas.GetLeft(tb);
        double top = Canvas.GetTop(tb);
        string text = tb.Text.Trim();
        _canvas.Children.Remove(tb);

        if (string.IsNullOrEmpty(text)) return;

        var label = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xB8, 0x11, 0x13, 0x18)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(0.5),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(7, 3, 7, 3),
            IsHitTestVisible = true,
            Child = new TextBlock
            {
                Text = text,
                FontSize = tb.FontSize,
                FontWeight = FontWeights.SemiBold,
                Foreground = tb.Foreground
            }
        };
        Canvas.SetLeft(label, left);
        Canvas.SetTop(label, top);
        _canvas.Children.Add(label);
        _elements.Add(label);
        DrawingsChanged?.Invoke(true);
    }

    private void AddStepBadge(Point pt, int num)
    {
        double size = Math.Clamp(24 + _strokeThickness * 1.4, 26, 42);
        var grid = new Grid
        {
            Width = size,
            Height = size,
            Tag = "step",
            IsHitTestVisible = true
        };
        grid.Children.Add(new Ellipse
        {
            Fill = new SolidColorBrush(_color),
            Stroke = Brushes.White,
            StrokeThickness = 2
        });
        grid.Children.Add(new TextBlock
        {
            Text = num.ToString(),
            FontSize = Math.Max(12, size * 0.46),
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
        Canvas.SetLeft(grid, pt.X - size / 2.0);
        Canvas.SetTop(grid, pt.Y - size / 2.0);
        _canvas.Children.Add(grid);
        _elements.Add(grid);
    }

    private FrameworkElement? BuildPreviewShape(Point start, Point end)
    {
        var brush = new SolidColorBrush(_color);
        double x = Math.Min(start.X, end.X);
        double y = Math.Min(start.Y, end.Y);
        double w = Math.Abs(end.X - start.X);
        double h = Math.Abs(end.Y - start.Y);

        switch (_tool)
        {
            case OverlayTool.Rect:
            {
                var rect = new Rectangle
                {
                    Width = Math.Max(2, w),
                    Height = Math.Max(2, h),
                    Stroke = brush,
                    StrokeThickness = _strokeThickness,
                    RadiusX = 3,
                    RadiusY = 3,
                    IsHitTestVisible = true
                };
                Canvas.SetLeft(rect, x);
                Canvas.SetTop(rect, y);
                return rect;
            }
            case OverlayTool.Circle:
            {
                var ellipse = new Ellipse
                {
                    Width = Math.Max(2, w),
                    Height = Math.Max(2, h),
                    Stroke = brush,
                    StrokeThickness = _strokeThickness,
                    IsHitTestVisible = true
                };
                Canvas.SetLeft(ellipse, x);
                Canvas.SetTop(ellipse, y);
                return ellipse;
            }
            case OverlayTool.Line:
            {
                return new Line
                {
                    X1 = start.X,
                    Y1 = start.Y,
                    X2 = end.X,
                    Y2 = end.Y,
                    Stroke = brush,
                    StrokeThickness = _strokeThickness,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    IsHitTestVisible = true
                };
            }
            case OverlayTool.Arrow:
            {
                var group = new Canvas { IsHitTestVisible = true };
                double dx = end.X - start.X;
                double dy = end.Y - start.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                double headLen = Math.Max(12, 10 + _strokeThickness * 2.1);

                Point shaftEnd = end;
                if (len > headLen * 0.7)
                {
                    double shrink = headLen * 0.65;
                    shaftEnd = new Point(
                        end.X - (dx / len) * shrink,
                        end.Y - (dy / len) * shrink);
                }

                group.Children.Add(new Line
                {
                    X1 = start.X,
                    Y1 = start.Y,
                    X2 = shaftEnd.X,
                    Y2 = shaftEnd.Y,
                    Stroke = brush,
                    StrokeThickness = _strokeThickness,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Flat
                });

                if (len > 6)
                {
                    double angle = Math.Atan2(dy, dx);
                    double headAngle = Math.PI / 6.2;
                    var p1 = new Point(
                        end.X - headLen * Math.Cos(angle - headAngle),
                        end.Y - headLen * Math.Sin(angle - headAngle));
                    var p2 = new Point(
                        end.X - headLen * Math.Cos(angle + headAngle),
                        end.Y - headLen * Math.Sin(angle + headAngle));
                    group.Children.Add(new Polygon
                    {
                        Fill = brush,
                        StrokeLineJoin = PenLineJoin.Round,
                        Points = new PointCollection { end, p1, p2 }
                    });
                }
                return group;
            }
            default:
                return null;
        }
    }

    private void EraseAt(Point pt)
    {
        double radius = Math.Max(16, _strokeThickness * 2.2);
        var hit = new EllipseGeometry(pt, radius, radius);
        FrameworkElement? toRemove = null;

        VisualTreeHelper.HitTest(
            _canvas,
            null,
            result =>
            {
                DependencyObject? current = result.VisualHit;
                while (current != null && current != _canvas)
                {
                    if (current is FrameworkElement fe && _elements.Contains(fe))
                    {
                        toRemove = fe;
                        return HitTestResultBehavior.Stop;
                    }
                    current = VisualTreeHelper.GetParent(current);
                }
                return HitTestResultBehavior.Continue;
            },
            new GeometryHitTestParameters(hit));

        if (toRemove != null)
        {
            _elements.Remove(toRemove);
            _canvas.Children.Remove(toRemove);
            DrawingsChanged?.Invoke(_elements.Count > 0);
        }
    }
}
