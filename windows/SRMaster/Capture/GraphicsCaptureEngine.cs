using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using Screen = System.Windows.Forms.Screen;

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

/// <summary>
/// Captures real Windows desktop frames into a standards-compliant MJPEG/AVI file
/// and records real system loopback + microphone audio to WAV via NAudio.
/// Zero external DLLs or ffmpeg installation required.
/// </summary>
public sealed class GraphicsCaptureEngine : IDisposable
{
    private WasapiLoopbackCapture? _systemAudioCapture;
    private WaveFileWriter? _systemAudioWriter;
    private WaveInEvent? _micCapture;
    private WaveFileWriter? _micWriter;
    private CancellationTokenSource? _cts;
    private Task? _captureTask;
    private string? _currentVideoPath;
    private string? _currentMicPath;
    private string? _currentSystemPath;
    private bool _isRecording;
    private bool _isPaused;
    private readonly object _audioLock = new();

    public event Action<TimeSpan>? TimerTick;
    public event Action<string>? StatusChanged;

    public bool IsRecording => _isRecording;
    public bool IsPaused => _isPaused;

    public Task StartAsync(RecordingOptions options)
    {
        if (_isRecording) return Task.CompletedTask;
        Directory.CreateDirectory(options.OutputDirectory);

        var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
        _currentVideoPath = Path.Combine(options.OutputDirectory, $"SR_Master_{timestamp}.avi");
        _currentMicPath = Path.Combine(options.OutputDirectory, $"SR_Master_{timestamp}_mic.wav");
        _currentSystemPath = Path.Combine(options.OutputDirectory, $"SR_Master_{timestamp}_system.wav");

        _cts = new CancellationTokenSource();
        _isRecording = true;
        _isPaused = false;

        if (options.CaptureSystemAudio)
        {
            try
            {
                _systemAudioCapture = new WasapiLoopbackCapture();
                _systemAudioWriter = new WaveFileWriter(_currentSystemPath, _systemAudioCapture.WaveFormat);
                _systemAudioCapture.DataAvailable += (_, e) =>
                {
                    lock (_audioLock)
                    {
                        if (!_isPaused && _systemAudioWriter != null && e.BytesRecorded > 0)
                        {
                            _systemAudioWriter.Write(e.Buffer, 0, e.BytesRecorded);
                        }
                    }
                };
                _systemAudioCapture.StartRecording();
            }
            catch
            {
                _systemAudioCapture?.Dispose();
                _systemAudioCapture = null;
                _systemAudioWriter?.Dispose();
                _systemAudioWriter = null;
            }
        }

        if (options.CaptureMicrophone)
        {
            try
            {
                _micCapture = new WaveInEvent
                {
                    WaveFormat = new WaveFormat(48000, 16, 1)
                };
                _micWriter = new WaveFileWriter(_currentMicPath, _micCapture.WaveFormat);
                _micCapture.DataAvailable += (_, e) =>
                {
                    lock (_audioLock)
                    {
                        if (!_isPaused && _micWriter != null && e.BytesRecorded > 0)
                        {
                            _micWriter.Write(e.Buffer, 0, e.BytesRecorded);
                        }
                    }
                };
                _micCapture.StartRecording();
            }
            catch
            {
                _micCapture?.Dispose();
                _micCapture = null;
                _micWriter?.Dispose();
                _micWriter = null;
            }
        }

        StatusChanged?.Invoke("Recording");
        var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, options.Width, options.Height);
        var fps = Math.Clamp(options.FrameRate, 5, 30);
        var token = _cts.Token;
        var videoPath = _currentVideoPath;

        _captureTask = Task.Run(() => CaptureLoop(videoPath, bounds, fps, token), token);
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

        try { _captureTask?.Wait(TimeSpan.FromSeconds(5)); } catch { }

        _systemAudioCapture?.StopRecording();
        _micCapture?.StopRecording();

        lock (_audioLock)
        {
            _systemAudioWriter?.Dispose();
            _systemAudioWriter = null;
            _micWriter?.Dispose();
            _micWriter = null;
        }

        _systemAudioCapture?.Dispose();
        _systemAudioCapture = null;
        _micCapture?.Dispose();
        _micCapture = null;

        StatusChanged?.Invoke("Saved");
        return _currentVideoPath;
    }

    private void CaptureLoop(string outputPath, Rectangle bounds, int fps, CancellationToken token)
    {
        int width = Math.Max(2, bounds.Width - (bounds.Width % 2));
        int height = Math.Max(2, bounds.Height - (bounds.Height % 2));
        var jpegCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        var encParams = new EncoderParameters(1);
        encParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 75L);

        var frameDelay = TimeSpan.FromMilliseconds(1000.0 / fps);
        var indexEntries = new List<(uint Offset, uint Size)>();
        uint frameCount = 0;
        var activeElapsed = TimeSpan.Zero;

        using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.Read);
        using var bw = new BinaryWriter(fs, Encoding.ASCII, leaveOpen: true);

        // Write placeholder RIFF/AVI headers; patched with exact lengths on stop
        WriteAviHeader(bw, width, height, fps, 0, 0, 0);
        long moviListSizePos = fs.Position - 8;
        long moviDataStart = fs.Position - 4;

        using var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using var gfx = Graphics.FromImage(bmp);
        using var ms = new MemoryStream();

        while (!token.IsCancellationRequested)
        {
            var tickStart = DateTime.UtcNow;
            if (!_isPaused)
            {
                gfx.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
                ms.SetLength(0);
                bmp.Save(ms, jpegCodec, encParams);
                var jpegBytes = ms.ToArray();

                uint offset = (uint)(fs.Position - moviDataStart);
                bw.Write(Encoding.ASCII.GetBytes("00dc"));
                bw.Write((uint)jpegBytes.Length);
                bw.Write(jpegBytes);
                if ((jpegBytes.Length & 1) == 1)
                {
                    bw.Write((byte)0);
                }
                indexEntries.Add((offset, (uint)jpegBytes.Length));
                frameCount++;
                activeElapsed += frameDelay;
                TimerTick?.Invoke(activeElapsed);
            }

            var remaining = frameDelay - (DateTime.UtcNow - tickStart);
            if (remaining > TimeSpan.Zero)
            {
                try { Task.Delay(remaining, token).Wait(token); } catch (OperationCanceledException) { break; }
            }
        }

        long moviEnd = fs.Position;
        uint moviListSize = (uint)(moviEnd - moviDataStart);

        // Write idx1 chunk for seeking support in VLC / Windows Media Player
        bw.Write(Encoding.ASCII.GetBytes("idx1"));
        bw.Write((uint)(indexEntries.Count * 16));
        foreach (var (offset, size) in indexEntries)
        {
            bw.Write(Encoding.ASCII.GetBytes("00dc"));
            bw.Write(0x10u); // AVIIF_KEYFRAME
            bw.Write(offset);
            bw.Write(size);
        }

        uint totalFileSize = (uint)(fs.Position - 8);
        fs.Seek(0, SeekOrigin.Begin);
        WriteAviHeader(bw, width, height, fps, frameCount, totalFileSize, moviListSize);
        fs.Seek(moviListSizePos, SeekOrigin.Begin);
        bw.Write(moviListSize);
    }

    private static void WriteAviHeader(
        BinaryWriter bw,
        int width,
        int height,
        int fps,
        uint frameCount,
        uint riffSize,
        uint moviSize)
    {
        uint microSecPerFrame = (uint)(1_000_000 / Math.Max(1, fps));
        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(riffSize);
        bw.Write(Encoding.ASCII.GetBytes("AVI "));

        // LIST hdrl (size = 192 bytes)
        bw.Write(Encoding.ASCII.GetBytes("LIST"));
        bw.Write(192u);
        bw.Write(Encoding.ASCII.GetBytes("hdrl"));

        // avih chunk (56 bytes)
        bw.Write(Encoding.ASCII.GetBytes("avih"));
        bw.Write(56u);
        bw.Write(microSecPerFrame);
        bw.Write(0u); // maxBytesPerSec
        bw.Write(0u); // paddingGranularity
        bw.Write(0x10u); // AVIF_HASINDEX
        bw.Write(frameCount);
        bw.Write(0u); // initialFrames
        bw.Write(1u); // streams
        bw.Write(0u); // suggestedBufferSize
        bw.Write((uint)width);
        bw.Write((uint)height);
        bw.Write(0u); bw.Write(0u); bw.Write(0u); bw.Write(0u);

        // LIST strl (size = 116 bytes)
        bw.Write(Encoding.ASCII.GetBytes("LIST"));
        bw.Write(116u);
        bw.Write(Encoding.ASCII.GetBytes("strl"));

        // strh chunk (56 bytes)
        bw.Write(Encoding.ASCII.GetBytes("strh"));
        bw.Write(56u);
        bw.Write(Encoding.ASCII.GetBytes("vids"));
        bw.Write(Encoding.ASCII.GetBytes("MJPG"));
        bw.Write(0u); // flags
        bw.Write((ushort)0); // priority
        bw.Write((ushort)0); // language
        bw.Write(0u); // initialFrames
        bw.Write(1u); // scale
        bw.Write((uint)fps); // rate
        bw.Write(0u); // start
        bw.Write(frameCount); // length
        bw.Write(0u); // suggestedBufferSize
        bw.Write(0xFFFFFFFFu); // quality
        bw.Write(0u); // sampleSize
        bw.Write((short)0); bw.Write((short)0); bw.Write((short)width); bw.Write((short)height);

        // strf chunk (40 bytes BITMAPINFOHEADER)
        bw.Write(Encoding.ASCII.GetBytes("strf"));
        bw.Write(40u);
        bw.Write(40u); // biSize
        bw.Write(width);
        bw.Write(height);
        bw.Write((ushort)1); // biPlanes
        bw.Write((ushort)24); // biBitCount
        bw.Write(Encoding.ASCII.GetBytes("MJPG"));
        bw.Write((uint)(width * height * 3));
        bw.Write(0); bw.Write(0); bw.Write(0u); bw.Write(0u);

        // LIST movi
        bw.Write(Encoding.ASCII.GetBytes("LIST"));
        bw.Write(moviSize);
        bw.Write(Encoding.ASCII.GetBytes("movi"));
    }

    public void Dispose()
    {
        if (_isRecording) Stop();
        _cts?.Dispose();
    }
}
