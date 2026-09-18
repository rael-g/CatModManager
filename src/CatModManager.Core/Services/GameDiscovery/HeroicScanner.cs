using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Services.GameDiscovery;

/// <summary>
/// Games installed through Heroic, and — the part no other scanner can supply — the Wine prefix each
/// one runs in.
///
/// <see cref="WinePrefixes"/> finds a prefix by walking up to a <c>steamapps/</c>, and a Heroic
/// installation has no such ancestor, so a game found here would otherwise have no prefix at all.
/// Heroic writes one per game in <c>GamesConfig/&lt;appName&gt;.json</c>, which settles it without
/// scanning anything.
///
/// Epic (through legendary), GOG and sideloaded games are read. Heroic's Amazon library is not.
/// </summary>
public class HeroicScanner : IGameScanner
{
    private readonly IFileService _fileService;
    private readonly string _root;

    public HeroicScanner(IFileService fileService)
        : this(fileService, Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "heroic")) { }

    /// <param name="root">Heroic's configuration folder. Named so a test can point at a fixture.</param>
    public HeroicScanner(IFileService fileService, string root)
    {
        _fileService = fileService;
        _root = root;
    }

    public string StoreName => "Heroic";

    public IEnumerable<GameInstallationInfo> Scan(CancellationToken ct)
    {
        if (!_fileService.DirectoryExists(_root)) return Array.Empty<GameInstallationInfo>();

        var results = new List<GameInstallationInfo>();
        ReadLegendary(results, ct);
        ReadGog(results, ct);
        ReadSideloaded(results, ct);
        return results;
    }

    /// <summary>
    /// The Epic library, keyed by app name. <c>executable</c> is relative to <c>install_path</c>.
    /// </summary>
    private void ReadLegendary(List<GameInstallationInfo> into, CancellationToken ct)
    {
        string path = Path.Combine(_root, "legendaryConfig", "legendary", "installed.json");
        if (Read(path) is not { } doc) return;

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;

            foreach (var entry in doc.RootElement.EnumerateObject())
            {
                ct.ThrowIfCancellationRequested();

                var game = entry.Value;
                string? installPath = Text(game, "install_path");
                string? executable  = Text(game, "executable");
                if (string.IsNullOrEmpty(installPath)) continue;

                into.Add(new GameInstallationInfo(
                    Text(game, "title") ?? entry.Name,
                    string.IsNullOrEmpty(executable) ? "" : Path.Combine(installPath, executable),
                    installPath,
                    StoreName,
                    WinePrefixOf(entry.Name)));
            }
        }
    }

    /// <summary>
    /// The GOG library. Unlike the Epic one, it records only where each game was installed — the
    /// title and the executable are not in it, and the library cache that does carry a title says
    /// <c>is_installed: false</c> for a game sitting on disk.
    ///
    /// GOG ships both next to the game, in <c>goggame-&lt;appName&gt;.info</c>, which is what Heroic
    /// itself launches from.
    /// </summary>
    private void ReadGog(List<GameInstallationInfo> into, CancellationToken ct)
    {
        string path = Path.Combine(_root, "gog_store", "installed.json");
        if (Read(path) is not { } doc) return;

        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("installed", out var games)
                || games.ValueKind != JsonValueKind.Array) return;

            foreach (var game in games.EnumerateArray())
            {
                ct.ThrowIfCancellationRequested();

                string? installPath = Text(game, "install_path");
                string? appName     = Text(game, "app_name") ?? Text(game, "appName");
                if (string.IsNullOrEmpty(installPath) || string.IsNullOrEmpty(appName)) continue;
                if (game.TryGetProperty("is_dlc", out var dlc) && dlc.ValueKind == JsonValueKind.True) continue;

                var (title, executable) = ReadGogGameInfo(installPath, appName);

                into.Add(new GameInstallationInfo(
                    title ?? Path.GetFileName(installPath.TrimEnd(Path.DirectorySeparatorChar)),
                    string.IsNullOrEmpty(executable) ? "" : Path.Combine(installPath, executable),
                    installPath,
                    StoreName,
                    WinePrefixOf(appName)));
            }
        }
    }

    /// <summary>
    /// The name and the executable GOG itself declares for a game. A game offers several play tasks —
    /// the manual and the support page are tasks too — and the one to launch is the primary file task.
    /// </summary>
    private (string? Title, string? Executable) ReadGogGameInfo(string installPath, string appName)
    {
        if (Read(Path.Combine(installPath, $"goggame-{appName}.info")) is not { } doc) return (null, null);

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (null, null);

            string? executable = null;
            if (doc.RootElement.TryGetProperty("playTasks", out var tasks)
                && tasks.ValueKind == JsonValueKind.Array)
            {
                foreach (var task in tasks.EnumerateArray())
                {
                    if (Text(task, "type") != "FileTask") continue;
                    if (Text(task, "path") is not { Length: > 0 } candidate) continue;

                    bool primary = task.TryGetProperty("isPrimary", out var flag)
                                && flag.ValueKind == JsonValueKind.True;

                    executable ??= candidate;
                    if (primary) { executable = candidate; break; }
                }
            }

            return (Text(doc.RootElement, "name"), executable?.Replace('\\', Path.DirectorySeparatorChar));
        }
    }

    /// <summary>
    /// Games the user added by hand. The executable is absolute here, and the folder it should be
    /// managed from is <c>folder_name</c> rather than the executable's own directory.
    /// </summary>
    private void ReadSideloaded(List<GameInstallationInfo> into, CancellationToken ct)
    {
        string path = Path.Combine(_root, "sideload_apps", "library.json");
        if (Read(path) is not { } doc) return;

        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("games", out var games)
                || games.ValueKind != JsonValueKind.Array) return;

            foreach (var game in games.EnumerateArray())
            {
                ct.ThrowIfCancellationRequested();

                string? executable = game.TryGetProperty("install", out var install)
                    ? Text(install, "executable") : null;
                string? folder = Text(game, "folder_name")
                              ?? (string.IsNullOrEmpty(executable) ? null : Path.GetDirectoryName(executable));

                if (string.IsNullOrEmpty(folder)) continue;

                string? appName = Text(game, "app_name");

                into.Add(new GameInstallationInfo(
                    Text(game, "title") ?? appName ?? "Unknown",
                    executable ?? "",
                    folder,
                    StoreName,
                    appName == null ? null : WinePrefixOf(appName)));
            }
        }
    }

    /// <summary>
    /// The prefix Heroic runs this game in. The file nests the settings one level down, under the
    /// app name again.
    /// </summary>
    private string? WinePrefixOf(string appName)
    {
        if (Read(Path.Combine(_root, "GamesConfig", appName + ".json")) is not { } doc) return null;

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!doc.RootElement.TryGetProperty(appName, out var settings)) return null;

            string? prefix = Text(settings, "winePrefix");
            return string.IsNullOrWhiteSpace(prefix) ? null : prefix;
        }
    }

    private JsonDocument? Read(string path)
    {
        if (!_fileService.FileExists(path)) return null;
        try { return JsonDocument.Parse(_fileService.ReadAllText(path)); }
        catch { return null; }
    }

    private static string? Text(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
