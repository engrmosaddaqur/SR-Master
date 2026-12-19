using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace SRMaster.Capture;

public sealed record RecordingOptions(
    int Width,
    int Height,
    int FrameRate,
    int VideoBitrateBps,
    string OutputDirectory,
    bool CaptureSystemAudio,
    bool CaptureMicrophone,
    string? MicDeviceName,
    bool ShowCursor
);

public sealed class GraphicsCaptureEngine : IDisposable
{
    private WasapiLoopbackCapture? _systemAudioCapture;
    private WaveInEvent? _micCapture;
    private CancellationTokenSource? _cts;
    private string? _currentOutputPath;
    private bool _isRecording;
    private bool _isPaused;

    public event Action<TimeSpan>? TimerTick;
    public event Action<string>? StatusChanged;

    public bool IsRecording => _isRecording;
    public bool IsPaused => _isPaused;

    public Task StartAsync(RecordingOptions options)
    {
        if (_isRecording) return Task.CompletedTask;
        Directory.CreateDirectory(options.OutputDirectory);

        var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
        _currentOutputPath = Path.Combine(options.OutputDirectory, $"SR_Master_{timestamp}.mp4");
        _cts = new CancellationTokenSource();
        _isRecording = true;
        _isPaused = false;

        if (options.CaptureSystemAudio)
        {
            _systemAudioCapture = new WasapiLoopbackCapture();
            _systemAudioCapture.StartRecording();
        }

        if (options.CaptureMicrophone)
        {
            _micCapture = new WaveInEvent
            {
                WaveFormat = new WaveFormat(48000, 16, 1)
            };
            _micCapture.StartRecording();
        }

        StatusChanged?.Invoke("Recording");
        _ = RunTimerLoopAsync(_cts.Token);
        return Task.CompletedTask;
    }

    public void Pause()
    {
        if (!_isRecording || _isPaused) return;
        _isPaused = true;
        StatusChanged?.Invoke("Paused");
    }

    public void Resume()
    {
        if (!_isRecording || !_isPaused) return;
        _isPaused = false;
        StatusChanged?.Invoke("Recording");
    }

    public string? Stop()
    {
        if (!_isRecording) return null;
        _isRecording = false;
        _isPaused = false;
        _cts?.Cancel();
        _systemAudioCapture?.StopRecording();
        _micCapture?.StopRecording();
        StatusChanged?.Invoke("Saved");
        return _currentOutputPath;
    }

    private async Task RunTimerLoopAsync(CancellationToken token)
    {
        var elapsed = TimeSpan.Zero;
        while (!token.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(250, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            if (!_isPaused)
            {
                elapsed = elapsed.Add(TimeSpan.FromMilliseconds(250));
                TimerTick?.Invoke(elapsed);
            }
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _systemAudioCapture?.Dispose();
        _micCapture?.Dispose();
    }
}
