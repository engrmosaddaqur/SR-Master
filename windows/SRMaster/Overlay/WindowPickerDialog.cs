using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SRMaster.Overlay;

public sealed record WindowChoice(IntPtr Handle, string Title);

/// <summary>
/// Lists visible top-level desktop windows so the user can lock recording onto a single app window.
/// </summary>
public sealed class WindowPickerDialog : Window
{
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    public WindowChoice? SelectedWindow { get; private set; }

    public static List<WindowChoice> ListOpenWindows(IntPtr excludeHandle)
    {
        var list = new List<WindowChoice>();
        EnumWindows((hWnd, _) =>
        {
            if (hWnd == excludeHandle || !IsWindowVisible(hWnd) || IsIconic(hWnd))
                return true;
            int len = GetWindowTextLength(hWnd);
            if (len <= 0) return true;
            var sb = new StringBuilder(len + 1);
            GetWindowText(hWnd, sb, sb.Capacity);
            var title = sb.ToString().Trim();
            if (string.IsNullOrEmpty(title) || title == "Program Manager" || title.StartsWith("SR Master"))
                return true;
            if (GetWindowRect(hWnd, out var r) && (r.Right - r.Left) >= 120 && (r.Bottom - r.Top) >= 80)
            {
                list.Add(new WindowChoice(hWnd, title));
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public WindowPickerDialog(IntPtr excludeHandle)
    {
        Title = "Select Window to Record";
        Width = 380;
        Height = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowStyle = WindowStyle.ToolWindow;
        ResizeMode = ResizeMode.NoResize;
        Background = new SolidColorBrush(Color.FromRgb(0x16, 0x18, 0x1F));
        Foreground = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");

        var root = new DockPanel { Margin = new Thickness(12) };
        var header = new TextBlock
        {
            Text = "Pick an open window to lock recording onto:",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0xA1, 0xA1, 0xAA)),
            Margin = new Thickness(0, 0, 0, 8)
        };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var listBox = new ListBox
        {
            Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x20, 0x28)),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0x3A, 0x44)),
            BorderThickness = new Thickness(1),
            FontSize = 11.5
        };

        var windows = ListOpenWindows(excludeHandle);
        foreach (var w in windows)
        {
            listBox.Items.Add(new ListBoxItem
            {
                Content = w.Title,
                Tag = w,
                Padding = new Thickness(8, 5, 8, 5)
            });
        }

        if (listBox.Items.Count > 0)
            listBox.SelectedIndex = 0;

        listBox.MouseDoubleClick += (_, _) =>
        {
            if (listBox.SelectedItem is ListBoxItem item && item.Tag is WindowChoice wc)
            {
                SelectedWindow = wc;
                DialogResult = true;
                Close();
            }
        };

        var btnRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0)
        };
        DockPanel.SetDock(btnRow, Dock.Bottom);

        var okBtn = new Button
        {
            Content = "Lock Window",
            Background = new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(0, 0, 6, 0),
            FontWeight = FontWeights.SemiBold,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        okBtn.Click += (_, _) =>
        {
            if (listBox.SelectedItem is ListBoxItem item && item.Tag is WindowChoice wc)
            {
                SelectedWindow = wc;
                DialogResult = true;
                Close();
            }
        };

        var cancelBtn = new Button
        {
            Content = "Cancel",
            Background = new SolidColorBrush(Color.FromRgb(0x2E, 0x30, 0x38)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(12, 6, 12, 6),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        cancelBtn.Click += (_, _) => Close();

        btnRow.Children.Add(okBtn);
        btnRow.Children.Add(cancelBtn);
        root.Children.Add(btnRow);
        root.Children.Add(listBox);
        Content = root;
    }
}
