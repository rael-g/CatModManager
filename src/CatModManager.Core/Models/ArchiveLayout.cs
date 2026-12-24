using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Models;

/// <summary>
/// Turns the folder the user pointed at inside an archive into the mapping that installs it.
/// </summary>
public static class ArchiveLayout
{
    /// <summary>
    /// The mapping that installs <paramref name="rootPath"/> as the mod root: every entry directly
    /// under it, mapped to its own name. An empty <paramref name="rootPath"/> is the archive itself,
    /// which is the mapping a verbatim extract would produce.
    /// </summary>
    public static FileMapping MappingForRoot(string rootPath, IEnumerable<string> entries)
    {
        var names = new FileMapping();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string prefix = string.IsNullOrEmpty(rootPath) ? "" : rootPath.Replace('/', '\\') + "\\";

        foreach (string entry in entries)
        {
            string normalized = entry.Replace('/', '\\');
            if (prefix.Length > 0 && !normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            string relative = normalized[prefix.Length..];
            string head = relative.Split('\\', StringSplitOptions.RemoveEmptyEntries)
                                  .FirstOrDefault() ?? "";
            if (head.Length == 0) continue;

            if (seen.Add(head)) names.Add(prefix + head, head);
        }

        return names;
    }
}
