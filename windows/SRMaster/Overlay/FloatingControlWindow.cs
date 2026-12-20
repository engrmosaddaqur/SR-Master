using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace SRMaster.Overlay;

/// <summary>
/// Manages the universal floating middle-right circular 🔴/⭕ control button,
/// its expandable action menu (Pause/Resume, Stop, Tools, Screenshot, Studio, Hide),
/// the bottom marking toolbar, and the live AnnotationOverlayWindow.
///
/// Bubble, Menu, and Toolbar ALL apply Win32 SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)
/// so they NEVER appear inside the recorded video or screenshots on Windows 10 2004+ / 11.
/// Meanwhile, AnnotationOverlayWindow is NOT excluded, so live markings DO show in the video!
/// </summary>
public sealed class FloatingControlController : IDisposable
{
    private readonly Action _onPauseResume;
    private readonly Action _onStop;
    private readonly Action _onScreenshot;
    private readonly Action _onOpenStudio;

    private Window? _bubbleWindow;
    private Window? _menuWindow;
    private Window? _toolbarWindow;
    private AnnotationOverlayWindow? _annotationWindow;

    private Ellipse? _bubbleBg;
    private FrameworkElement? _bubbleGlyph;
    private TextBlock? _menuStatusText;
    private TextBlock? _menuTimerText;
    private Button? _menuPauseBtn;
    private TextBlock? _menuPauseLabel;

    private readonly Dictionary<OverlayTool, Button> _toolButtons = new();
    private readonly List<(Color Color, Border Ring)> _colorRings = new();

    private bool _isRecording;
    private bool _isPaused;
    private bool _isMenuOpen;
    private bool _isToolsOpen;
    private bool _isDragging;
    private bool _dragMoved;
    private Point _dragStartScreen;
    private double _dragStartLeft;
    private double _dragStartTop;
    private Color _activeColor = Color.FromRgb(0xFF, 0x45, 0x45);
    private OverlayTool _activeTool = OverlayTool.Pen;

    private static readonly (OverlayTool Tool, string Label)[] ToolDefs =
    {
        (OverlayTool.Pointer, "Move"),
        (OverlayTool.Pen, "Pen"),
        (OverlayTool.Highlight, "HL"),
        (OverlayTool.Arrow, "Arrow"),
        (OverlayTool.Rect, "Box"),
        (OverlayTool.Circle, "Oval"),
        (OverlayTool.Triangle, "Tri"),
        (OverlayTool.Eraser, "Erase")
    };

    private static readonly Color[] PaletteColors =
    {
        Color.FromRgb(0xFF, 0x45, 0x45), // Red
        Color.FromRgb(0xFA, 0xCC, 0x15), // Yellow
        Color.FromRgb(0x00, 0xC9, 0xA7), // Teal
        Color.FromRgb(0x38, 0xBD, 0xF8), // Sky
        Color.FromRgb(0x6C, 0x63, 0xFF), // Indigo
        Color.FromRgb(0xFF, 0xFF, 0xFF)  // White
    };

    public bool IsVisible => _bubbleWindow?.IsVisible == true;
    public bool IsToolsOpen => _isToolsOpen;

    public FloatingControlController(
        Action onPauseResume,
        Action onStop,
        Action onScreenshot,
        Action onOpenStudio)
    {
        _onPauseResume = onPauseResume;
        _onStop = onStop;
        _onScreenshot = onScreenshot;
        _onOpenStudio = onOpenStudio;
    }

    public void ShowBubble()
    {
        if (_bubbleWindow == null)
        {
            BuildBubbleWindow();
        }
        PositionBubbleMiddleRight();
        _bubbleWindow!.Show();
        UpdateBubbleVisuals();
    }

    public void HideBubble()
    {
        HideMenu();
        _bubbleWindow?.Hide();
    }

    public void ToggleTools()
    {
        if (_isToolsOpen)
            CloseTools();
        else
            OpenTools();
    }

    public void OpenTools()
    {
        HideMenu();
        if (_bubbleWindow == null)
        {
            BuildBubbleWindow();
            PositionBubbleMiddleRight();
        }
        if (!_bubbleWindow!.IsVisible)
            _bubbleWindow.Show();

        if (_annotationWindow == null)
        {
            _annotationWindow = new AnnotationOverlayWindow();
        }
        _annotationWindow.Show();
        _annotationWindow.SetColor(_activeColor);
        _annotationWindow.SetTool(_activeTool);

        if (_toolbarWindow == null)
        {
            BuildToolbarWindow();
        }
        PositionToolbarBottomCenter();
        _toolbarWindow!.Show();

        _isToolsOpen = true;
        HighlightActiveToolButton();
        HighlightActiveColorDot();
    }

    public void CloseTools()
    {
        _isToolsOpen = false;
        _toolbarWindow?.Hide();
        if (_annotationWindow != null)
        {
            _annotationWindow.SetTool(OverlayTool.Pointer);
            if (!_annotationWindow.HasDrawings)
            {
                _annotationWindow.Hide();
            }
        }
    }

    public void UpdateRecordingState(bool isRecording, bool isPaused)
    {
        _isRecording = isRecording;
        _isPaused = isPaused;
        UpdateBubbleVisuals();

        if (_menuStatusText != null)
        {
            _menuStatusText.Text = !isRecording ? "READY" : (isPaused ? "PAUSED" : "REC");
            _menuStatusText.Foreground = new SolidColorBrush(
                !isRecording ? Color.FromRgb(0x6C, 0x63, 0xFF) :
                isPaused ? Color.FromRgb(0xFA, 0xCC, 0x15) :
                Color.FromRgb(0xFF, 0x45, 0x45));
        }
        if (_menuPauseBtn != null)
        {
            _menuPauseBtn.IsEnabled = isRecording;
            _menuPauseBtn.Opacity = isRecording ? 1.0 : 0.45;
        }
        if (_menuPauseLabel != null)
        {
            _menuPauseLabel.Text = isPaused ? "Resume" : "Pause";
        }
    }

    public void UpdateTimer(TimeSpan elapsed)
    {
        if (_menuTimerText != null)
        {
            _menuTimerText.Text = elapsed.ToString(@"hh\:mm\:ss");
        }
    }

    public void ClearDrawingsAndHide()
    {
        _annotationWindow?.ClearAll();
        _annotationWindow?.Hide();
        _toolbarWindow?.Hide();
        _isToolsOpen = false;
    }

    private void BuildBubbleWindow()
    {
        const double size = 56;
        var win = new Window
        {
            Title = "SR Master Floating Button",
            Width = size + 16,
            Height = size + 16,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
            Cursor = Cursors.Hand,
            Opacity = 0.92
        };

        var root = new Grid { Width = size + 16, Height = size + 16 };
        var outer = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 12,
                ShadowDepth = 2,
                Opacity = 0.48
            }
        };

        var inner = new Grid();
        _bubbleBg = new Ellipse
        {
            Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x45)),
            Stroke = Brushes.White,
            StrokeThickness = 2.5
        };
        inner.Children.Add(_bubbleBg);

        _bubbleGlyph = BuildRecordGlyph();
        inner.Children.Add(_bubbleGlyph);
        outer.Child = inner;
        root.Children.Add(outer);
        win.Content = root;

        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.ExcludeFromCapture(win);
        };

        win.MouseEnter += (_, _) => win.Opacity = 1.0;
        win.MouseLeave += (_, _) => { if (!_isMenuOpen) win.Opacity = _isRecording ? 0.86 : 0.92; };

        win.MouseLeftButtonDown += (_, e) =>
        {
            _isDragging = true;
            _dragMoved = false;
            _dragStartScreen = win.PointToScreen(e.GetPosition(win));
            _dragStartLeft = win.Left;
            _dragStartTop = win.Top;
            win.CaptureMouse();
        };

        win.MouseMove += (_, e) =>
        {
            if (!_isDragging) return;
            var cur = win.PointToScreen(e.GetPosition(win));
            double dx = cur.X - _dragStartScreen.X;
            double dy = cur.Y - _dragStartScreen.Y;
            if (Math.Abs(dx) > 5 || Math.Abs(dy) > 5)
            {
                _dragMoved = true;
                HideMenu();
            }
            var dpi = VisualTreeHelper.GetDpi(win);
            win.Left = _dragStartLeft + dx / dpi.DpiScaleX;
            win.Top = _dragStartTop + dy / dpi.DpiScaleY;
        };

        win.MouseLeftButtonUp += (_, _) =>
        {
            if (!_isDragging) return;
            _isDragging = false;
            win.ReleaseMouseCapture();
            if (_dragMoved)
            {
                SnapBubbleToNearestEdge();
            }
            else
            {
                ToggleMenu();
            }
        };

        _bubbleWindow = win;
    }

    private void PositionBubbleMiddleRight()
    {
        if (_bubbleWindow == null) return;
        var area = SystemParameters.WorkArea;
        _bubbleWindow.Left = area.Right - _bubbleWindow.Width - 10;
        _bubbleWindow.Top = area.Top + (area.Height - _bubbleWindow.Height) / 2.0;
    }

    private void SnapBubbleToNearestEdge()
    {
        if (_bubbleWindow == null) return;
        var area = SystemParameters.WorkArea;
        double centerX = _bubbleWindow.Left + _bubbleWindow.Width / 2.0;
        _bubbleWindow.Left = centerX < (area.Left + area.Width / 2.0)
            ? area.Left + 10
            : area.Right - _bubbleWindow.Width - 10;
        _bubbleWindow.Top = Math.Clamp(_bubbleWindow.Top, area.Top + 12, area.Bottom - _bubbleWindow.Height - 12);
    }

    private void UpdateBubbleVisuals()
    {
        if (_bubbleBg == null || _bubbleWindow == null) return;
        var parent = (Grid)_bubbleBg.Parent;
        if (_bubbleGlyph != null) parent.Children.Remove(_bubbleGlyph);

        if (!_isRecording)
        {
            _bubbleBg.Fill = new SolidColorBrush(Color.FromRgb(0x6C, 0x63, 0xFF));
            _bubbleGlyph = BuildIdleGlyph();
        }
        else if (_isPaused)
        {
            _bubbleBg.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            _bubbleGlyph = BuildPauseGlyph();
        }
        else
        {
            _bubbleBg.Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x45));
            _bubbleGlyph = BuildRecordGlyph();
        }
        parent.Children.Add(_bubbleGlyph);
    }

    private static FrameworkElement BuildRecordGlyph()
    {
        return new Ellipse
        {
            Width = 18,
            Height = 18,
            Fill = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    private static FrameworkElement BuildPauseGlyph()
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        panel.Children.Add(new Rectangle { Width = 5, Height = 18, Fill = Brushes.White, RadiusX = 1.5, RadiusY = 1.5, Margin = new Thickness(0, 0, 4, 0) });
        panel.Children.Add(new Rectangle { Width = 5, Height = 18, Fill = Brushes.White, RadiusX = 1.5, RadiusY = 1.5 });
        return panel;
    }

    private static FrameworkElement BuildIdleGlyph()
    {
        var grid = new Grid
        {
            Width = 22,
            Height = 22,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        grid.Children.Add(new Ellipse { Stroke = Brushes.White, StrokeThickness = 2.5 });
        grid.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x45)) });
        return grid;
    }

    private void ToggleMenu()
    {
        if (_isMenuOpen) HideMenu();
        else ShowMenu();
    }

    private void ShowMenu()
    {
        if (_menuWindow == null) BuildMenuWindow();
        if (_bubbleWindow == null) return;

        var area = SystemParameters.WorkArea;
        bool bubbleOnRight = (_bubbleWindow.Left + _bubbleWindow.Width / 2.0) >= (area.Left + area.Width / 2.0);
        double menuW = 196;
        double menuH = 290;
        double left = bubbleOnRight
            ? _bubbleWindow.Left - menuW - 6
            : _bubbleWindow.Left + _bubbleWindow.Width + 6;
        double top = Math.Clamp(
            _bubbleWindow.Top + _bubbleWindow.Height / 2.0 - menuH / 2.0,
            area.Top + 12,
            area.Bottom - menuH - 12);

        _menuWindow!.Left = left;
        _menuWindow.Top = top;
        UpdateRecordingState(_isRecording, _isPaused);
        _menuWindow.Show();
        _isMenuOpen = true;
    }

    private void HideMenu()
    {
        _isMenuOpen = false;
        _menuWindow?.Hide();
    }

    private void BuildMenuWindow()
    {
        var win = new Window
        {
            Title = "SR Master Quick Controls",
            Width = 196,
            SizeToContent = SizeToContent.Height,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize
        };

        var card = new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x19, 0x1D, 0x24)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x2E, 0x35, 0x43)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 18, ShadowDepth = 4, Opacity = 0.55 }
        };

        var stack = new StackPanel();

        // Header
        var header = new DockPanel { Margin = new Thickness(4, 2, 4, 8) };
        _menuStatusText = new TextBlock
        {
            Text = "REC",
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x45)),
            VerticalAlignment = VerticalAlignment.Center
        };
        _menuTimerText = new TextBlock
        {
            Text = "00:00:00",
            FontSize = 12,
            FontFamily = new FontFamily("Consolas"),
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0xF5, 0xF7)),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(_menuStatusText, Dock.Left);
        header.Children.Add(_menuStatusText);
        header.Children.Add(_menuTimerText);
        stack.Children.Add(header);

        stack.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x31, 0x3E)), Margin = new Thickness(0, 0, 0, 6) });

        // Pause / Resume
        (_menuPauseBtn, _menuPauseLabel) = MakeMenuButton("Pause", Color.FromRgb(0xFA, 0xCC, 0x15), () =>
        {
            HideMenu();
            _onPauseResume();
        });
        stack.Children.Add(_menuPauseBtn);

        // Stop & Save
        var (stopBtn, _) = MakeMenuButton("Stop & Save", Color.FromRgb(0xFF, 0x45, 0x45), () =>
        {
            HideMenu();
            _onStop();
        });
        stack.Children.Add(stopBtn);

        // Tools / Mark
        var (toolsBtn, _) = MakeMenuButton("Tools / Mark", Color.FromRgb(0x6C, 0x63, 0xFF), () =>
        {
            OpenTools();
        });
        stack.Children.Add(toolsBtn);

        // Screenshot
        var (shotBtn, _) = MakeMenuButton("Screenshot", Color.FromRgb(0x00, 0xC9, 0xA7), () =>
        {
            HideMenu();
            _onScreenshot();
        });
        stack.Children.Add(shotBtn);

        // Open Studio
        var (studioBtn, _) = MakeMenuButton("Open Studio", Color.FromRgb(0x38, 0xBD, 0xF8), () =>
        {
            HideMenu();
            _onOpenStudio();
        });
        stack.Children.Add(studioBtn);

        stack.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x31, 0x3E)), Margin = new Thickness(0, 4, 0, 4) });

        // Hide Bubble
        var (hideBtn, _) = MakeMenuButton("Hide Bubble", Color.FromRgb(0xA3, 0xAA, 0xB5), () =>
        {
            HideBubble();
        });
        stack.Children.Add(hideBtn);

        card.Child = stack;
        win.Content = card;

        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.ExcludeFromCapture(win);
        };

        _menuWindow = win;
    }

    private static (Button Btn, TextBlock Label) MakeMenuButton(string text, Color dotColor, Action onClick)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = new SolidColorBrush(dotColor),
            Margin = new Thickness(2, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        var label = new TextBlock
        {
            Text = text,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0xF5, 0xF7)),
            VerticalAlignment = VerticalAlignment.Center
        };
        row.Children.Add(label);

        var btn = new Button
        {
            Content = row,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 1, 0, 1),
            Cursor = Cursors.Hand,
            Template = BuildFlatRoundedButtonTemplate(
                Color.FromArgb(0x00, 0x2A, 0x31, 0x3E),
                Color.FromRgb(0x28, 0x2F, 0x3D),
                Color.FromRgb(0x32, 0x3A, 0x4B),
                8)
        };
        btn.Click += (_, _) => onClick();
        return (btn, label);
    }

    private void BuildToolbarWindow()
    {
        var win = new Window
        {
            Title = "SR Master Marking Toolbar",
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize
        };

        var outer = new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x19, 0x1D, 0x24)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x2E, 0x35, 0x43)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(8),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 18, ShadowDepth = 4, Opacity = 0.55 }
        };

        var bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        _toolButtons.Clear();
        foreach (var (tool, label) in ToolDefs)
        {
            var capturedTool = tool;
            var btn = new Button
            {
                Content = label,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0xF5, 0xF7)),
                Padding = new Thickness(9, 5, 9, 5),
                Margin = new Thickness(2, 0, 2, 0),
                Cursor = Cursors.Hand,
                Template = BuildFlatRoundedButtonTemplate(
                    Color.FromRgb(0x22, 0x28, 0x33),
                    Color.FromRgb(0x31, 0x39, 0x48),
                    Color.FromRgb(0x3C, 0x45, 0x57),
                    7)
            };
            btn.Click += (_, _) =>
            {
                _activeTool = capturedTool;
                _annotationWindow?.SetTool(capturedTool);
                HighlightActiveToolButton();
            };
            _toolButtons[tool] = btn;
            bar.Children.Add(btn);
        }

        // Divider
        bar.Children.Add(new Border
        {
            Width = 1,
            Height = 20,
            Background = new SolidColorBrush(Color.FromRgb(0x32, 0x39, 0x47)),
            Margin = new Thickness(8, 0, 8, 0)
        });

        // Color dots
        _colorRings.Clear();
        foreach (var c in PaletteColors)
        {
            var capturedColor = c;
            var ring = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                Margin = new Thickness(2, 0, 2, 0),
                Padding = new Thickness(2),
                Cursor = Cursors.Hand
            };
            var dot = new Ellipse { Fill = new SolidColorBrush(c) };
            ring.Child = dot;
            ring.MouseLeftButtonDown += (_, _) =>
            {
                _activeColor = capturedColor;
                _annotationWindow?.SetColor(capturedColor);
                HighlightActiveColorDot();
            };
            _colorRings.Add((c, ring));
            bar.Children.Add(ring);
        }

        // Divider
        bar.Children.Add(new Border
        {
            Width = 1,
            Height = 20,
            Background = new SolidColorBrush(Color.FromRgb(0x32, 0x39, 0x47)),
            Margin = new Thickness(8, 0, 8, 0)
        });

        // Undo / Clear / Done
        bar.Children.Add(MakeSmallActionButton("Undo", Color.FromRgb(0x22, 0x28, 0x33), () => _annotationWindow?.Undo()));
        bar.Children.Add(MakeSmallActionButton("Clear", Color.FromRgb(0x22, 0x28, 0x33), () => _annotationWindow?.ClearAll()));
        bar.Children.Add(MakeSmallActionButton("Done", Color.FromRgb(0x6C, 0x63, 0xFF), CloseTools));

        outer.Child = bar;
        win.Content = outer;

        win.SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureFloatingToolWindow(win, noActivate: true);
            NativeMethods.ExcludeFromCapture(win);
            PositionToolbarBottomCenter();
        };
        win.SizeChanged += (_, _) => PositionToolbarBottomCenter();

        _toolbarWindow = win;
    }

    private void PositionToolbarBottomCenter()
    {
        if (_toolbarWindow == null) return;
        var area = SystemParameters.WorkArea;
        double w = _toolbarWindow.ActualWidth > 0 ? _toolbarWindow.ActualWidth : 740;
        double h = _toolbarWindow.ActualHeight > 0 ? _toolbarWindow.ActualHeight : 58;
        _toolbarWindow.Left = area.Left + (area.Width - w) / 2.0;
        _toolbarWindow.Top = area.Bottom - h - 18;
    }

    private static Button MakeSmallActionButton(string text, Color bg, Action onClick)
    {
        var hover = bg.R == 0x6C ? Color.FromRgb(0x5A, 0x52, 0xE5) : Color.FromRgb(0x32, 0x39, 0x47);
        var btn = new Button
        {
            Content = text,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(2, 0, 2, 0),
            Cursor = Cursors.Hand,
            Template = BuildFlatRoundedButtonTemplate(bg, hover, hover, 7)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void HighlightActiveToolButton()
    {
        foreach (var (tool, btn) in _toolButtons)
        {
            bool active = tool == _activeTool;
            btn.Template = BuildFlatRoundedButtonTemplate(
                active ? Color.FromRgb(0x6C, 0x63, 0xFF) : Color.FromRgb(0x22, 0x28, 0x33),
                active ? Color.FromRgb(0x5A, 0x52, 0xE5) : Color.FromRgb(0x31, 0x39, 0x48),
                active ? Color.FromRgb(0x50, 0x48, 0xD6) : Color.FromRgb(0x3C, 0x45, 0x57),
                7);
        }
    }

    private void HighlightActiveColorDot()
    {
        foreach (var (color, ring) in _colorRings)
        {
            ring.BorderBrush = color == _activeColor ? Brushes.White : Brushes.Transparent;
        }
    }

    private static ControlTemplate BuildFlatRoundedButtonTemplate(Color normal, Color hover, Color pressed, double radius)
    {
        var template = new ControlTemplate(typeof(Button));
        var borderFactory = new FrameworkElementFactory(typeof(Border), "bd");
        borderFactory.SetValue(Border.BackgroundProperty, new SolidColorBrush(normal));
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

        var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        contentFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        contentFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
        borderFactory.AppendChild(contentFactory);
        template.VisualTree = borderFactory;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(hover), "bd"));
        template.Triggers.Add(hoverTrigger);

        var pressTrigger = new Trigger { Property = Button.IsPressedProperty, Value = true };
        pressTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(pressed), "bd"));
        template.Triggers.Add(pressTrigger);

        return template;
    }

    public void Dispose()
    {
        try { _menuWindow?.Close(); } catch { }
        try { _toolbarWindow?.Close(); } catch { }
        try { _annotationWindow?.Close(); } catch { }
        try { _bubbleWindow?.Close(); } catch { }
        _menuWindow = null;
        _toolbarWindow = null;
        _annotationWindow = null;
        _bubbleWindow = null;
    }
}
