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
    /// <param name="previous">The data of each package of the version that was there.</param>
    /// <param name="installed">The destinations of the files of the new version, all copied.</param>
    public static void Delete(
        string modName,
        string modFolder,
        IReadOnlyList<InstallData> previous,
        IReadOnlyCollection<string> installed,
        ILogService log,
        IOwnWrites? writes = null)
    {
        var before = new InstalledFiles(modFolder, previous);
        if (!before.AllRecorded)
        {
            log.Log($"Updating '{modName}': files of the previous version may remain.");
            return;
        }

        var now = installed.ToHashSet(StringComparer.Ordinal);
        var nowIgnoringCase = installed.ToHashSet(StringComparer.OrdinalIgnoreCase);

        var onDisk = Directory.EnumerateFiles(modFolder, "*", InstalledFiles.EveryFileButLinks)
            .Select(full => (Full: full, Path: before.Relative(full)))
            .ToList();
        var spellings = onDisk.GroupBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);

        var deleted = new List<string>();
        foreach (var (full, path) in onDisk)
        {
            if (now.Contains(path) || before.Find(full) is not { } left) continue;

            // Where the disk ignores case, the only file of that name is the one just copied.
            var otherSpelling = nowIgnoringCase.Contains(path);
            if (otherSpelling && spellings[path] == 1) continue;

            if (!InstalledFiles.IsAsLeft(new FileInfo(full), left))
            {
                if (!otherSpelling)
                {
                    log.Log($"Updating '{modName}': kept '{path}', changed since it was installed.");
                    continue;
                }
                log.Log(ModOverwrite.Replaced(modName, path));
            }

            try
            {
                using (writes?.Writing(full)) File.Delete(full);
                deleted.Add(full);
            }
            catch (Exception ex) { log.LogError($"Updating '{modName}': could not delete '{path}'", ex); }
        }

        EmptyFolders.PruneAbove(modFolder, deleted);
    }
}
