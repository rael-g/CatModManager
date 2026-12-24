using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

/// <summary>Tells how a mod folder differs from what its installs left.</summary>
public static class ChangedByHand
{
    /// <param name="packages">The install data of the mod.</param>
    /// <returns>Null when it cannot tell: the folder is not there, or an install was not stamped.</returns>
    public static FileChanges? Of(
        string modFolder, IReadOnlyList<InstallData> packages, CancellationToken cancellation = default)
    {
        if (!Directory.Exists(modFolder)) return null;
        var installed = new InstalledFiles(modFolder, packages);
        if (!installed.AllRecorded) return null;

        var added = new List<string>();
        var modified = new List<string>();
        var there = new HashSet<InstalledFile>(ReferenceEqualityComparer.Instance);

        foreach (var path in Entries(modFolder, cancellation))
        {
            var file = new FileInfo(path);
            if (installed.Find(path) is not { } left || !there.Add(left))
                added.Add(Shown(installed.Relative(path)));
            else if (file.LinkTarget != null || !InstalledFiles.IsAsLeft(file, left))
                modified.Add(Shown(left.Path));
        }

        var missing = installed.Recorded.Where(left => !there.Contains(left)).Select(left => Shown(left.Path));
        return new FileChanges(Sorted(added), Sorted(missing), Sorted(modified));
    }

    /// <summary>Every file and link. A link to a folder is not entered.</summary>
    private static IEnumerable<string> Entries(string folder, CancellationToken cancellation)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
        {
            cancellation.ThrowIfCancellationRequested();
            var directory = new DirectoryInfo(entry);
            if (!directory.Exists || directory.LinkTarget != null) yield return entry;
            else
                foreach (var inner in Entries(entry, cancellation)) yield return inner;
        }
    }

    private static string Shown(string path) => path.Replace('\\', '/');

    private static IReadOnlyList<string> Sorted(IEnumerable<string> paths) =>
        paths.Order(StringComparer.OrdinalIgnoreCase).ToList();
}
