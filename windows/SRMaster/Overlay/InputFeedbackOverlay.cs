using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SRMaster.Overlay;

/// <summary>
/// Shows subtle mouse-click ripples and pressed keyboard shortcuts (e.g. Ctrl + C)
/// during recordings. Fully click-through (WS_EX_TRANSPARENT) and visible inside recordings.
/// </summary>
public sealed class InputFeedbackOverlay : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int x; public int y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private readonly Dispatcher _dispatcher;
    private readonly HookProc _mouseProc;
    private readonly HookProc _keyProc;
    private IntPtr _mouseHook;
    private IntPtr _keyHook;

    private Window? _rippleWindow;
    private Canvas? _rippleCanvas;
    private Window? _keyHudWindow;
    private TextBlock? _keyHudText;
    private DispatcherTimer? _keyHideTimer;

    private bool _clickRipplesEnabled;
    private bool _keystrokesEnabled;

    public InputFeedbackOverlay(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _mouseProc = MouseCallback;
        _keyProc = KeyCallback;
    }

    public void Configure(bool clickRipples, bool keystrokes)
    {
        _clickRipplesEnabled = clickRipples;
        _keystrokesEnabled = keystrokes;

        if (_clickRipplesEnabled) EnsureMouseHook();
        else RemoveMouseHook();

        if (_keystrokesEnabled) EnsureKeyHook();
        else RemoveKeyHook();
    }

    private void EnsureMouseHook()
    {
        if (_mouseHook != IntPtr.Zero) return;
        EnsureRippleWindow();
        try
        {
            using var cur = Process.GetCurrentProcess();
            using var mod = cur.MainModule;
            _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, GetModuleHandle(mod?.ModuleName), 0);
        }
        catch { }
    }

    private void RemoveMouseHook()
    {
        if (_mouseHook != IntPtr.Zero)
        {
            try { UnhookWindowsHookEx(_mouseHook); } catch { }
            _mouseHook = IntPtr.Zero;
        }
        _rippleWindow?.Hide();
    }

    private void EnsureKeyHook()
    {
        if (_keyHook != IntPtr.Zero) return;
        EnsureKeyHudWindow();
        try
        {
            using var cur = Process.GetCurrentProcess();
            using var mod = cur.MainModule;
            _keyHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyProc, GetModuleHandle(mod?.ModuleName), 0);
        }
        catch { }
    }

    private void RemoveKeyHook()
    {
        if (_keyHook != IntPtr.Zero)
        {
            try { UnhookWindowsHookEx(_keyHook); } catch { }
            _keyHook = IntPtr.Zero;
        }
        _keyHideTimer?.Stop();
        _keyHudWindow?.Hide();
    }

    private IntPtr MouseCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _clickRipplesEnabled)
        {
            int msg = wParam.ToInt32();
            if (msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN)
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                bool right = msg == WM_RBUTTONDOWN;
                _dispatcher.BeginInvoke(() => ShowRipple(info.pt.x, info.pt.y, right));
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private IntPtr KeyCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _keystrokesEnabled)
        {
            int msg = wParam.ToInt32();
            if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
            {
                var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                var label = FormatKeyChord(info.vkCode);
                if (!string.IsNullOrEmpty(label))
                    _dispatcher.BeginInvoke(() => ShowKeystroke(label));
            }
        }
        return CallNextHookEx(_keyHook, nCode, wParam, lParam);
    }

    private static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private static string FormatKeyChord(uint vk)
    {
        // Ignore lone modifier keydowns
        if (vk is 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5 or 0x10 or 0x11 or 0x12 or 0x5B or 0x5C)
            return "";

        var parts = new List<string>();
        if (IsDown(0x11)) parts.Add("Ctrl");
        if (IsDown(0x12)) parts.Add("Alt");
        if (IsDown(0x10)) parts.Add("Shift");
        if (IsDown(0x5B) || IsDown(0x5C)) parts.Add("Win");

        string keyName = vk switch
        {
            0x0D => "Enter",
            0x1B => "Esc",
            0x09 => "Tab",
            0x20 => "Space",
            0x08 => "Backspace",
            0x2E => "Delete",
            0x25 => "←",
            0x26 => "↑",
            0x27 => "→",
            0x28 => "↓",
            >= 0x70 and <= 0x7B => $"F{vk - 0x6F}",
            >= 0x30 and <= 0x39 => ((char)vk).ToString(),
            >= 0x41 and <= 0x5A => ((char)vk).ToString(),
            _ => ""
        };

        if (string.IsNullOrEmpty(keyName)) return "";
        // Show only shortcuts or special navigation keys so normal typing stays uncluttered
        if (parts.Count == 0 && keyName.Length == 1) return "";
        parts.Add(keyName);
        return string.Join(" + ", parts);
    }

    private void EnsureRippleWindow()
    {
        if (_rippleWindow != null) return;
        _rippleCanvas = new Canvas { Background = Brushes.Transparent, IsHitTestVisible = false };
        var win = new Window
        {
            Title = "SR Master Click Ripples",
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            IsHitTestVisible = false,
            Left = SystemParameters.VirtualScreenLeft,
            Top = SystemParameters.VirtualScreenTop,
            Width = SystemParameters.VirtualScreenWidth,
            Height = SystemParameters.VirtualScreenHeight,
            Content = _rippleCanvas
        };
        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.SetClickThrough(win, true);
        };
        win.Show();
        _rippleWindow = win;
    }

    private void ShowRipple(int screenX, int screenY, bool rightClick)
    {
        if (_rippleWindow == null || _rippleCanvas == null) return;
        if (!_rippleWindow.IsVisible) _rippleWindow.Show();

        var dpi = VisualTreeHelper.GetDpi(_rippleWindow);
        double dipX = screenX / dpi.DpiScaleX - _rippleWindow.Left;
        double dipY = screenY / dpi.DpiScaleY - _rippleWindow.Top;
        const double maxSize = 48.0;

        var color = rightClick ? Color.FromRgb(0xF5, 0x9E, 0x0B) : Color.FromRgb(0x0E, 0xA5, 0xE9);
        var scale = new ScaleTransform(0.25, 0.25);
        var ring = new Ellipse
        {
            Width = maxSize,
            Height = maxSize,
            Stroke = new SolidColorBrush(color),
            StrokeThickness = 2.6,
            Fill = new SolidColorBrush(Color.FromArgb(0x30, color.R, color.G, color.B)),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = scale,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(ring, dipX - maxSize / 2.0);
        Canvas.SetTop(ring, dipY - maxSize / 2.0);
        _rippleCanvas.Children.Add(ring);

        var dur = TimeSpan.FromMilliseconds(360);
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.25, 1.0, dur) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.25, 1.0, dur) { EasingFunction = ease });
        var fade = new DoubleAnimation(0.95, 0.0, dur) { EasingFunction = ease };
        fade.Completed += (_, _) => _rippleCanvas?.Children.Remove(ring);
        ring.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private void EnsureKeyHudWindow()
    {
        if (_keyHudWindow != null) return;
        _keyHudText = new TextBlock
        {
            Text = "",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White
        };
        var badge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x16, 0x18, 0x1F)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9)),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 7, 14, 7),
            Child = _keyHudText
        };
        var win = new Window
        {
            Title = "SR Master Keystroke HUD",
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            IsHitTestVisible = false,
            Content = badge
        };
        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.SetClickThrough(win, true);
        };
        _keyHudWindow = win;
        _keyHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
        _keyHideTimer.Tick += (_, _) =>
        {
            _keyHideTimer.Stop();
            _keyHudWindow?.Hide();
        };
    }

    private void ShowKeystroke(string label)
    {
        if (_keyHudWindow == null || _keyHudText == null) return;
        _keyHudText.Text = label;
        _keyHudWindow.Show();
        _keyHudWindow.UpdateLayout();
        var area = SystemParameters.WorkArea;
        _keyHudWindow.Left = area.Left + (area.Width - _keyHudWindow.ActualWidth) / 2.0;
        _keyHudWindow.Top = area.Bottom - _keyHudWindow.ActualHeight - 54;
        _keyHideTimer?.Stop();
        _keyHideTimer?.Start();
    }

    public void Dispose()
    {
        RemoveMouseHook();
        RemoveKeyHook();
        try { _rippleWindow?.Close(); } catch { }
        try { _keyHudWindow?.Close(); } catch { }
        _rippleWindow = null;
        _keyHudWindow = null;
    }
}
