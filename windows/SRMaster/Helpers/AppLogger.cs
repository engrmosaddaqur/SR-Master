using System;
using System.IO;

namespace SRMaster.Helpers;

/// <summary>
/// Lightweight, thread-safe rotating diagnostic logger for SR Master.
/// Writes to %AppData%\SRMaster\sr_master.log (auto-trimmed above 512 KB).
/// </summary>
internal static class AppLogger
{
    private static readonly object LogLock = new();
    private const long MaxBytes = 512 * 1024;

    public static string LogDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SRMaster");

    public static string LogFilePath => Path.Combine(LogDirectory, "sr_master.log");

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null) =>
        Write("ERR ", ex == null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(LogDirectory);
                var path = LogFilePath;
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                {
                    var backup = path + ".old";
                    try
                    {
                        if (File.Exists(backup)) File.Delete(backup);
                        File.Move(path, backup);
                    }
                    catch { }
                }
                File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}");
            }
        }
        catch { }
    }

    public static string ExportSnapshot()
    {
        Directory.CreateDirectory(LogDirectory);
        var exportDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SRMaster-Logs");
        Directory.CreateDirectory(exportDir);
        var dest = Path.Combine(exportDir, $"SRMaster_Diagnostic_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.log");

        var header =
            $"SR Master Diagnostic Report{Environment.NewLine}" +
            $"OS: {Environment.OSVersion}{Environment.NewLine}" +
            $"64-bit OS: {Environment.Is64BitOperatingSystem}{Environment.NewLine}" +
            $"CLR: {Environment.Version}{Environment.NewLine}" +
            $"Generated: {DateTime.Now:O}{Environment.NewLine}" +
            $"----------------------------------------{Environment.NewLine}";

        string body = "";
        try
        {
            if (File.Exists(LogFilePath))
                body = File.ReadAllText(LogFilePath);
            var crashPath = Path.Combine(LogDirectory, "crash.log");
            if (File.Exists(crashPath))
                body += $"{Environment.NewLine}--- crash.log ---{Environment.NewLine}" + File.ReadAllText(crashPath);
        }
        catch { }

        File.WriteAllText(dest, header + (string.IsNullOrEmpty(body) ? "(No log entries recorded yet.)" : body));
        return dest;
    }
}
