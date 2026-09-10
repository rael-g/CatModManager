using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CatModManager.PluginSdk;

/// <summary>
/// Turns a Windows user-folder path — <c>%APPDATA%\RE2</c>, <c>%USERPROFILE%\Documents\My Games\…</c> —
/// into a real path on this machine.
///
/// On Windows that is just environment expansion. On Linux it is not: the variables do not exist,
/// the separators are wrong, and even once both are fixed the folder is not on the host at all. A
/// game running under Proton writes its saves and config inside the Wine prefix, under
/// <c>drive_c/users/steamuser</c>. Expanding such a path with the host environment yields either the
/// literal string back or a plausible-looking host path that no game will ever read or write.
///
/// The prefix is found from the game's install folder, which is the reliable anchor: the configured
/// executable may be a launcher, a script, or a bare command.
/// </summary>
public class WindowsUserFolders
{
    private readonly IFileService  _fileService;
    private readonly IPluginLogger _log;
    private readonly WinePrefixes  _prefixes;

    public WindowsUserFolders(IFileService fileService, IPluginLogger log)
    {
        _fileService = fileService;
        _log         = log;
        _prefixes    = new WinePrefixes(fileService);
    }

    /// <summary>
    /// Resolves <paramref name="windowsPath"/>, or null when it cannot be located.
    ///
    /// A trailing <c>\*</c> means "the one numeric subfolder", which is how the Steam-ID directory
    /// that FromSoftware and others create is addressed.
    /// </summary>
    /// <param name="gameFolder">The game's install folder — the anchor for finding the Wine prefix.</param>
    public string? Resolve(string? windowsPath, string? gameFolder, string? executablePath = null, int steamAppId = 0, string? winePrefixPath = null)
    {
        if (string.IsNullOrWhiteSpace(windowsPath)) return null;

        bool wantsNumericChild = windowsPath.EndsWith(@"\*", StringComparison.Ordinal)
                              || windowsPath.EndsWith("/*", StringComparison.Ordinal);
        if (wantsNumericChild) windowsPath = windowsPath[..^2];

        string? resolved = ResolveFolder(windowsPath, gameFolder, executablePath, steamAppId, winePrefixPath);
        if (resolved == null) return null;

        if (!wantsNumericChild) return resolved;

        // Steam-ID subfolder. Fall back to any single subfolder: a Wine prefix sometimes holds a
        // differently-named one, and returning the parent would make a backup of the wrong tree.
        var children = _fileService.GetDirectories(resolved).ToList();
        return children.FirstOrDefault(d => Path.GetFileName(d)!.All(char.IsDigit))
            ?? (children.Count == 1 ? children[0] : null);
    }

    private string? ResolveFolder(string windowsPath, string? gameFolder, string? executablePath, int steamAppId, string? winePrefixPath)
    {
        var (variable, rest) = SplitLeadingVariable(windowsPath);

        if (OperatingSystem.IsWindows())
        {
            string expanded = Environment.ExpandEnvironmentVariables(windowsPath);
            return _fileService.DirectoryExists(expanded) ? expanded : null;
        }

        if (variable == null)
        {
            // Already an absolute host path, or something we cannot interpret.
            return _fileService.DirectoryExists(windowsPath) ? windowsPath : null;
        }

        string? best = null;
        foreach (string userDir in _prefixes.EnumerateUserDirectories(gameFolder, executablePath, steamAppId, winePrefixPath))
        {
            string? root = MapVariable(variable, userDir);
            if (root == null) continue;

            string candidate = DescendCaseInsensitively(root, rest);
            if (_fileService.DirectoryExists(candidate))
            {
                _log.Log($"[SaveManager] Resolved {variable} via Wine prefix: {candidate}");
                return candidate;
            }

            best ??= candidate;
        }

        // Only report a path that exists. A save folder that is not there yet is not a folder to
        // back up, and pointing a restore at an invented path would write saves into nowhere.
        return best != null && _fileService.DirectoryExists(best) ? best : null;
    }

    /// <summary>Splits "%APPDATA%\RE2\Sub" into ("APPDATA", ["RE2", "Sub"]).</summary>
    private static (string? Variable, IReadOnlyList<string> Segments) SplitLeadingVariable(string windowsPath)
    {
        var segments = windowsPath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return (null, Array.Empty<string>());

        string head = segments[0];
        if (head.Length < 3 || head[0] != '%' || head[^1] != '%') return (null, segments);

        return (head[1..^1].ToUpperInvariant(), segments[1..]);
    }

    private string? MapVariable(string variable, string userDir) => variable switch
    {
        "APPDATA"      => DescendCaseInsensitively(userDir, ["AppData", "Roaming"]),
        "LOCALAPPDATA" => DescendCaseInsensitively(userDir, ["AppData", "Local"]),
        "USERPROFILE"  => userDir,
        _              => null,
    };

    private string DescendCaseInsensitively(string root, IReadOnlyList<string> segments) =>
        _prefixes.DescendCaseInsensitively(root, segments);
}
