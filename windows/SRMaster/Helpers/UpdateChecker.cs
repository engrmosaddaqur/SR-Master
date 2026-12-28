using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace SRMaster.Helpers;

public sealed record UpdateCheckResult(
    bool Ok,
    bool UpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseUrl,
    string Message);

/// <summary>
/// Lightweight GitHub Releases update checker (no third-party packages).
/// </summary>
internal static class UpdateChecker
{
    private static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromSeconds(6)
    };

    public static string CurrentVersion => "1.0.0";

    public static async Task<UpdateCheckResult> CheckAsync(string? githubRepo)
    {
        var repo = (githubRepo ?? "").Trim().Trim('/');
        if (string.IsNullOrWhiteSpace(repo) || !repo.Contains('/'))
        {
            return new UpdateCheckResult(
                false, false, CurrentVersion, CurrentVersion, "",
                "Set your GitHub repository (owner/repo) in Settings to check for updates.");
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases/latest");
            req.Headers.UserAgent.ParseAdd($"SRMaster-Windows/{CurrentVersion}");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");

            using var resp = await Client.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    false, false, CurrentVersion, CurrentVersion, $"https://github.com/{repo}/releases",
                    $"Could not check releases (HTTP {(int)resp.StatusCode}).");
            }

            var json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var t) ? (t.GetString() ?? "") : "";
            var htmlUrl = root.TryGetProperty("html_url", out var u) ? (u.GetString() ?? $"https://github.com/{repo}/releases") : $"https://github.com/{repo}/releases";
            var cleanTag = tag.TrimStart('v', 'V');

            bool isNewer = IsVersionNewer(cleanTag, CurrentVersion);
            return new UpdateCheckResult(
                true,
                isNewer,
                CurrentVersion,
                string.IsNullOrWhiteSpace(cleanTag) ? CurrentVersion : cleanTag,
                htmlUrl,
                isNewer
                    ? $"New version v{cleanTag} is available! (Current: v{CurrentVersion})"
                    : $"You are up to date (v{CurrentVersion}).");
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Update check failed: {ex.Message}");
            return new UpdateCheckResult(
                false, false, CurrentVersion, CurrentVersion, "",
                $"Update check failed: {ex.Message}");
        }
    }

    private static bool IsVersionNewer(string latest, string current)
    {
        if (Version.TryParse(Normalize(latest), out var lv) && Version.TryParse(Normalize(current), out var cv))
            return lv > cv;
        return !string.IsNullOrWhiteSpace(latest) && !string.Equals(latest, current, StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string v)
    {
        var dash = v.IndexOf('-');
        if (dash >= 0) v = v[..dash];
        var parts = v.Split('.');
        return parts.Length switch
        {
            1 => $"{parts[0]}.0.0",
            2 => $"{parts[0]}.{parts[1]}.0",
            _ => v
        };
    }
}
