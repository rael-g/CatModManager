using System;
using System.Collections.Generic;
using System.Text;

namespace CatModManager.Core.Services;

/// <summary>
/// Settles on one spelling per directory segment, the way Windows does when a path is created.
///
/// Windows resolves a path segment by segment against what already exists: with <c>textures\</c>
/// present, creating <c>Textures\a.dds</c> lands inside the existing directory and does not rename
/// it. A case-sensitive filesystem instead grows a second directory, and the game — which asks for
/// one spelling — sees only half the files.
///
/// Whoever registers a segment first defines its spelling, and every later path is rewritten to
/// match. Register the directories already on disk first and they win, which is the rule Windows
/// actually applies.
/// </summary>
internal sealed class PathCaseRegistry
{
    /// <summary>Canonical path so far, keyed by that same path with the last segment as written.</summary>
    private readonly Dictionary<string, string> _canonical = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Settled form of a whole directory path, keyed by the path as it was handed in. Every file in
    /// a folder repeats that folder's path, and settling it walks and rebuilds it segment by segment.
    /// </summary>
    private readonly Dictionary<string, string> _settledDirectories = new(StringComparer.Ordinal);

    /// <param name="key">Relative path with '\' separators, as the conflict map keys them.</param>
    /// <returns>
    /// The same path with every directory segment spelled the way it was first registered. The file
    /// name is returned untouched — nothing nests inside it, and the conflict map already collapses
    /// file names case-insensitively.
    /// </returns>
    public string Canonicalize(string key)
    {
        int lastSeparator = key.LastIndexOf('\\');
        if (lastSeparator <= 0) return key;

        return Settle(key[..lastSeparator]) + key[lastSeparator..];
    }

    /// <summary>
    /// Registers every segment of a path that is entirely directories, and returns it respelled.
    /// </summary>
    public string CanonicalizeDirectory(string path) =>
        string.IsNullOrEmpty(path) ? path : Settle(path);

    private string Settle(string directories)
    {
        if (_settledDirectories.TryGetValue(directories, out var memo)) return memo;

        return _settledDirectories[directories] = SettleUncached(directories);
    }

    private string SettleUncached(string directories)
    {
        var canonical = new StringBuilder(directories.Length);

        foreach (var segment in directories.Split('\\'))
        {
            if (segment.Length == 0) continue;

            if (canonical.Length > 0) canonical.Append('\\');
            string probe = canonical.Append(segment).ToString();

            if (_canonical.TryGetValue(probe, out var settled))
                canonical.Clear().Append(settled);
            else
                _canonical[probe] = probe;
        }

        return canonical.ToString();
    }
}
