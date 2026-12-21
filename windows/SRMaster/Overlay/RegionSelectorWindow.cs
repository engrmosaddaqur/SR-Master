using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SRMaster.Overlay;

/// <summary>
/// Full-screen translucent drag-to-select region overlay.
/// Returns selected physical pixel bounds (DPI-scaled) or null if cancelled with Esc.
/// </summary>
public sealed class RegionSelectorWindow : Window
{
    private readonly Canvas _canvas;
    private readonly Rectangle _selectionBox;
    private readonly Border _sizeBadge;
    private readonly TextBlock _sizeText;
    private Point _startDip;
    private bool _dragging;

    public Rect? SelectedPhysicalBounds { get; private set; }

    public RegionSelectorWindow(string? hintText = null)
    {
        Title = "Select Region";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(0x58, 0x0A, 0x0E, 0x16));
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Cursor = Cursors.Cross;
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        _canvas = new Canvas { Background = Brushes.Transparent };

        _selectionBox = new Rectangle
        {
            Stroke = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)),
            StrokeThickness = 2,
            Fill = new SolidColorBrush(Color.FromArgb(0x20, 0x25, 0x63, 0xEB)),
            Visibility = Visibility.Collapsed
        };

        _sizeText = new TextBlock
        {
            Foreground = Brushes.White,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold
        };
        _sizeBadge = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 3, 8, 3),
            Visibility = Visibility.Collapsed,
            Child = _sizeText
        };

        var hint = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE8, 0x1C, 0x1C, 0x1E)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3D)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 8, 16, 8),
            Child = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(hintText) ? "Drag to select recording region  ·  Esc to cancel" : hintText,
                Foreground = Brushes.White,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium
            }
        };
        Canvas.SetLeft(hint, Math.Max(20, (SystemParameters.PrimaryScreenWidth - 330) / 2.0));
        Canvas.SetTop(hint, 28);

        _canvas.Children.Add(_selectionBox);
        _canvas.Children.Add(_sizeBadge);
        _canvas.Children.Add(hint);
        Content = _canvas;

        SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(this, noActivate: false);
            NativeMethods.ExcludeFromCapture(this);
        };

        Loaded += (_, _) =>
        {
            Activate();
            Focus();
        };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                SelectedPhysicalBounds = null;
                DialogResult = false;
            }
        };

        _canvas.MouseLeftButtonDown += (_, e) =>
        {
            _dragging = true;
            _startDip = e.GetPosition(_canvas);
            _selectionBox.Visibility = Visibility.Visible;
            _sizeBadge.Visibility = Visibility.Visible;
            _canvas.CaptureMouse();
        };

        _canvas.MouseMove += (_, e) =>
        {
            if (!_dragging) return;
            var cur = e.GetPosition(_canvas);
            double x = Math.Min(_startDip.X, cur.X);
            double y = Math.Min(_startDip.Y, cur.Y);
            double w = Math.Abs(cur.X - _startDip.X);
            double h = Math.Abs(cur.Y - _startDip.Y);

            Canvas.SetLeft(_selectionBox, x);
            Canvas.SetTop(_selectionBox, y);
            _selectionBox.Width = w;
            _selectionBox.Height = h;

            var dpi = VisualTreeHelper.GetDpi(this);
            int pw = (int)Math.Round(w * dpi.DpiScaleX);
            int ph = (int)Math.Round(h * dpi.DpiScaleY);
            _sizeText.Text = $"{pw} × {ph}";
            Canvas.SetLeft(_sizeBadge, x);
            Canvas.SetTop(_sizeBadge, Math.Max(8, y - 28));
        };

        _canvas.MouseLeftButtonUp += (_, e) =>
        {
            if (!_dragging) return;
            _dragging = false;
            _canvas.ReleaseMouseCapture();

            var cur = e.GetPosition(_canvas);
            double x = Math.Min(_startDip.X, cur.X);
            double y = Math.Min(_startDip.Y, cur.Y);
            double w = Math.Abs(cur.X - _startDip.X);
            double h = Math.Abs(cur.Y - _startDip.Y);

            if (w >= 24 && h >= 24)
            {
                var p1 = PointToScreen(new Point(x, y));
                var p2 = PointToScreen(new Point(x + w, y + h));
                SelectedPhysicalBounds = new Rect(
                    Math.Round(p1.X),
                    Math.Round(p1.Y),
                    Math.Max(16, Math.Round(p2.X - p1.X)),
                    Math.Max(16, Math.Round(p2.Y - p1.Y)));
                DialogResult = true;
            }
            else
            {
                SelectedPhysicalBounds = null;
                DialogResult = false;
            }
        };
    }
}
