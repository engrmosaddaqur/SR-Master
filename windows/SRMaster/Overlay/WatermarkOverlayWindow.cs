using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SRMaster.Overlay;

/// <summary>
/// Click-through corner watermark badge (visible inside recordings) for custom branding.
/// </summary>
public sealed class WatermarkOverlayWindow : Window
{
    private readonly TextBlock _text;

    public WatermarkOverlayWindow()
    {
        Title = "SR Master Watermark";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        IsHitTestVisible = false;

        _text = new TextBlock
        {
            Text = "SR Master",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(0xD8, 0xF8, 0xFA, 0xFC))
        };

        var badge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x78, 0x0F, 0x17, 0x2A)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(9, 4, 9, 4),
            Child = _text
        };

        Content = badge;

        SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(this, noActivate: true);
            NativeMethods.SetClickThrough(this, true);
        };
    }

    public void UpdateText(string text)
    {
        _text.Text = string.IsNullOrWhiteSpace(text) ? "" : text.Trim();
        if (string.IsNullOrWhiteSpace(_text.Text))
        {
            Hide();
            return;
        }
        Show();
        UpdateLayout();
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 16;
        Top = area.Bottom - ActualHeight - 16;
    }
}
