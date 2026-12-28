using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace SRMaster.Overlay;

/// <summary>
/// Draggable, resizable privacy redaction box that hides sensitive text (passwords, emails, keys)
/// inside live recordings. Intentionally NOT excluded from capture.
/// </summary>
public sealed class PrivacyBlurBoxWindow : Window
{
    public PrivacyBlurBoxWindow()
    {
        Title = "SR Master Privacy Redact";
        Width = 260;
        Height = 92;
        MinWidth = 80;
        MinHeight = 36;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - Width) / 2.0;
        Top = area.Top + (area.Height - Height) / 2.0;

        var label = new TextBlock
        {
            Text = "REDACTED · Drag to cover (Right-click to close)",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(0xD0, 0xE2, 0xE8, 0xF0)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(8)
        };

        var frame = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xF6, 0x0B, 0x0D, 0x12)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(8),
            Cursor = Cursors.SizeAll,
            Child = label
        };

        Content = frame;

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { Hide(); return; }
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        };

        var ctx = new ContextMenu();
        var opaqueItem = new MenuItem { Header = "Toggle Solid / Dark Frost" };
        bool solid = true;
        opaqueItem.Click += (_, _) =>
        {
            solid = !solid;
            frame.Background = new SolidColorBrush(solid
                ? Color.FromArgb(0xF6, 0x0B, 0x0D, 0x12)
                : Color.FromArgb(0xCC, 0x1E, 0x24, 0x33));
        };
        var hideItem = new MenuItem { Header = "Close Privacy Box (Ctrl+Alt+B)" };
        hideItem.Click += (_, _) => Hide();
        ctx.Items.Add(opaqueItem);
        ctx.Items.Add(hideItem);
        ContextMenu = ctx;

        SourceInitialized += (_, _) => NativeMethods.ConfigureFloatingToolWindow(this, noActivate: true);
    }
}

/// <summary>
/// Full-screen click-through dimmed spotlight with a glowing circular cutout around the cursor.
/// Visible in recordings for crisp tutorials and demos.
/// </summary>
public sealed class CursorSpotlightWindow : Window
{
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    private readonly CombinedGeometry _geo;
    private readonly EllipseGeometry _spot;
    private readonly Ellipse _ring;
    private readonly DispatcherTimer _timer;
    private const double Radius = 90.0;

    public CursorSpotlightWindow()
    {
        Title = "SR Master Spotlight";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        IsHitTestVisible = false;
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        var screenRect = new RectangleGeometry(new Rect(0, 0, Width, Height));
        _spot = new EllipseGeometry(new Point(Width / 2, Height / 2), Radius, Radius);
        _geo = new CombinedGeometry(GeometryCombineMode.Exclude, screenRect, _spot);

        var scrim = new System.Windows.Shapes.Path
        {
            Data = _geo,
            Fill = new SolidColorBrush(Color.FromArgb(0x88, 0x05, 0x07, 0x0B)),
            IsHitTestVisible = false
        };

        _ring = new Ellipse
        {
            Width = Radius * 2,
            Height = Radius * 2,
            Stroke = new SolidColorBrush(Color.FromArgb(0xCC, 0x0E, 0xA5, 0xE9)),
            StrokeThickness = 2,
            IsHitTestVisible = false
        };

        var canvas = new Canvas { IsHitTestVisible = false };
        canvas.Children.Add(scrim);
        canvas.Children.Add(_ring);
        Content = canvas;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        _timer.Tick += (_, _) => UpdatePosition();

        SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(this, noActivate: true);
            NativeMethods.SetClickThrough(this, true);
        };
    }

    public void Enable()
    {
        Show();
        UpdatePosition();
        _timer.Start();
    }

    public void Disable()
    {
        _timer.Stop();
        Hide();
    }

    private void UpdatePosition()
    {
        if (!GetCursorPos(out var pt)) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        double x = pt.X / dpi.DpiScaleX - Left;
        double y = pt.Y / dpi.DpiScaleY - Top;
        _spot.Center = new Point(x, y);
        Canvas.SetLeft(_ring, x - Radius);
        Canvas.SetTop(_ring, y - Radius);
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }
}

/// <summary>
/// Live floating 2x zoom magnifier lens tracking the mouse cursor (Ctrl+Alt+Z).
/// Excluded from itself via Win32 positioning offset so it avoids mirror recursion.
/// </summary>
public sealed class QuickZoomWindow : Window
{
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    private readonly System.Windows.Controls.Image _img;
    private readonly DispatcherTimer _timer;
    private const int LensSize = 210;
    private const int CaptureHalf = 52; // ~2x magnification

    public QuickZoomWindow()
    {
        Title = "SR Master Zoom";
        Width = LensSize;
        Height = LensSize;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        IsHitTestVisible = false;

        _img = new System.Windows.Controls.Image
        {
            Stretch = Stretch.Fill
        };

        var frame = new Border
        {
            CornerRadius = new CornerRadius(14),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9)),
            BorderThickness = new Thickness(2.2),
            Background = Brushes.Black,
            ClipToBounds = true,
            Child = _img
        };

        Content = frame;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += (_, _) => UpdateLens();

        SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(this, noActivate: true);
            NativeMethods.SetClickThrough(this, true);
        };
    }

    public void Enable()
    {
        Show();
        UpdateLens();
        _timer.Start();
    }

    public void Disable()
    {
        _timer.Stop();
        Hide();
    }

    private void UpdateLens()
    {
        if (!GetCursorPos(out var pt)) return;
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            // Offset lens neatly away from cursor so it never covers the point of interest
            var area = SystemParameters.WorkArea;
            double lx = pt.X / dpi.DpiScaleX + 26;
            double ly = pt.Y / dpi.DpiScaleY + 26;
            if (lx + LensSize > area.Right) lx = pt.X / dpi.DpiScaleX - LensSize - 26;
            if (ly + LensSize > area.Bottom) ly = pt.Y / dpi.DpiScaleY - LensSize - 26;
            Left = lx;
            Top = ly;

            int capSize = CaptureHalf * 2;
            using var bmp = new Bitmap(capSize, capSize, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(pt.X - CaptureHalf, pt.Y - CaptureHalf, 0, 0, new System.Drawing.Size(capSize, capSize), CopyPixelOperation.SourceCopy);
            }
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Bmp);
            ms.Position = 0;
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = ms;
            bi.EndInit();
            bi.Freeze();
            _img.Source = bi;
        }
        catch { }
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }
}
