using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace SRMaster.Overlay;

/// <summary>
/// Full-center non-intrusive countdown overlay (3s / 5s / 10s) before recording starts.
/// Excluded from capture via WDA_EXCLUDEFROMCAPTURE.
/// </summary>
public sealed class CountdownOverlayWindow : Window
{
    private readonly TextBlock _numText;
    private readonly ScaleTransform _scale;

    public CountdownOverlayWindow()
    {
        Title = "SR Master Countdown";
        Width = 148;
        Height = 148;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _scale = new ScaleTransform(1.0, 1.0);
        _numText = new TextBlock
        {
            Text = "3",
            FontSize = 64,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var hint = new TextBlock
        {
            Text = "ESC to cancel",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 14),
            VerticalAlignment = VerticalAlignment.Bottom
        };

        var grid = new Grid();
        grid.Children.Add(_numText);
        grid.Children.Add(hint);

        Content = new Border
        {
            Width = 136,
            Height = 136,
            CornerRadius = new CornerRadius(68),
            Background = new SolidColorBrush(Color.FromArgb(0xE8, 0x16, 0x18, 0x1F)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9)),
            BorderThickness = new Thickness(3),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = _scale,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 20, ShadowDepth = 2, Opacity = 0.55 },
            Child = grid
        };

        SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(this, noActivate: true);
            NativeMethods.ExcludeFromCapture(this);
        };
    }

    public static async Task<bool> RunCountdownAsync(int seconds, CancellationToken ct)
    {
        if (seconds <= 0) return true;

        var win = new CountdownOverlayWindow();
        bool cancelled = false;
        win.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) cancelled = true;
        };
        win.MouseLeftButtonDown += (_, _) => cancelled = true;

        try
        {
            win.Show();
            for (int remaining = seconds; remaining >= 1; remaining--)
            {
                if (ct.IsCancellationRequested || cancelled) return false;
                win._numText.Text = remaining.ToString();
                var pop = new DoubleAnimation(1.18, 1.0, TimeSpan.FromMilliseconds(320))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                win._scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
                win._scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);

                for (int slice = 0; slice < 20; slice++)
                {
                    if (ct.IsCancellationRequested || cancelled) return false;
                    await Task.Delay(50, ct);
                }
            }
            return !cancelled && !ct.IsCancellationRequested;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            try { win.Close(); } catch { }
        }
    }
}
