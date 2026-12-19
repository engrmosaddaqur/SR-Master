using System;
using System.IO;
using System.Windows;
using SRMaster.Capture;

namespace SRMaster;

public partial class MainWindow : Window
{
    private readonly GraphicsCaptureEngine _engine = new();

    public MainWindow()
    {
        InitializeComponent();
        _engine.TimerTick += elapsed => Dispatcher.Invoke(() => TimerText.Text = elapsed.ToString(@"hh\:mm\:ss"));
        _engine.StatusChanged += status => Dispatcher.Invoke(() => StatusText.Text = status);
        Closed += (_, _) => _engine.Dispose();
    }

    private async void StartBtn_Click(object sender, RoutedEventArgs e)
    {
        var outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "SRMaster");
        await _engine.StartAsync(new RecordingOptions(
            Width: 1920,
            Height: 1080,
            FrameRate: 30,
            VideoBitrateBps: 10_000_000,
            OutputDirectory: outDir,
            CaptureSystemAudio: true,
            CaptureMicrophone: true,
            MicDeviceName: null,
            ShowCursor: true
        ));
        StartBtn.IsEnabled = false;
        PauseBtn.IsEnabled = true;
        StopBtn.IsEnabled = true;
    }

    private void PauseBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_engine.IsPaused)
        {
            _engine.Resume();
            PauseBtn.Content = "Pause";
        }
        else
        {
            _engine.Pause();
            PauseBtn.Content = "Resume";
        }
    }

    private void StopBtn_Click(object sender, RoutedEventArgs e)
    {
        var path = _engine.Stop();
        StatusText.Text = path != null ? $"Saved to {path}" : "Stopped";
        StartBtn.IsEnabled = true;
        PauseBtn.IsEnabled = false;
        PauseBtn.Content = "Pause";
        StopBtn.IsEnabled = false;
    }
}
