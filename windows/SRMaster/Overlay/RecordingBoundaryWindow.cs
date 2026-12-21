using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;

namespace SRMaster.Overlay;

/// <summary>
/// Click-through, always-on-top BLUE recording boundary frame shown along the exact physical
/// capture rectangle (Full Screen, Full Screen without Taskbar, or Custom Region).
/// Excluded from screen recording &amp; screenshots via WDA_EXCLUDEFROMCAPTURE so the user always
/// sees the active recording boundary without baking it into the video.
/// </summary>
public sealed class RecordingBoundaryWindow : Window
{
    private readonly Border _outerFrame;
    private readonly DispatcherTimer _previewTimer;
    private Rectangle _targetBounds;
    private bool _isPinnedForRecording;

    private static readonly Brush BlueBorderBrush = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB));
    private static readonly Brush BlueGlowBrush = new SolidColorBrush(Color.FromArgb(0xCC, 0x38, 0xBD, 0xF8));

    public RecordingBoundaryWindow()
    {
        Title = "SR Master Recording Boundary";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        IsHitTestVisible = false;

        // Inner bright cyan-blue hairline + crisp 3px royal blue outer border so it reads clearly on dark & light screens
        var innerHighlight = new Border
        {
            BorderBrush = BlueGlowBrush,
            BorderThickness = new Thickness(1),
            Background = Brushes.Transparent,
            IsHitTestVisible = false
        };

        _outerFrame = new Border
        {
            BorderBrush = BlueBorderBrush,
            BorderThickness = new Thickness(3),
            Background = Brushes.Transparent,
            IsHitTestVisible = false,
            Child = innerHighlight
        };

        Content = _outerFrame;

        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            if (!_isPinnedForRecording)
                Hide();
        };

        SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(this, noActivate: true);
            NativeMethods.SetClickThrough(this, true);
            NativeMethods.ExcludeFromCapture(this);
            ApplyPhysicalBounds();
        };
    }

    public void ShowForRecording(Rectangle physicalBounds)
    {
        _previewTimer.Stop();
        _isPinnedForRecording = true;
        _targetBounds = physicalBounds;
        Show();
        ApplyPhysicalBounds();
    }

    public void FlashPreview(Rectangle physicalBounds)
    {
        _targetBounds = physicalBounds;
        Show();
        ApplyPhysicalBounds();
        if (!_isPinnedForRecording)
        {
            _previewTimer.Stop();
            _previewTimer.Start();
        }
    }

    public void HideBoundary()
    {
        _isPinnedForRecording = false;
        _previewTimer.Stop();
        Hide();
    }

    private void ApplyPhysicalBounds()
    {
        if (_targetBounds.Width < 16 || _targetBounds.Height < 16) return;
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            NativeMethods.SetWindowPos(
                hwnd,
                NativeMethods.HWND_TOPMOST,
                _targetBounds.Left,
                _targetBounds.Top,
                _targetBounds.Width,
                _targetBounds.Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        }
        catch { }
    }
}
