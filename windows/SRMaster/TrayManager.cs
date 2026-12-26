using System;
using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using Microsoft.Win32;
using Application = System.Windows.Application;

namespace SRMaster;

/// <summary>
/// Manages per-user Windows Startup registration (HKCU\...\Run) so SR Master launches
/// automatically in the Windows System Tray after install and on every login.
/// </summary>
internal static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "SRMaster";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var val = key?.GetValue(ValueName) as string;
            return !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public static void SetEnabled(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key == null) return;

            if (enable)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(ValueName, $"\"{exePath}\" --tray");
                }
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch { }
    }
}

/// <summary>
/// Windows System Tray (notification area / overflow ^ menu) controller using NotifyIcon
/// with a dark Windows 11-styled context menu, live recording status tooltip, and click-to-restore.
/// </summary>
internal sealed class TrayManager : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon? _appIcon;
    private readonly ToolStripMenuItem _openItem;
    private readonly ToolStripMenuItem _recordItem;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _shotItem;
    private readonly ToolStripMenuItem _regionShotItem;
    private readonly ToolStripMenuItem _toolsItem;
    private readonly ToolStripMenuItem _bubbleItem;
    private readonly ToolStripMenuItem _videosItem;
    private readonly ToolStripMenuItem _shotsDirItem;
    private readonly ToolStripMenuItem _startupItem;
    private readonly ToolStripMenuItem _exitItem;
    private bool _balloonShown;

    public TrayManager(
        Action onOpen,
        Action onToggleRecord,
        Action onTogglePause,
        Action onScreenshot,
        Action onRegionScreenshot,
        Action onToggleTools,
        Action onToggleBubble,
        Action onOpenVideos,
        Action onOpenShots,
        Action onToggleStartup,
        Action onExit)
    {
        _appIcon = LoadAppIcon();

        var menu = new ContextMenuStrip
        {
            Renderer = new ToolStripProfessionalRenderer(new DarkTrayColorTable()),
            ForeColor = Color.FromArgb(0xF5, 0xF5, 0xF7),
            BackColor = Color.FromArgb(0x1E, 0x1F, 0x24),
            ShowImageMargin = false,
            Font = new Font("Segoe UI", 9.5f)
        };

        _openItem = MakeItem("Open SR Master", onOpen, bold: true);
        _recordItem = MakeItem("Start Recording", onToggleRecord);
        _pauseItem = MakeItem("Pause Recording", onTogglePause);
        _pauseItem.Visible = false;
        _shotItem = MakeItem("Screenshot & Copy (PNG)", onScreenshot);
        _regionShotItem = MakeItem("Screenshot — Select Region...", onRegionScreenshot);
        _toolsItem = MakeItem("Toggle Drawing Toolbar", onToggleTools);
        _bubbleItem = MakeItem("Toggle Floating Bubble", onToggleBubble);
        _videosItem = MakeItem("Open Videos Folder", onOpenVideos);
        _shotsDirItem = MakeItem("Open Screenshots Folder", onOpenShots);
        _startupItem = MakeItem("Start with Windows", onToggleStartup);
        _startupItem.CheckOnClick = false;
        _exitItem = MakeItem("Exit SR Master", onExit);

        menu.Items.Add(_openItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_recordItem);
        menu.Items.Add(_pauseItem);
        menu.Items.Add(_shotItem);
        menu.Items.Add(_regionShotItem);
        menu.Items.Add(_toolsItem);
        menu.Items.Add(_bubbleItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_videosItem);
        menu.Items.Add(_shotsDirItem);
        menu.Items.Add(_startupItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _appIcon ?? SystemIcons.Application,
            Text = "SR Master — Ready",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                onOpen();
        };
        _notifyIcon.DoubleClick += (_, _) => onOpen();
    }

    private static ToolStripMenuItem MakeItem(string text, Action onClick, bool bold = false)
    {
        var item = new ToolStripMenuItem(text)
        {
            ForeColor = Color.FromArgb(0xF5, 0xF5, 0xF7),
            BackColor = Color.FromArgb(0x1E, 0x1F, 0x24),
            Padding = new Padding(6, 4, 10, 4)
        };
        if (bold)
            item.Font = new Font("Segoe UI", 9.5f, System.Drawing.FontStyle.Bold);
        item.Click += (_, _) => onClick();
        return item;
    }

    public void UpdateState(bool isRecording, bool isPaused, bool startupEnabled, string? timerText = null)
    {
        try
        {
            _recordItem.Text = isRecording ? "Stop Recording" : "Start Recording";
            _pauseItem.Visible = isRecording;
            _pauseItem.Text = isPaused ? "Resume Recording" : "Pause Recording";
            _startupItem.Checked = startupEnabled;
            _startupItem.Text = startupEnabled ? "✓  Start with Windows" : "    Start with Windows";

            string tip = isRecording
                ? (isPaused
                    ? $"SR Master — PAUSED {timerText ?? ""}".Trim()
                    : $"SR Master — REC {timerText ?? ""}".Trim())
                : "SR Master — Ready";
            // NotifyIcon.Text limit is 63 chars on Windows
            _notifyIcon.Text = tip.Length > 63 ? tip[..63] : tip;
        }
        catch { }
    }

    public void ShowHiddenNoticeOnce()
    {
        if (_balloonShown) return;
        _balloonShown = true;
        ShowNotice(
            "SR Master is still running",
            "Find SR Master in the system tray (^). Click to open or right-click to exit.");
    }

    public void ShowNotice(string title, string message, int timeoutMs = 2200)
    {
        try
        {
            _notifyIcon.ShowBalloonTip(timeoutMs, title, message, ToolTipIcon.Info);
        }
        catch { }
    }

    private static Icon? LoadAppIcon()
    {
        try
        {
            var sri = Application.GetResourceStream(new Uri("pack://application:,,,/SRMaster.ico"));
            if (sri?.Stream != null)
            {
                using var stream = sri.Stream;
                return new Icon(stream);
            }
        }
        catch { }

        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exe))
                return Icon.ExtractAssociatedIcon(exe);
        }
        catch { }
        return null;
    }

    public void Dispose()
    {
        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.ContextMenuStrip?.Dispose();
            _notifyIcon.Dispose();
            _appIcon?.Dispose();
        }
        catch { }
    }

    private sealed class DarkTrayColorTable : ProfessionalColorTable
    {
        private static readonly Color Bg = Color.FromArgb(0x1E, 0x1F, 0x24);
        private static readonly Color Hover = Color.FromArgb(0x31, 0x33, 0x3C);
        private static readonly Color Border = Color.FromArgb(0x3A, 0x3C, 0x46);

        public override Color ToolStripDropDownBackground => Bg;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color MenuItemPressedGradientBegin => Hover;
        public override Color MenuItemPressedGradientEnd => Hover;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => Bg;
        public override Color ImageMarginGradientBegin => Bg;
        public override Color ImageMarginGradientMiddle => Bg;
        public override Color ImageMarginGradientEnd => Bg;
    }
}
