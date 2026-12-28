using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using SRMaster.Capture;

namespace SRMaster.Helpers;

/// <summary>
/// FFmpeg-powered quick video trimming and animated GIF export helpers.
/// Fails gracefully with clear instructions when ffmpeg.exe is unavailable.
/// </summary>
internal static class MediaTools
{
    public static Task<(bool Ok, string OutputPath, string Error)> TrimVideoAsync(
        string inputPath,
        double startSeconds,
        double endSeconds)
    {
        return Task.Run(() =>
        {
            var ffmpeg = GraphicsCaptureEngine.FindFfmpegExecutable();
            if (ffmpeg == null)
                return (false, "", "FFmpeg (ffmpeg.exe) was not found. Place ffmpeg.exe beside SRMaster.exe or install it via winget.");

            if (!File.Exists(inputPath))
                return (false, "", "Source video file no longer exists.");

            double start = Math.Max(0, startSeconds);
            double end = Math.Max(start + 0.5, endSeconds);
            string dir = Path.GetDirectoryName(inputPath) ?? GraphicsCaptureEngine.DefaultOutputDirectory;
            string stem = Path.GetFileNameWithoutExtension(inputPath);
            string ext = Path.GetExtension(inputPath);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".mp4";
            string outPath = Path.Combine(dir, $"{stem}_trim_{DateTime.Now:HHmmss}{ext}");

            string args =
                $"-hide_banner -loglevel error -y -ss {start:0.###} -to {end:0.###} -i \"{inputPath}\" -c copy -avoid_negative_ts make_zero \"{outPath}\"";

            if (!RunFfmpeg(ffmpeg, args, out var err))
            {
                // Retry with re-encode if stream copy fails on non-keyframe cut
                string reencodeArgs =
                    $"-hide_banner -loglevel error -y -ss {start:0.###} -to {end:0.###} -i \"{inputPath}\" -c:v libx264 -preset veryfast -crf 24 -c:a aac -movflags +faststart \"{outPath}\"";
                if (!RunFfmpeg(ffmpeg, reencodeArgs, out var err2))
                    return (false, "", string.IsNullOrWhiteSpace(err2) ? err : err2);
            }

            if (!File.Exists(outPath) || new FileInfo(outPath).Length < 512)
                return (false, "", "Trim produced an empty output file. Check the start/end timestamps.");

            AppLogger.Info($"Trimmed video saved: {outPath}");
            return (true, outPath, "");
        });
    }

    public static Task<(bool Ok, string OutputPath, string Error)> ExportGifAsync(
        string inputPath,
        double startSeconds,
        double durationSeconds,
        int widthPx = 640,
        int fps = 12)
    {
        return Task.Run(() =>
        {
            var ffmpeg = GraphicsCaptureEngine.FindFfmpegExecutable();
            if (ffmpeg == null)
                return (false, "", "FFmpeg (ffmpeg.exe) was not found. Place ffmpeg.exe beside SRMaster.exe or install it via winget.");

            if (!File.Exists(inputPath))
                return (false, "", "Source video file no longer exists.");

            double start = Math.Max(0, startSeconds);
            double dur = Math.Clamp(durationSeconds, 0.5, 30.0);
            int safeW = Math.Clamp(widthPx, 240, 1280);
            int safeFps = Math.Clamp(fps, 5, 24);

            string dir = Path.GetDirectoryName(inputPath) ?? GraphicsCaptureEngine.DefaultOutputDirectory;
            string stem = Path.GetFileNameWithoutExtension(inputPath);
            string outPath = Path.Combine(dir, $"{stem}_{DateTime.Now:HHmmss}.gif");

            string args =
                $"-hide_banner -loglevel error -y -ss {start:0.###} -t {dur:0.###} -i \"{inputPath}\" " +
                $"-vf \"fps={safeFps},scale={safeW}:-1:flags=lanczos,split[s0][s1];[s0]palettegen[p];[s1][p]paletteuse\" " +
                $"-loop 0 \"{outPath}\"";

            if (!RunFfmpeg(ffmpeg, args, out var err))
                return (false, "", err);

            if (!File.Exists(outPath) || new FileInfo(outPath).Length < 256)
                return (false, "", "GIF export produced an empty file.");

            AppLogger.Info($"GIF exported: {outPath}");
            return (true, outPath, "");
        });
    }

    public static Task<(bool Ok, string OutputPath, string Error)> CompressVideoAsync(
        string inputPath,
        string profile = "share720")
    {
        return Task.Run(() =>
        {
            var ffmpeg = GraphicsCaptureEngine.FindFfmpegExecutable();
            if (ffmpeg == null)
                return (false, "", "FFmpeg (ffmpeg.exe) was not found.");
            if (!File.Exists(inputPath))
                return (false, "", "Source video file no longer exists.");

            string dir = Path.GetDirectoryName(inputPath) ?? GraphicsCaptureEngine.DefaultOutputDirectory;
            string stem = Path.GetFileNameWithoutExtension(inputPath);
            string outPath = Path.Combine(dir, $"{stem}_compressed_{DateTime.Now:HHmmss}.mp4");

            string args = profile.ToLowerInvariant() switch
            {
                "whatsapp" =>
                    $"-hide_banner -loglevel error -y -i \"{inputPath}\" -vf \"scale='min(854,iw)':-2\" -c:v libx264 -preset fast -crf 30 -maxrate 900k -bufsize 1800k -c:a aac -b:a 64k -ac 1 -movflags +faststart \"{outPath}\"",
                "balanced1080" =>
                    $"-hide_banner -loglevel error -y -i \"{inputPath}\" -vf \"scale='min(1920,iw)':-2\" -c:v libx264 -preset fast -crf 25 -c:a aac -b:a 96k -movflags +faststart \"{outPath}\"",
                _ =>
                    $"-hide_banner -loglevel error -y -i \"{inputPath}\" -vf \"scale='min(1280,iw)':-2\" -c:v libx264 -preset fast -crf 27 -c:a aac -b:a 80k -movflags +faststart \"{outPath}\""
            };

            if (!RunFfmpeg(ffmpeg, args, out var err))
                return (false, "", err);

            if (!File.Exists(outPath) || new FileInfo(outPath).Length < 512)
                return (false, "", "Compression produced an empty output file.");

            AppLogger.Info($"Compressed video saved: {outPath}");
            return (true, outPath, "");
        });
    }

    public static Task<(bool Ok, string OutputPath, string Error)> MergeVideosAsync(
        System.Collections.Generic.IReadOnlyList<string> inputPaths,
        string outputDirectory)
    {
        return Task.Run(() =>
        {
            var ffmpeg = GraphicsCaptureEngine.FindFfmpegExecutable();
            if (ffmpeg == null)
                return (false, "", "FFmpeg (ffmpeg.exe) was not found.");
            if (inputPaths.Count < 2)
                return (false, "", "Select at least 2 videos to merge.");

            Directory.CreateDirectory(outputDirectory);
            string listFile = Path.Combine(Path.GetTempPath(), $"sr_merge_{Guid.NewGuid():N}.txt");
            string outPath = Path.Combine(outputDirectory, $"SR_Master_Merged_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.mp4");
            try
            {
                using (var sw = new StreamWriter(listFile))
                {
                    foreach (var p in inputPaths)
                    {
                        var escaped = p.Replace("'", "'\\''");
                        sw.WriteLine($"file '{escaped}'");
                    }
                }
                string args = $"-hide_banner -loglevel error -y -f concat -safe 0 -i \"{listFile}\" -c copy -movflags +faststart \"{outPath}\"";
                if (!RunFfmpeg(ffmpeg, args, out var err))
                {
                    string reencode = $"-hide_banner -loglevel error -y -f concat -safe 0 -i \"{listFile}\" -c:v libx264 -preset veryfast -crf 24 -c:a aac -movflags +faststart \"{outPath}\"";
                    if (!RunFfmpeg(ffmpeg, reencode, out var err2))
                        return (false, "", string.IsNullOrWhiteSpace(err2) ? err : err2);
                }

                if (!File.Exists(outPath) || new FileInfo(outPath).Length < 512)
                    return (false, "", "Merge produced an empty output file.");

                AppLogger.Info($"Merged {inputPaths.Count} clips -> {outPath}");
                return (true, outPath, "");
            }
            finally
            {
                try { if (File.Exists(listFile)) File.Delete(listFile); } catch { }
            }
        });
    }

    public static int CleanupOldFiles(System.Collections.Generic.IEnumerable<string> directories, int maxAgeDays)
    {
        if (maxAgeDays <= 0) return 0;
        int removed = 0;
        var cutoff = DateTime.UtcNow.AddDays(-maxAgeDays);
        foreach (var dir in directories)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir))
                {
                    var ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext is not (".mp4" or ".avi" or ".wav" or ".png" or ".gif")) continue;
                    var fi = new FileInfo(f);
                    if (fi.LastWriteTimeUtc < cutoff)
                    {
                        try { fi.Delete(); removed++; } catch { }
                    }
                }
            }
            catch { }
        }
        if (removed > 0) AppLogger.Info($"Auto-cleanup deleted {removed} file(s) older than {maxAgeDays} days.");
        return removed;
    }

    private static bool RunFfmpeg(string ffmpegPath, string args, out string error)
    {
        error = "";
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            if (proc == null)
            {
                error = "Failed to launch ffmpeg.exe.";
                return false;
            }
            string stderr = proc.StandardError.ReadToEnd();
            if (!proc.WaitForExit(120_000))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                error = "Operation timed out.";
                return false;
            }
            if (proc.ExitCode != 0)
            {
                error = string.IsNullOrWhiteSpace(stderr) ? $"FFmpeg exited with code {proc.ExitCode}." : stderr.Trim();
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
