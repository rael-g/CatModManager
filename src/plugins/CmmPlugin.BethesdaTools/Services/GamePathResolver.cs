using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.PluginSdk;
using CmmPlugin.BethesdaTools.Models;

namespace CmmPlugin.BethesdaTools.Services;

/// <summary>
/// Resolves the per-user config locations Bethesda games read at startup
/// (<c>%LOCALAPPDATA%\&lt;Game&gt;\Plugins.txt</c> and
/// <c>%USERPROFILE%\Documents\My Games\&lt;Game&gt;\</c>).
///
/// On Windows these come straight from the shell folders. On Linux the game runs under
/// Proton/Wine, so the real files live inside a Wine prefix — writing to the host's
/// <c>~/.local/share</c> (which is what <see cref="Environment.SpecialFolder.LocalApplicationData"/>
/// returns there) produces a file no game will ever read.
/// </summary>
public class GamePathResolver
{
    private readonly IFileService _fileService;
    private readonly IPluginLogger _log;
    private readonly WinePrefixes _prefixes;

    public GamePathResolver(IFileService fileService, IPluginLogger log)
    {
        _fileService = fileService;
        _log = log;
        _prefixes = new WinePrefixes(fileService);
    }

    /// <summary>Full path to Plugins.txt, or null when the prefix could not be located.</summary>
    /// <param name="gameFolder">
    /// The configured install folder. Used as the anchor for finding the Steam library, because the
    /// configured executable may be a launcher or a bare command that is nowhere near the game.
    /// </param>
    public string? GetPluginsTextPath(BethesdaGame game, string? gameExecutablePath, string? gameFolder = null, int steamAppId = 0, string? winePrefixPath = null)
    {
        string? localAppData = GetLocalAppDataRoot(gameExecutablePath, gameFolder, game.LocalAppDataFolder, steamAppId, winePrefixPath);
        if (localAppData == null) return null;

        string gameDir = ResolveChildDirectory(localAppData, game.LocalAppDataFolder);
        return ResolveChildFile(gameDir, "Plugins.txt");
    }

    /// <summary>
    /// The game's Data folder. Prefers the path CMM already resolved for the active profile and
    /// falls back to the folder next to the executable.
    /// </summary>
    public static string? GetDataFolder(string? configuredDataFolder, string? gameExecutablePath)
    {
        if (!string.IsNullOrEmpty(configuredDataFolder)) return configuredDataFolder;

        string? exeDir = string.IsNullOrEmpty(gameExecutablePath)
            ? null
            : Path.GetDirectoryName(gameExecutablePath);

        return string.IsNullOrEmpty(exeDir) ? null : Path.Combine(exeDir, "Data");
    }

    /// <summary>Full path to the "My Games/&lt;Game&gt;" folder holding the .ini files, or null.</summary>
    public string? GetMyGamesPath(BethesdaGame game, string? gameExecutablePath, string? gameFolder = null, int steamAppId = 0, string? winePrefixPath = null)
    {
        string? myGames = GetDocumentsRoot(gameExecutablePath, gameFolder, game.GameFolder, steamAppId, winePrefixPath);
        return myGames == null ? null : ResolveChildDirectory(myGames, game.GameFolder);
    }

    // ── Roots ────────────────────────────────────────────────────────────────

    private string? GetLocalAppDataRoot(string? gameExecutablePath, string? installFolder, string gameFolder, int steamAppId, string? winePrefixPath)
    {
        if (OperatingSystem.IsWindows())
            return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        return SelectRoot(gameExecutablePath, installFolder, gameFolder, steamAppId, winePrefixPath, userDir =>
            ResolveChildDirectory(ResolveChildDirectory(userDir, "AppData"), "Local"));
    }

    private string? GetDocumentsRoot(string? gameExecutablePath, string? installFolder, string gameFolder, int steamAppId, string? winePrefixPath)
    {
        if (OperatingSystem.IsWindows())
            return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        return SelectRoot(gameExecutablePath, installFolder, gameFolder, steamAppId, winePrefixPath, userDir =>
            ResolveChildDirectory(ResolveChildDirectory(userDir, "Documents"), "My Games"));
    }

    /// <summary>
    /// Picks the best Wine prefix for this game: one that already holds the game's folder, or the
    /// first usable candidate so a first run can still create the file.
    ///
    /// The order of the candidates is what makes the fallback safe — see
    /// <see cref="EnumerateCandidatePrefixes"/>.
    /// </summary>
    private string? SelectRoot(string? gameExecutablePath, string? installFolder, string gameFolder, int steamAppId, string? winePrefixPath, Func<string, string> toRoot)
    {
        string? fallback = null;

        foreach (string userDir in _prefixes.EnumerateUserDirectories(installFolder, gameExecutablePath, steamAppId, winePrefixPath))
        {
            string root = toRoot(userDir);
            if (_fileService.DirectoryExists(ResolveChildDirectory(root, gameFolder)))
            {
                _log.Log($"[BethesdaTools] Using Wine prefix user directory: {userDir}");
                return root;
            }

            fallback ??= root;
        }

        if (fallback == null)
            _log.LogError(string.IsNullOrWhiteSpace(winePrefixPath)
                ? "[BethesdaTools] Could not locate a Wine/Proton prefix for this game — its config " +
                  "files cannot be read or written. Run the game once through Steam/Proton first, " +
                  "or set the Wine prefix in the game's settings."
                : $"[BethesdaTools] The Wine prefix set for this game holds no drive_c/users: {winePrefixPath}",
                null);

        return fallback;
    }

    // ── Case-insensitive path resolution ─────────────────────────────────────
    //
    // Wine prefixes live on a case-sensitive filesystem but hold paths written by Windows
    // code, so casing is inconsistent ("Plugins.txt" vs "plugins.txt", "AppData" vs "appdata").
    // These helpers match an existing entry regardless of case and otherwise return the
    // requested name unchanged, so callers can still create it.

    private string ResolveChildDirectory(string parent, string name) =>
        _prefixes.ResolveChildDirectory(parent, name);

    private string ResolveChildFile(string parent, string name)
    {
        string direct = Path.Combine(parent, name);
        if (_fileService.FileExists(direct)) return direct;
        if (!_fileService.DirectoryExists(parent)) return direct;

        var match = _fileService.GetFiles(parent, "*")
            .FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));

        return match ?? direct;
    }
}
