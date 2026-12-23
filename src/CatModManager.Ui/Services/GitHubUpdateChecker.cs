using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CatModManager.Core.Services;

namespace CatModManager.Ui.Services;

public static class GitHubUpdateChecker
{
    /// <summary>
    /// Raised on the UI thread when a newer version is available.
    /// Arguments: (latestTag, htmlUrl).
    /// </summary>
    public static event Action<string, string>? UpdateAvailable;

    /// <summary>Non-null when an update was found before any handler was subscribed.</summary>
    public static (string Tag, string Url)? PendingUpdate { get; private set; }

    private static readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(8)
    };

    static GitHubUpdateChecker()
    {
        _http.DefaultRequestHeaders.Add("User-Agent", "CatModManager");
        _http.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");
    }

    /// <summary>
    /// Fire-and-forget update check. Logs silently on any failure.
    /// If a newer version is found, logs a visible notice and returns the tag.
    /// </summary>
    public static void CheckInBackground(string owner, string repo, ILogService log)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var url = $"https://api.github.com/repos/{owner}/{repo}/releases/latest";
                var release = await _http.GetFromJsonAsync<GhRelease>(url);

                if (release?.TagName is not { Length: > 0 } tag)
                {
                    log.Log("[Update] No releases found on GitHub.");
                    return;
                }

                var remoteStr = tag.TrimStart('v', 'V');
                if (!Version.TryParse(remoteStr, out var remote)) return;

                var local = GetLocalVersion();
                if (remote > local)
                {
                    log.Log($"[Update] New version available: {tag} (current: {local}).");
                    string releaseUrl = release.HtmlUrl ?? string.Empty;
                    PendingUpdate = (tag, releaseUrl);
                    Dispatcher.UIThread.Post(() => UpdateAvailable?.Invoke(tag, releaseUrl));
                }
                else
                    log.Log($"[Update] Up to date ({local}).");
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                log.Log("[Update] No releases published yet.");
            }
            catch (Exception ex) when (IsUnreachable(ex))
            {
                log.Log($"[Update] Could not reach GitHub: {ex.Message}");
            }
            catch (Exception ex)
            {
                log.LogError("[Update] Check failed", ex);
            }
        });
    }

    internal static bool IsUnreachable(Exception ex) =>
        ex is HttpRequestException { StatusCode: null } or TaskCanceledException;

    private static Version GetLocalVersion()
    {
        var v = System.Reflection.Assembly
            .GetExecutingAssembly()
            .GetName()
            .Version;
        return v ?? new Version(0, 0, 0);
    }

    private sealed class GhRelease
    {
        [JsonPropertyName("tag_name")]  public string? TagName  { get; init; }
        [JsonPropertyName("html_url")]  public string? HtmlUrl  { get; init; }
        [JsonPropertyName("draft")]     public bool    Draft    { get; init; }
        [JsonPropertyName("prerelease")]public bool    Prerelease{ get; init; }
    }
}
