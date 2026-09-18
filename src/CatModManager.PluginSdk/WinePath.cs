using System;
using System.IO;

namespace CatModManager.PluginSdk;

/// <summary>
/// Turns the Windows-style paths Wine reports back into the host paths they stand for.
/// </summary>
public static class WinePath
{
    /// <summary>
    /// The host path a Wine-reported path points at, or null when nothing maps it.
    ///
    /// <c>Z:</c> is the host root and needs nothing else. Every other letter is whatever
    /// <c>dosdevices</c> in that process's prefix says it is — a second Steam library gets a letter
    /// of its own, which is why a game outside the default library reported a drive nobody knew.
    /// </summary>
    /// <param name="winePrefix">
    /// The prefix the path was reported from. Without it only <c>Z:</c> can be answered: the letters
    /// are per-prefix, and two prefixes on one machine give the same letter to different folders.
    /// </param>
    public static string? ToHostPath(string? winePath, string? winePrefix = null)
    {
        if (string.IsNullOrWhiteSpace(winePath)) return null;

        // Wine reports the long-path form for some processes, and it is the same path.
        string path = winePath.StartsWith(@"\\?\", StringComparison.Ordinal) ? winePath[4..] : winePath;

        if (path.Length < 3 || path[1] != ':') return null;

        char   drive = char.ToUpperInvariant(path[0]);
        string rest  = path[2..].Replace('\\', '/');

        if (drive == 'Z') return rest;
        if (string.IsNullOrWhiteSpace(winePrefix)) return null;

        string? root = DriveRoot(winePrefix, drive);

        return root == null ? null : root.TrimEnd('/') + rest;
    }

    /// <summary>
    /// What a drive letter stands for in a prefix: <c>dosdevices/c:</c> and friends are symlinks to
    /// the host folders they front.
    /// </summary>
    private static string? DriveRoot(string winePrefix, char drive)
    {
        try
        {
            var link = new DirectoryInfo(
                Path.Combine(winePrefix, "dosdevices", $"{char.ToLowerInvariant(drive)}:"));

            if (!link.Exists) return null;

            return link.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? link.FullName;
        }
        catch { return null; }
    }
}
