using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SRMaster.Overlay;

/// <summary>
/// Win32 P/Invoke helpers for:
/// - Excluding floating control/toolbar windows from screen recording & screenshots
///   (WDA_EXCLUDEFROMCAPTURE = 0x11 on Windows 10 2004+ / Windows 11).
/// - Click-through pass-through mode on the transparent AnnotationOverlayWindow.
/// - Hiding floating overlay windows from Alt+Tab.
/// - Drawing the live mouse cursor into captured frames when ShowCursor is enabled.
/// </summary>
internal static class NativeMethods
{
    public const uint WDA_NONE = 0x00000000;
    public const uint WDA_MONITOR = 0x00000001;
    public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_NOACTIVATE = 0x08000000;

    public const int CURSOR_SHOWING = 0x00000001;
    public const uint DI_NORMAL = 0x0003;

    public const int WM_HOTKEY = 0x0312;
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_NOREPEAT = 0x4000;
    public const uint VK_ESCAPE = 0x1B;

    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_SHOWWINDOW = 0x0040;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CURSORINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int X,
        int Y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetCursorInfo(ref CURSORINFO pci);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool DrawIconEx(
        IntPtr hdc,
        int xLeft,
        int yTop,
        IntPtr hIcon,
        int cxWidth,
        int cyWidth,
        int istepIfAniCur,
        IntPtr hbrFlickerFreeDraw,
        uint diFlags);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern bool DeleteObject(IntPtr hObject);

    private static long GetWindowLongAuto(IntPtr hWnd, int index)
    {
        return IntPtr.Size == 8
            ? GetWindowLongPtr64(hWnd, index).ToInt64()
            : GetWindowLong32(hWnd, index);
    }

    private static void SetWindowLongAuto(IntPtr hWnd, int index, long value)
    {
        if (IntPtr.Size == 8)
            SetWindowLongPtr64(hWnd, index, new IntPtr(value));
        else
            SetWindowLong32(hWnd, index, unchecked((int)value));
    }

    /// <summary>
    /// Excludes the given WPF window from screen recordings and screenshots.
    /// Returns true if WDA_EXCLUDEFROMCAPTURE succeeded on this Windows build.
    /// </summary>
    public static bool ExcludeFromCapture(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return false;
            if (SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE))
                return true;
            // Fallback for older Windows 10 versions (< 2004)
            SetWindowDisplayAffinity(hwnd, WDA_MONITOR);
            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Hides a floating overlay window from Alt+Tab and prevents focus stealing.
    /// </summary>
    public static void ConfigureFloatingToolWindow(Window window, bool noActivate = false)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            long style = GetWindowLongAuto(hwnd, GWL_EXSTYLE);
            style |= WS_EX_TOOLWINDOW;
            if (noActivate) style |= WS_EX_NOACTIVATE;
            SetWindowLongAuto(hwnd, GWL_EXSTYLE, style);
        }
        catch
        {
            // Ignore on restricted desktop sessions
        }
    }

    /// <summary>
    /// Toggles WS_EX_TRANSPARENT so pointer clicks pass directly through to underlying apps.
    /// </summary>
    public static void SetClickThrough(Window window, bool enable)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            long style = GetWindowLongAuto(hwnd, GWL_EXSTYLE);
            if (enable)
                style |= WS_EX_TRANSPARENT;
            else
                style &= ~WS_EX_TRANSPARENT;
            SetWindowLongAuto(hwnd, GWL_EXSTYLE, style);
        }
        catch
        {
            // Ignore safely
        }
    }
}
