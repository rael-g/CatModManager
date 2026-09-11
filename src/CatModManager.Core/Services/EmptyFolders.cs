using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CatModManager.Core.Services;

public static class EmptyFolders
{
    /// <summary>
    /// Takes away the directories emptied by what was just moved or deleted, deepest first, stopping
    /// at <paramref name="root"/> — a folder left holding the skeleton of a cache is the mess this
    /// was supposed to clear.
    /// </summary>
    public static void PruneAbove(string root, IEnumerable<string> touched)
    {
        var stop = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

        var candidates = new HashSet<string>();

        foreach (var path in touched)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            while (!string.IsNullOrEmpty(dir) && dir.Length > stop.Length)
            {
                candidates.Add(dir);
                dir = Path.GetDirectoryName(dir);
            }
        }

        foreach (var dir in candidates.OrderByDescending(d => d.Length))
        {
            try
            {
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                    Directory.Delete(dir);
            }
            catch { }
        }
    }
}
