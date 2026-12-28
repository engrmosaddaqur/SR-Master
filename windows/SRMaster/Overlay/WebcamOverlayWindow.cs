using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using System.Windows.Input;
using System.Windows.Media;
using SRMaster.Helpers;
using Cursors = System.Windows.Input.Cursors;
using Panel = System.Windows.Forms.Panel;

namespace SRMaster.Overlay;

/// <summary>
/// Draggable floating webcam PiP overlay window powered by built-in Win32 avicap32.dll
/// (zero external NuGet packages required). Intentionally NOT excluded from capture
/// so the facecam appears cleanly inside recorded videos.
/// </summary>
public sealed class WebcamOverlayWindow : Window
{
    private const int WS_CHILD = 0x40000000;
    private const int WS_VISIBLE = 0x10000000;
    private const int WM_CAP_START = 0x0400;
    private const int WM_CAP_DRIVER_CONNECT = WM_CAP_START + 10;
    private const int WM_CAP_DRIVER_DISCONNECT = WM_CAP_START + 11;
    private const int WM_CAP_SET_PREVIEWRATE = WM_CAP_START + 52;
    private const int WM_CAP_SET_PREVIEW = WM_CAP_START + 50;
    private const int WM_CAP_SET_SCALE = WM_CAP_START + 53;

    [DllImport("avicap32.dll", EntryPoint = "capCreateCaptureWindowW", CharSet = CharSet.Unicode)]
    private static extern IntPtr CapCreateCaptureWindow(
        string lpszWindowName, int dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, int nID);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int nWidth, int nHeight, bool bRepaint);

    private readonly WindowsFormsHost _host;
    private readonly Panel _videoPanel;
    private readonly TextBlock _fallbackText;
    private IntPtr _capHwnd;
    private bool _connected;
    private bool _isCircle = true;
    private readonly Border _frame;

    public bool IsCameraConnected => _connected;

    public WebcamOverlayWindow()
    {
        Title = "SR Master Facecam";
        Width = 176;
        Height = 176;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Cursor = Cursors.SizeAll;

        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 20;
        Top = area.Bottom - Height - 20;

        _videoPanel = new Panel
        {
            BackColor = System.Drawing.Color.FromArgb(0x14, 0x16, 0x1C),
            Dock = DockStyle.Fill
        };
        _videoPanel.Resize += (_, _) =>
        {
            if (_capHwnd != IntPtr.Zero)
                MoveWindow(_capHwnd, 0, 0, _videoPanel.Width, _videoPanel.Height, true);
        };

        _host = new WindowsFormsHost
        {
            Child = _videoPanel,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };

        _fallbackText = new TextBlock
        {
            Text = "No webcam detected\n(Right-click to close)",
            FontSize = 11,
            TextAlignment = TextAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed
        };

        var root = new Grid();
        root.Children.Add(_host);
        root.Children.Add(_fallbackText);

        var closeChip = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x18, 0x1A, 0x22)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0x3A, 0x44)),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 6, 6, 0),
            Cursor = Cursors.Hand,
            ToolTip = "Hide Facecam",
            Child = new TextBlock
            {
                Text = "×",
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -1, 0, 0)
            }
        };
        closeChip.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            Hide();
        };
        root.Children.Add(closeChip);

        _frame = new Border
        {
            CornerRadius = new CornerRadius(88),
            Background = new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x1C)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9)),
            BorderThickness = new Thickness(2.5),
            ClipToBounds = true,
            Child = root
        };

        Content = _frame;

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                ToggleShape();
                return;
            }
            if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        };

        var ctx = new ContextMenu();
        var shapeItem = new MenuItem { Header = "Toggle Circle / Rounded Box" };
        shapeItem.Click += (_, _) => ToggleShape();
        var closeItem = new MenuItem { Header = "Hide Facecam" };
        closeItem.Click += (_, _) => Hide();
        ctx.Items.Add(shapeItem);
        ctx.Items.Add(closeItem);
        ContextMenu = ctx;

        SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(this, noActivate: true);
            StartCameraPreview();
        };

        Closed += (_, _) => StopCameraPreview();
    }

    public void ApplyTheme(bool transparentGlass)
    {
        _frame.BorderBrush = new SolidColorBrush(transparentGlass
            ? Color.FromArgb(0xCC, 0x38, 0xBD, 0xF8)
            : Color.FromRgb(0x0E, 0xA5, 0xE9));
    }

    private void ToggleShape()
    {
        _isCircle = !_isCircle;
        if (_isCircle)
        {
            Width = 176;
            Height = 176;
            _frame.CornerRadius = new CornerRadius(88);
        }
        else
        {
            Width = 224;
            Height = 148;
            _frame.CornerRadius = new CornerRadius(14);
        }
    }

    private void StartCameraPreview()
    {
        try
        {
            _videoPanel.CreateControl();
            _capHwnd = CapCreateCaptureWindow(
                "SRMasterCam",
                WS_CHILD | WS_VISIBLE,
                0, 0,
                Math.Max(160, _videoPanel.Width),
                Math.Max(120, _videoPanel.Height),
                _videoPanel.Handle,
                0);

            if (_capHwnd == IntPtr.Zero)
            {
                ShowFallback();
                return;
            }

            // Connect to default camera device (index 0)
            var res = SendMessage(_capHwnd, WM_CAP_DRIVER_CONNECT, IntPtr.Zero, IntPtr.Zero);
            if (res == IntPtr.Zero)
            {
                DestroyWindow(_capHwnd);
                _capHwnd = IntPtr.Zero;
                ShowFallback();
                return;
            }

            SendMessage(_capHwnd, WM_CAP_SET_SCALE, new IntPtr(1), IntPtr.Zero);
            SendMessage(_capHwnd, WM_CAP_SET_PREVIEWRATE, new IntPtr(33), IntPtr.Zero);
            SendMessage(_capHwnd, WM_CAP_SET_PREVIEW, new IntPtr(1), IntPtr.Zero);
            _connected = true;
            _host.Visibility = Visibility.Visible;
            _fallbackText.Visibility = Visibility.Collapsed;
            AppLogger.Info("Webcam PiP preview connected.");
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Webcam PiP unavailable: {ex.Message}");
            ShowFallback();
        }
    }

    private void ShowFallback()
    {
        _connected = false;
        _host.Visibility = Visibility.Collapsed;
        _fallbackText.Visibility = Visibility.Visible;
    }

    public void StopCameraPreview()
    {
        try
        {
            if (_capHwnd != IntPtr.Zero)
            {
                if (_connected)
                    SendMessage(_capHwnd, WM_CAP_DRIVER_DISCONNECT, IntPtr.Zero, IntPtr.Zero);
                DestroyWindow(_capHwnd);
                _capHwnd = IntPtr.Zero;
            }
            _connected = false;
        }
        catch { }
    }
}
