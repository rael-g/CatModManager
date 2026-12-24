using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Core.Models;

namespace CatModManager.Core.Services;

/// <summary>
/// Deletes what the previous version of a mod installed and the new one did not. A file no install
/// data mentions, or that is not as its install left it, is the user's and stays.
/// </summary>
public static class UpdateLeftovers
{
    /// <summary>Links are not followed, and neither they nor what they lead to is ever deleted.</summary>
    private static readonly EnumerationOptions EveryFileButLinks = new()
    {
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    /// <param name="previous">The data of each package of the version that was there.</param>
    /// <param name="installed">The destinations of the files of the new version, all copied.</param>
    public static void Delete(
        string modName,
        string modFolder,
        IReadOnlyList<InstallData> previous,
        IReadOnlyCollection<string> installed,
        ILogService log)
    {
        if (previous.Count == 0 || previous.Any(data => data.Files == null)
            || new DirectoryInfo(modFolder).LinkTarget != null)
        {
            log.Log($"Updating '{modName}': files of the previous version may remain.");
            return;
        }

        var before = new Dictionary<string, InstalledFile>(StringComparer.Ordinal);
        var beforeIgnoringCase = new Dictionary<string, InstalledFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in previous.SelectMany(data => data.Files!))
            before[file.Path] = beforeIgnoringCase[file.Path] = file;

        var now = installed.ToHashSet(StringComparer.Ordinal);
        var nowIgnoringCase = installed.ToHashSet(StringComparer.OrdinalIgnoreCase);

        var onDisk = Directory.EnumerateFiles(modFolder, "*", EveryFileButLinks)
            .Select(full => (Full: full,
                             Path: Path.GetRelativePath(modFolder, full).Replace(Path.DirectorySeparatorChar, '\\')))
            .ToList();
        var spellings = onDisk.GroupBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);

        var deleted = new List<string>();
        foreach (var (full, path) in onDisk)
        {
            if (now.Contains(path)) continue;
            if (!before.TryGetValue(path, out var left) && !beforeIgnoringCase.TryGetValue(path, out left)) continue;

            // Where the disk ignores case, the only file of that name is the one just copied.
            if (nowIgnoringCase.Contains(path) && spellings[path] == 1) continue;

            var file = new FileInfo(full);
            if (file.Length != left.Size || file.LastWriteTimeUtc.Ticks != left.Modified)
            {
                log.Log($"Updating '{modName}': kept '{path}', changed since it was installed.");
                continue;
            }

            try
            {
                file.Delete();
                deleted.Add(full);
            }
            catch (Exception ex) { log.LogError($"Updating '{modName}': could not delete '{path}'", ex); }
        }

        EmptyFolders.PruneAbove(modFolder, deleted);
    }
}
