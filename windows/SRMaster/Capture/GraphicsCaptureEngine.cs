using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using SRMaster.Overlay;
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
    bool ShowCursor,
    int? RegionLeft = null,
    int? RegionTop = null,
    int? RegionWidth = null,
    int? RegionHeight = null
);

/// <summary>
/// Captures real Windows desktop frames into a standards-compliant MJPEG/AVI file,
/// captures clean PNG screenshots, and records real system loopback + microphone audio
/// to WAV via NAudio. Zero external DLLs or ffmpeg installation required.
/// </summary>
public sealed class GraphicsCaptureEngine : IDisposable
{
    private WasapiLoopbackCapture? _systemAudioCapture;
    private WaveFileWriter? _systemAudioWriter;
    private WaveInEvent? _micCapture;
    private WaveFileWriter? _micWriter;
    private CancellationTokenSource? _cts;
    private Task? _captureTask;
    private string? _currentPrimaryPath;
    private string? _currentMicPath;
    private string? _currentSystemPath;
    private bool _isRecording;
    private bool _isPaused;
    private bool _isAudioOnly;
    private readonly object _audioLock = new();
    private readonly object _stopLock = new();

    public event Action<TimeSpan>? TimerTick;
    public event Action<string>? StatusChanged;

    public static string DefaultOutputDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "SRMaster");

    public static string DefaultScreenshotDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "SRMaster");

    public bool IsRecording => _isRecording;
    public bool IsPaused => _isPaused;
    public bool IsAudioOnly => _isAudioOnly;
    public string? LastSavedPath => _currentPrimaryPath;

    public static string CaptureScreenshotPng(string? outputDirectory = null, Rectangle? region = null)
    {
        var dir = string.IsNullOrWhiteSpace(outputDirectory) ? DefaultScreenshotDirectory : outputDirectory;
        Directory.CreateDirectory(dir);
        var bounds = region ?? (Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080));
        var w = Math.Max(2, bounds.Width);
        var h = Math.Max(2, bounds.Height);
        var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff");
        var path = Path.Combine(dir, $"SR_Master_Shot_{timestamp}.png");

        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var gfx = Graphics.FromImage(bmp))
        {
            gfx.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
        }
        bmp.Save(path, ImageFormat.Png);
        return path;
    }

    public Task StartAsync(RecordingOptions options)
    {
        if (_isRecording) return Task.CompletedTask;
        Directory.CreateDirectory(options.OutputDirectory);

        var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
        _currentPrimaryPath = Path.Combine(options.OutputDirectory, $"SR_Master_{timestamp}.avi");
        _currentMicPath = Path.Combine(options.OutputDirectory, $"SR_Master_{timestamp}_mic.wav");
        _currentSystemPath = Path.Combine(options.OutputDirectory, $"SR_Master_{timestamp}_system.wav");

        _cts = new CancellationTokenSource();
        _isRecording = true;
        _isPaused = false;
        _isAudioOnly = false;

        StartAudioPipelines(options);

        StatusChanged?.Invoke("Recording");
        var bounds = (options.RegionLeft.HasValue && options.RegionTop.HasValue &&
                      options.RegionWidth.HasValue && options.RegionHeight.HasValue &&
                      options.RegionWidth.Value >= 16 && options.RegionHeight.Value >= 16)
            ? new Rectangle(options.RegionLeft.Value, options.RegionTop.Value, options.RegionWidth.Value, options.RegionHeight.Value)
            : (Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, options.Width, options.Height));

        var fps = Math.Clamp(options.FrameRate, 5, 30);
        var quality = MapBitrateToJpegQuality(options.VideoBitrateBps);
        var targetWidth = options.RegionWidth.HasValue ? bounds.Width : (options.Width > 0 ? Math.Min(options.Width, bounds.Width) : bounds.Width);
        var targetHeight = options.RegionHeight.HasValue ? bounds.Height : (options.Height > 0 ? Math.Min(options.Height, bounds.Height) : bounds.Height);
        // Preserve aspect ratio within target bounds
        double scale = Math.Min((double)targetWidth / bounds.Width, (double)targetHeight / bounds.Height);
        if (scale <= 0 || scale > 1.0) scale = 1.0;
        int outW = Math.Max(2, ((int)Math.Round(bounds.Width * scale)) & ~1);
        int outH = Math.Max(2, ((int)Math.Round(bounds.Height * scale)) & ~1);

        var token = _cts.Token;
        var videoPath = _currentPrimaryPath;
        var showCursor = options.ShowCursor;

        _captureTask = Task.Run(() => CaptureLoop(videoPath, bounds, outW, outH, fps, quality, showCursor, token), token);
        return Task.CompletedTask;
    }

    public Task StartAudioOnlyAsync(RecordingOptions options)
    {
        if (_isRecording) return Task.CompletedTask;
        Directory.CreateDirectory(options.OutputDirectory);

        var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
        _currentMicPath = Path.Combine(options.OutputDirectory, $"SR_Master_Audio_{timestamp}_mic.wav");
        _currentSystemPath = Path.Combine(options.OutputDirectory, $"SR_Master_Audio_{timestamp}_system.wav");
        _currentPrimaryPath = options.CaptureMicrophone ? _currentMicPath : _currentSystemPath;

        _cts = new CancellationTokenSource();
        _isRecording = true;
        _isPaused = false;
        _isAudioOnly = true;

        StartAudioPipelines(options);

        StatusChanged?.Invoke("Recording Audio");
        var token = _cts.Token;
        _captureTask = Task.Run(() => AudioTimerLoop(token), token);
        return Task.CompletedTask;
    }

    private void StartAudioPipelines(RecordingOptions options)
    {
        if (options.CaptureSystemAudio && !string.IsNullOrEmpty(_currentSystemPath))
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

        if (options.CaptureMicrophone && !string.IsNullOrEmpty(_currentMicPath))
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
        StatusChanged?.Invoke(_isAudioOnly ? "Recording Audio" : "Recording");
    }

    public string? Stop()
    {
        lock (_stopLock)
        {
            if (!_isRecording) return null;
            _isRecording = false;
            _isPaused = false;
            _cts?.Cancel();

            try { _captureTask?.Wait(TimeSpan.FromSeconds(5)); } catch { }
            _captureTask = null;

            try { _systemAudioCapture?.StopRecording(); } catch { }
            try { _micCapture?.StopRecording(); } catch { }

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

            // Clean up empty audio/video files if hardware produced zero bytes or frames
            RemoveIfEmpty(_currentMicPath, 44);
            RemoveIfEmpty(_currentSystemPath, 44);
            if (!_isAudioOnly)
                RemoveIfEmpty(_currentPrimaryPath, 256);

            if (_isAudioOnly && _currentPrimaryPath != null && !File.Exists(_currentPrimaryPath))
            {
                if (_currentSystemPath != null && File.Exists(_currentSystemPath))
                    _currentPrimaryPath = _currentSystemPath;
                else if (_currentMicPath != null && File.Exists(_currentMicPath))
                    _currentPrimaryPath = _currentMicPath;
                else
                    _currentPrimaryPath = null;
            }
            else if (_currentPrimaryPath != null && !File.Exists(_currentPrimaryPath))
            {
                _currentPrimaryPath = null;
            }

            _isAudioOnly = false;
            StatusChanged?.Invoke(_currentPrimaryPath != null ? "Saved" : "Ready");
            return _currentPrimaryPath;
        }
    }

    private static void RemoveIfEmpty(string? path, long minBytes = 44)
    {
        try
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path) && new FileInfo(path).Length <= minBytes)
                File.Delete(path);
        }
        catch { }
    }

    private static long MapBitrateToJpegQuality(int bps)
    {
        if (bps >= 14_000_000) return 90L;
        if (bps >= 8_000_000) return 78L;
        return 64L;
    }

    private void AudioTimerLoop(CancellationToken token)
    {
        var elapsed = TimeSpan.Zero;
        var step = TimeSpan.FromMilliseconds(250);
        while (!token.IsCancellationRequested)
        {
            if (!_isPaused)
            {
                elapsed += step;
                TimerTick?.Invoke(elapsed);
            }
            try { Task.Delay(step, token).Wait(token); } catch (OperationCanceledException) { break; }
        }
    }

    private void CaptureLoop(
        string outputPath,
        Rectangle bounds,
        int outWidth,
        int outHeight,
        int fps,
        long jpegQuality,
        bool showCursor,
        CancellationToken token)
    {
        int srcW = Math.Max(2, bounds.Width);
        int srcH = Math.Max(2, bounds.Height);
        bool needsScale = outWidth != srcW || outHeight != srcH;

        var jpegCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var encParam = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, jpegQuality);
        using var encParams = new EncoderParameters(1);
        encParams.Param[0] = encParam;

        var frameDelay = TimeSpan.FromMilliseconds(1000.0 / fps);
        var indexEntries = new List<(uint Offset, uint Size)>();
        uint frameCount = 0;
        var activeElapsed = TimeSpan.Zero;
        var wallClock = Stopwatch.StartNew();
        var lastTick = wallClock.Elapsed;
        int consecutiveErrors = 0;
        string? fatalError = null;

        try
        {
            using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.Read);
            using var bw = new BinaryWriter(fs, Encoding.ASCII, leaveOpen: true);

            WriteAviHeader(bw, outWidth, outHeight, fps, 0, 0, 0);
            long moviListSizePos = fs.Position - 8;
            long moviDataStart = fs.Position - 4;

            using var srcBmp = new Bitmap(srcW, srcH, PixelFormat.Format24bppRgb);
            using var srcGfx = Graphics.FromImage(srcBmp);
            using var dstBmp = needsScale ? new Bitmap(outWidth, outHeight, PixelFormat.Format24bppRgb) : null;
            using var dstGfx = dstBmp != null ? Graphics.FromImage(dstBmp) : null;
            if (dstGfx != null)
            {
                dstGfx.InterpolationMode = InterpolationMode.Bilinear;
                dstGfx.CompositingQuality = CompositingQuality.HighSpeed;
            }
            using var ms = new MemoryStream();

            try
            {
                while (!token.IsCancellationRequested)
                {
                    var frameStart = wallClock.Elapsed;
                    var delta = frameStart - lastTick;
                    lastTick = frameStart;

                    if (!_isPaused)
                    {
                        try
                        {
                            srcGfx.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, new Size(srcW, srcH), CopyPixelOperation.SourceCopy);
                            consecutiveErrors = 0;
                        }
                        catch (Exception ex)
                        {
                            consecutiveErrors++;
                            if (consecutiveErrors >= 10)
                            {
                                fatalError = ex.Message;
                                break;
                            }
                            try { Task.Delay(frameDelay, token).Wait(token); } catch (OperationCanceledException) { break; }
                            continue;
                        }

                        if (showCursor)
                        {
                            DrawMouseCursor(srcGfx, bounds.Left, bounds.Top);
                        }

                        Bitmap target = srcBmp;
                        if (dstBmp != null && dstGfx != null)
                        {
                            dstGfx.DrawImage(srcBmp, 0, 0, outWidth, outHeight);
                            target = dstBmp;
                        }

                        ms.SetLength(0);
                        target.Save(ms, jpegCodec, encParams);
                        var jpegBytes = ms.ToArray();

                        // Stay safely within 32-bit RIFF/AVI size limit (~1.95 GB)
                        if (fs.Position + jpegBytes.Length + (indexEntries.Count * 16L) > 1_950_000_000L)
                        {
                            break;
                        }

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
                        activeElapsed += delta;
                        TimerTick?.Invoke(activeElapsed);
                    }

                    var remaining = frameDelay - (wallClock.Elapsed - frameStart);
                    if (remaining > TimeSpan.Zero)
                    {
                        try { Task.Delay(remaining, token).Wait(token); } catch (OperationCanceledException) { break; }
                    }
                }
            }
            finally
            {
                if (frameCount > 0)
                {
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
                    WriteAviHeader(bw, outWidth, outHeight, fps, frameCount, totalFileSize, moviListSize);
                    fs.Seek(moviListSizePos, SeekOrigin.Begin);
                    bw.Write(moviListSize);
                }
            }
        }
        catch (Exception ex)
        {
            fatalError ??= ex.Message;
        }

        if (fatalError != null)
        {
            _isRecording = false;
            _isPaused = false;
            StatusChanged?.Invoke($"Error: {fatalError}");
        }
    }

    private static void DrawMouseCursor(Graphics gfx, int originX, int originY)
    {
        try
        {
            var info = new NativeMethods.CURSORINFO { cbSize = Marshal.SizeOf<NativeMethods.CURSORINFO>() };
            if (!NativeMethods.GetCursorInfo(ref info) || (info.flags & NativeMethods.CURSOR_SHOWING) == 0)
                return;

            int x = info.ptScreenPos.X - originX;
            int y = info.ptScreenPos.Y - originY;
            if (NativeMethods.GetIconInfo(info.hCursor, out var iconInfo))
            {
                x -= iconInfo.xHotspot;
                y -= iconInfo.yHotspot;
                if (iconInfo.hbmMask != IntPtr.Zero) NativeMethods.DeleteObject(iconInfo.hbmMask);
                if (iconInfo.hbmColor != IntPtr.Zero) NativeMethods.DeleteObject(iconInfo.hbmColor);
            }

            var hdc = gfx.GetHdc();
            try
            {
                NativeMethods.DrawIconEx(hdc, x, y, info.hCursor, 0, 0, 0, IntPtr.Zero, NativeMethods.DI_NORMAL);
            }
            finally
            {
                gfx.ReleaseHdc(hdc);
            }
        }
        catch
        {
            // Ignore cursor draw failures on headless/locked surfaces
        }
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
        bw.Write(0u);
        bw.Write(0u);
        bw.Write(0x10u); // AVIF_HASINDEX
        bw.Write(frameCount);
        bw.Write(0u);
        bw.Write(1u);
        bw.Write(0u);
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
        bw.Write(0u);
        bw.Write((ushort)0);
        bw.Write((ushort)0);
        bw.Write(0u);
        bw.Write(1u);
        bw.Write((uint)fps);
        bw.Write(0u);
        bw.Write(frameCount);
        bw.Write(0u);
        bw.Write(0xFFFFFFFFu);
        bw.Write(0u);
        bw.Write((short)0); bw.Write((short)0); bw.Write((short)width); bw.Write((short)height);

        // strf chunk (40 bytes BITMAPINFOHEADER)
        bw.Write(Encoding.ASCII.GetBytes("strf"));
        bw.Write(40u);
        bw.Write(40u);
        bw.Write(width);
        bw.Write(height);
        bw.Write((ushort)1);
        bw.Write((ushort)24);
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
