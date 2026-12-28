using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SRMaster.Helpers;

namespace SRMaster.Overlay;

/// <summary>
/// Compact modal dialog for quick video Trim and animated GIF export inside SR Master.
/// </summary>
public sealed class MediaEditorDialog : Window
{
    public string? CreatedOutputPath { get; private set; }

    public MediaEditorDialog(string videoPath)
    {
        Title = "Quick Trim & GIF Export";
        Width = 360;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowStyle = WindowStyle.ToolWindow;
        ResizeMode = ResizeMode.NoResize;
        Background = new SolidColorBrush(Color.FromRgb(0x16, 0x18, 0x1F));
        Foreground = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(new TextBlock
        {
            Text = Path.GetFileName(videoPath),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 0, 12)
        });

        var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var startBox = MakeInput("0");
        var endBox = MakeInput("10");
        var sPanel = Labeled("Start (seconds)", startBox);
        var ePanel = Labeled("End (seconds)", endBox);
        Grid.SetColumn(sPanel, 0);
        Grid.SetColumn(ePanel, 2);
        row.Children.Add(sPanel);
        row.Children.Add(ePanel);
        root.Children.Add(row);

        var gifWidthRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        gifWidthRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        gifWidthRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        gifWidthRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var widthBox = MakeInput("640");
        var fpsBox = MakeInput("12");
        var wPanel = Labeled("GIF Width (px)", widthBox);
        var fPanel = Labeled("GIF FPS", fpsBox);
        Grid.SetColumn(wPanel, 0);
        Grid.SetColumn(fPanel, 2);
        gifWidthRow.Children.Add(wPanel);
        gifWidthRow.Children.Add(fPanel);
        root.Children.Add(gifWidthRow);

        var compressLabel = new TextBlock
        {
            Text = "Compress Profile",
            FontSize = 10.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0xA3)),
            Margin = new Thickness(0, 0, 0, 4)
        };
        root.Children.Add(compressLabel);
        var compressCombo = new ComboBox
        {
            Margin = new Thickness(0, 0, 0, 10),
            FontSize = 11
        };
        compressCombo.Items.Add(new ComboBoxItem { Content = "Share 720p (Small)", Tag = "share720", IsSelected = true });
        compressCombo.Items.Add(new ComboBoxItem { Content = "WhatsApp / Email (Tiny 480p)", Tag = "whatsapp" });
        compressCombo.Items.Add(new ComboBoxItem { Content = "Balanced 1080p", Tag = "balanced1080" });
        root.Children.Add(compressCombo);

        var statusText = new TextBlock
        {
            Text = "Uses FFmpeg (auto-bundled in installer).",
            FontSize = 10.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };
        root.Children.Add(statusText);

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var trimBtn = MakeButton("Trim", Color.FromRgb(0x0E, 0xA5, 0xE9));
        var gifBtn = MakeButton("GIF", Color.FromRgb(0x00, 0xC9, 0xA7));
        var compBtn = MakeButton("Compress", Color.FromRgb(0x7C, 0x5C, 0xFF));
        var cancelBtn = MakeButton("Close", Color.FromRgb(0x2E, 0x30, 0x38));
        cancelBtn.Click += (_, _) => Close();

        trimBtn.Click += async (_, _) =>
        {
            if (!double.TryParse(startBox.Text, out double s) || !double.TryParse(endBox.Text, out double e) || e <= s)
            {
                statusText.Text = "Enter valid start and end seconds (end > start).";
                return;
            }
            trimBtn.IsEnabled = gifBtn.IsEnabled = compBtn.IsEnabled = false;
            statusText.Text = "Trimming video...";
            var (ok, outPath, err) = await MediaTools.TrimVideoAsync(videoPath, s, e);
            trimBtn.IsEnabled = gifBtn.IsEnabled = compBtn.IsEnabled = true;
            if (ok)
            {
                CreatedOutputPath = outPath;
                statusText.Text = $"Saved: {Path.GetFileName(outPath)}";
            }
            else
            {
                statusText.Text = err;
            }
        };

        gifBtn.Click += async (_, _) =>
        {
            if (!double.TryParse(startBox.Text, out double s) || !double.TryParse(endBox.Text, out double e) || e <= s)
            {
                statusText.Text = "Enter valid start and end seconds (end > start).";
                return;
            }
            int w = int.TryParse(widthBox.Text, out int pw) ? pw : 640;
            int fps = int.TryParse(fpsBox.Text, out int pf) ? pf : 12;
            trimBtn.IsEnabled = gifBtn.IsEnabled = compBtn.IsEnabled = false;
            statusText.Text = "Exporting optimized animated GIF...";
            var (ok, outPath, err) = await MediaTools.ExportGifAsync(videoPath, s, e - s, w, fps);
            trimBtn.IsEnabled = gifBtn.IsEnabled = compBtn.IsEnabled = true;
            if (ok)
            {
                CreatedOutputPath = outPath;
                statusText.Text = $"GIF saved: {Path.GetFileName(outPath)}";
            }
            else
            {
                statusText.Text = err;
            }
        };

        compBtn.Click += async (_, _) =>
        {
            string profile = (compressCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "share720";
            trimBtn.IsEnabled = gifBtn.IsEnabled = compBtn.IsEnabled = false;
            statusText.Text = "Compressing video...";
            var (ok, outPath, err) = await MediaTools.CompressVideoAsync(videoPath, profile);
            trimBtn.IsEnabled = gifBtn.IsEnabled = compBtn.IsEnabled = true;
            if (ok)
            {
                CreatedOutputPath = outPath;
                long mb = new FileInfo(outPath).Length / 1024;
                statusText.Text = $"Compressed: {Path.GetFileName(outPath)} ({mb:N0} KB)";
            }
            else
            {
                statusText.Text = err;
            }
        };

        btnRow.Children.Add(trimBtn);
        btnRow.Children.Add(gifBtn);
        btnRow.Children.Add(compBtn);
        btnRow.Children.Add(cancelBtn);
        root.Children.Add(btnRow);

        Content = root;
    }

    private static StackPanel Labeled(string label, TextBox box)
    {
        var p = new StackPanel();
        p.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 10.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0xA3)),
            Margin = new Thickness(0, 0, 0, 4)
        });
        p.Children.Add(box);
        return p;
    }

    private static TextBox MakeInput(string initial) => new()
    {
        Text = initial,
        Background = new SolidColorBrush(Color.FromRgb(0x24, 0x26, 0x2C)),
        Foreground = Brushes.White,
        BorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0x3A, 0x44)),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(8, 5, 8, 5),
        FontFamily = new FontFamily("Consolas"),
        FontSize = 12
    };

    private static Button MakeButton(string label, Color bg) => new()
    {
        Content = label,
        Background = new SolidColorBrush(bg),
        Foreground = Brushes.White,
        BorderThickness = new Thickness(0),
        Padding = new Thickness(12, 6, 12, 6),
        Margin = new Thickness(6, 0, 0, 0),
        FontSize = 11.5,
        FontWeight = FontWeights.SemiBold,
        Cursor = System.Windows.Input.Cursors.Hand
    };
}
