using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CatModManager.PluginSdk;

/// <summary>
/// Finds the Wine/Proton prefixes a game's Windows-side files could be in, and walks paths inside
/// them.
///
/// Only discovery lives here. What to do when the wanted folder is not there is the caller's policy
/// and the two callers disagree: a save folder that does not exist is not a folder to back up, while
/// a Plugins.txt that does not exist yet is exactly the file a first run has to create.
/// </summary>
public class WinePrefixes
{
    private readonly IFileService _fileService;

    public WinePrefixes(IFileService fileService) => _fileService = fileService;

    /// <summary>
    /// The <c>drive_c/users/&lt;user&gt;</c> directory of every candidate prefix, most specific
    /// first. Callers are expected to take the first one that holds what they want, and to treat
    /// the first entry overall as the fallback when none does.
    /// </summary>
    /// <param name="gameFolder">Install folder — the anchor for finding the Steam library.</param>
    /// <param name="executablePath">
    /// Secondary anchor. Weaker than the install folder because it may be a launcher, a wrapper
    /// script, or a bare command that lives nowhere near the game.
    /// </param>
    /// <param name="steamAppId">
    /// Names the game's own prefix outright. Without it every prefix on the disk is a candidate and
    /// the fallback is whichever happens to be enumerated first — which on a first run means writing
    /// into another game's prefix.
    /// </param>
    /// <param name="manualPrefix">
    /// The prefix the user named for this game. Beats every detected candidate, and beats
    /// <c>WINEPREFIX</c> too, which is process-wide and cannot answer two games at once.
    /// </param>
    public IEnumerable<string> EnumerateUserDirectories(
        string? gameFolder, string? executablePath, int steamAppId = 0, string? manualPrefix = null)
    {
        foreach (string prefix in EnumerateCandidatePrefixes(gameFolder, executablePath, steamAppId, manualPrefix))
        {
            string? userDir = GetUserDirectory(prefix);
            if (userDir != null) yield return userDir;
        }
    }

    /// <summary>
    /// Wine prefixes hold Windows-authored paths on a case-sensitive filesystem, so casing is
    /// inconsistent ("AppData" vs "appdata", "Saves" vs "saves"). Matches what is actually there,
    /// and otherwise returns the requested name unchanged so the caller can still create it.
    /// </summary>
    public string DescendCaseInsensitively(string root, IReadOnlyList<string> segments)
    {
        string current = root;
        foreach (string segment in segments)
        {
            string direct = Path.Combine(current, segment);
            if (_fileService.DirectoryExists(direct)) { current = direct; continue; }

            string? match = _fileService.GetDirectories(current)
                .FirstOrDefault(d => string.Equals(Path.GetFileName(d), segment, StringComparison.OrdinalIgnoreCase));

            current = match ?? direct;
        }
        return current;
    }

    /// <summary><see cref="DescendCaseInsensitively"/> for a single level.</summary>
    public string ResolveChildDirectory(string parent, string name) =>
        DescendCaseInsensitively(parent, [name]);

    /// <summary>
    /// Prefixes worth probing, most specific first: the explicit environment overrides, then the
    /// game's own prefix when its Steam AppId is known, then every other compatdata prefix next to
    /// the game's steamapps/common install.
    ///
    /// The AppId entry comes before the sweep rather than merely being in it, because callers fall
    /// back to the first candidate.
    ///
    /// A prefix the user named is the only candidate. Detection running underneath it would mean a
    /// wrong answer silently landing somewhere else instead of failing where it was given.
    /// </summary>
    private IEnumerable<string> EnumerateCandidatePrefixes(
        string? gameFolder, string? executablePath, int steamAppId, string? manualPrefix)
    {
        if (!string.IsNullOrWhiteSpace(manualPrefix))
        {
            yield return manualPrefix;
            yield break;
        }

        string? compatData = Environment.GetEnvironmentVariable("STEAM_COMPAT_DATA_PATH");
        if (!string.IsNullOrEmpty(compatData)) yield return Path.Combine(compatData, "pfx");

        string? winePrefix = Environment.GetEnvironmentVariable("WINEPREFIX");
        if (!string.IsNullOrEmpty(winePrefix)) yield return winePrefix;

        string? steamApps = WalkUpToSteamApps(gameFolder)
                         ?? WalkUpToSteamApps(string.IsNullOrEmpty(executablePath)
                                              ? null : Path.GetDirectoryName(executablePath));
        if (steamApps == null) yield break;

        string compatRoot = Path.Combine(steamApps, "compatdata");

        string? own = steamAppId > 0 ? Path.Combine(compatRoot, steamAppId.ToString(), "pfx") : null;
        if (own != null) yield return own;

        foreach (string dir in _fileService.GetDirectories(compatRoot))
        {
            string pfx = Path.Combine(dir, "pfx");
            if (pfx != own) yield return pfx;
        }
    }

    private static string? WalkUpToSteamApps(string? startDirectory)
    {
        if (string.IsNullOrEmpty(startDirectory)) return null;

        var dir = new DirectoryInfo(startDirectory);
        while (dir != null)
        {
            if (string.Equals(dir.Name, "steamapps", StringComparison.OrdinalIgnoreCase)) return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }

    /// <summary>
    /// <c>&lt;prefix&gt;/drive_c/users/&lt;user&gt;</c>. Proton always uses "steamuser"; hand-rolled
    /// Wine prefixes use the real login name.
    ///
    /// A path already inside <c>users</c> is taken as the answer itself, so naming either the prefix
    /// or the user folder inside it works.
    /// </summary>
    private string? GetUserDirectory(string prefix)
    {
        if (IsInsideUsers(prefix)) return prefix;

        string users = DescendCaseInsensitively(prefix, ["drive_c", "users"]);
        if (!_fileService.DirectoryExists(users)) return null;

        var candidates = _fileService.GetDirectories(users)
            .Where(d => !string.Equals(Path.GetFileName(d), "Public", StringComparison.OrdinalIgnoreCase))
            .ToList();

        return candidates.FirstOrDefault(d =>
                   string.Equals(Path.GetFileName(d), "steamuser", StringComparison.OrdinalIgnoreCase))
            ?? candidates.FirstOrDefault();
    }

    private static bool IsInsideUsers(string path)
    {
        string? parent = Path.GetDirectoryName(path.TrimEnd(Path.DirectorySeparatorChar));
        return string.Equals(Path.GetFileName(parent), "users", StringComparison.OrdinalIgnoreCase);
    }
}
