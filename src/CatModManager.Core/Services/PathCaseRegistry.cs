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
/// match. File names are left alone: they are not containers, and the caller's map already collapses
/// them case-insensitively.
/// </summary>
internal sealed class PathCaseRegistry
{
    /// <summary>Canonical path so far, keyed by that same path with the last segment as written.</summary>
    private readonly Dictionary<string, string> _canonical = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="key">Relative path with '\' separators, as the conflict map keys them.</param>
    /// <returns>
    /// The same path with every directory segment spelled the way it was first registered. The file
    /// name is returned untouched.
    /// </returns>
    public string Canonicalize(string key)
    {
        int lastSeparator = key.LastIndexOf('\\');
        if (lastSeparator <= 0) return key;

        var canonical = new StringBuilder(key.Length);

        foreach (var segment in key[..lastSeparator].Split('\\'))
        {
            if (segment.Length == 0) continue;

            if (canonical.Length > 0) canonical.Append('\\');
            string probe = canonical.Append(segment).ToString();

            if (_canonical.TryGetValue(probe, out var settled))
                canonical.Clear().Append(settled);
            else
                _canonical[probe] = probe;
        }

        return canonical.Append(key[lastSeparator..]).ToString();
    }
}
