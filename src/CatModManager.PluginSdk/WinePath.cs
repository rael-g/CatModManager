using System;

namespace CatModManager.PluginSdk;

/// <summary>
/// Turns the Windows-style paths Wine reports back into the host paths they stand for.
/// </summary>
public static class WinePath
{
    /// <summary>
    /// The host path a Wine-reported path points at, or null when it names nothing outside the
    /// prefix.
    ///
    /// Only <c>Z:</c> converts, because that is the drive Wine maps the host root to. Every other
    /// letter is a folder inside the prefix, and its contents are not host paths at all.
    /// </summary>
    public static string? ToHostPath(string? winePath)
    {
        if (string.IsNullOrWhiteSpace(winePath)) return null;
        if (winePath.Length < 3 || winePath[1] != ':') return null;
        if (char.ToUpperInvariant(winePath[0]) != 'Z') return null;

        return winePath[2..].Replace('\\', '/');
    }
}
