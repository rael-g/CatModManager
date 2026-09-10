using System;
using System.Collections.Generic;
using System.Linq;

namespace CatModManager.Core.Models;

/// <summary>
/// The decisions recorded for one game, answering what is to be done with a given path.
///
/// A decision covers the path it was made for and everything under it, and the most specific one
/// wins. Inheritance is not a convenience: without it a cache folder would be a thousand rows, and a
/// file that turned up inside it tomorrow would still be uncovered — the dialog would come back
/// forever, which is the whole of what the memory was for.
/// </summary>
public sealed class FileDecisionSet
{
    private readonly Dictionary<string, FileDisposition> _byPath;

    public FileDecisionSet(IEnumerable<FileDecision> decisions)
    {
        _byPath = new Dictionary<string, FileDisposition>(PathComparer);
        foreach (var d in decisions) _byPath[Normalize(d.RelPath)] = d.Disposition;
    }

    public static FileDecisionSet Empty { get; } = new([]);

    public int Count => _byPath.Count;

    /// <summary>
    /// What was decided for <paramref name="relPath"/>, by itself or by an ancestor, or null when
    /// nobody has ruled on it or anything containing it.
    /// </summary>
    public FileDisposition? For(string relPath)
    {
        var path = Normalize(relPath);

        while (true)
        {
            if (_byPath.TryGetValue(path, out var d)) return d;

            int cut = path.LastIndexOf('/');
            if (cut < 0) return null;
            path = path[..cut];
        }
    }

    public IEnumerable<FileDecision> All() =>
        _byPath.Select(kv => new FileDecision(kv.Key, kv.Value))
               .OrderBy(d => d.RelPath, PathComparer);

    /// <summary>
    /// One spelling for a path that arrives written either way: forward slashes, no leading or
    /// trailing separator. What goes into the database and what is looked up have to agree, and a
    /// path built by <c>Path.Combine</c> on Windows does not agree with one typed into a dialog.
    /// </summary>
    public static string Normalize(string relPath) =>
        relPath.Replace('\\', '/').Trim('/');

    private static StringComparer PathComparer => OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;
}
