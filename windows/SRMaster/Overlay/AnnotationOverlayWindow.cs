using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SRMaster.Overlay;

public enum OverlayTool
{
    Pointer,
    Pen,
    Highlight,
    Arrow,
    Rect,
    Circle,
    Triangle,
    Eraser
}

/// <summary>
/// Full-screen transparent annotation canvas for live screen marking.
/// Intentionally NOT excluded from capture so every drawing (pen, highlighter,
/// arrow, rectangle, circle, triangle) IS genuinely captured in the recorded video.
/// In Pointer mode, WS_EX_TRANSPARENT lets clicks pass straight through to apps below.
/// </summary>
public sealed class AnnotationOverlayWindow : Window
{
    private readonly Canvas _canvas;
    private readonly List<FrameworkElement> _elements = new();
    private OverlayTool _tool = OverlayTool.Pointer;
    private Color _color = Color.FromRgb(0xFF, 0x45, 0x45);
    private bool _isDrawing;
    private Point _startPoint;
    private Polyline? _activePolyline;
    private FrameworkElement? _activeShape;

    public bool HasDrawings => _elements.Count > 0;
    public OverlayTool CurrentTool => _tool;

    public AnnotationOverlayWindow()
    {
        Title = "SR Master Annotation Canvas";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
        Cursor = Cursors.Arrow;

        _canvas = new Canvas
        {
            Background = Brushes.Transparent,
            IsHitTestVisible = true
        };
        Content = _canvas;

        SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(this, noActivate: true);
            // Intentionally do NOT call ExcludeFromCapture(this) so live markings
            // ARE visible inside the recorded video!
            ApplyToolInteractivity();
        };

        _canvas.MouseLeftButtonDown += OnCanvasMouseDown;
        _canvas.MouseMove += OnCanvasMouseMove;
        _canvas.MouseLeftButtonUp += OnCanvasMouseUp;
    }

    public void SetTool(OverlayTool tool)
    {
        _tool = tool;
        ApplyToolInteractivity();
    }

    public void SetColor(Color color)
    {
        _color = color;
    }

    public void Undo()
    {
        if (_elements.Count == 0) return;
        var last = _elements[^1];
        _elements.RemoveAt(_elements.Count - 1);
        _canvas.Children.Remove(last);
    }

    public void ClearAll()
    {
        _elements.Clear();
        _canvas.Children.Clear();
        _activePolyline = null;
        _activeShape = null;
        _isDrawing = false;
    }

    private void ApplyToolInteractivity()
    {
        bool passThrough = _tool == OverlayTool.Pointer;
        NativeMethods.SetClickThrough(this, passThrough);
        // Virtually invisible 1/255 alpha fill guarantees WPF receives mouse input
        // across the entire screen when drawing, while remaining completely invisible.
        _canvas.Background = passThrough
            ? Brushes.Transparent
            : new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        Cursor = passThrough ? Cursors.Arrow : (_tool == OverlayTool.Eraser ? Cursors.No : Cursors.Cross);
    }

    private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_tool == OverlayTool.Pointer) return;
        var pt = e.GetPosition(_canvas);

        if (_tool == OverlayTool.Eraser)
        {
            EraseAt(pt);
            _isDrawing = true;
            _canvas.CaptureMouse();
            return;
        }

        _isDrawing = true;
        _startPoint = pt;
        _canvas.CaptureMouse();

        if (_tool == OverlayTool.Pen || _tool == OverlayTool.Highlight)
        {
            bool isHighlight = _tool == OverlayTool.Highlight;
            var strokeColor = isHighlight
                ? Color.FromArgb(110, _color.R, _color.G, _color.B)
                : _color;

            var poly = new Polyline
            {
                Stroke = new SolidColorBrush(strokeColor),
                StrokeThickness = isHighlight ? 20 : 4,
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
            if (shape != null)
            {
                _canvas.Children.Add(shape);
            }
        }
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDrawing || _tool == OverlayTool.Pointer) return;
        var pt = e.GetPosition(_canvas);

        if (_tool == OverlayTool.Eraser)
        {
            EraseAt(pt);
            return;
        }

        if (_activePolyline != null)
        {
            _activePolyline.Points.Add(pt);
            return;
        }

        if (_activeShape != null)
        {
            _canvas.Children.Remove(_activeShape);
        }
        _activeShape = BuildPreviewShape(_startPoint, pt);
        if (_activeShape != null)
        {
            _canvas.Children.Add(_activeShape);
        }
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDrawing) return;
        _isDrawing = false;
        _canvas.ReleaseMouseCapture();

        if (_activeShape != null && _tool != OverlayTool.Eraser)
        {
            _elements.Add(_activeShape);
        }
        _activePolyline = null;
        _activeShape = null;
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
                    StrokeThickness = 4,
                    RadiusX = 4,
                    RadiusY = 4,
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
                    StrokeThickness = 4,
                    IsHitTestVisible = true
                };
                Canvas.SetLeft(ellipse, x);
                Canvas.SetTop(ellipse, y);
                return ellipse;
            }
            case OverlayTool.Triangle:
            {
                var poly = new Polygon
                {
                    Stroke = brush,
                    StrokeThickness = 4,
                    StrokeLineJoin = PenLineJoin.Round,
                    IsHitTestVisible = true,
                    Points = new PointCollection
                    {
                        new Point(x + w / 2, y),
                        new Point(x + w, y + h),
                        new Point(x, y + h)
                    }
                };
                return poly;
            }
            case OverlayTool.Arrow:
            {
                var group = new Canvas { IsHitTestVisible = true };
                var line = new Line
                {
                    X1 = start.X,
                    Y1 = start.Y,
                    X2 = end.X,
                    Y2 = end.Y,
                    Stroke = brush,
                    StrokeThickness = 4,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                };
                group.Children.Add(line);

                double dx = end.X - start.X;
                double dy = end.Y - start.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len > 8)
                {
                    double angle = Math.Atan2(dy, dx);
                    double headLen = 18;
                    double headAngle = Math.PI / 6.0;
                    var p1 = new Point(
                        end.X - headLen * Math.Cos(angle - headAngle),
                        end.Y - headLen * Math.Sin(angle - headAngle));
                    var p2 = new Point(
                        end.X - headLen * Math.Cos(angle + headAngle),
                        end.Y - headLen * Math.Sin(angle + headAngle));

                    var head = new Polygon
                    {
                        Fill = brush,
                        Points = new PointCollection { end, p1, p2 }
                    };
                    group.Children.Add(head);
                }
                return group;
            }
            default:
                return null;
        }
    }

    private void EraseAt(Point pt)
    {
        var hit = new EllipseGeometry(pt, 18, 18);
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
        }
    }
}
