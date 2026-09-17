using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CmmPlugin.REEngine.Services;

/// <summary>
/// The one archive layout this plugin knows better than the install dialog: several complete
/// versions of the same mod, side by side, each in its own folder with a <c>modinfo.ini</c>.
/// </summary>
public static class ReEngineVariants
{
    /// <summary>
    /// The variant folders in an archive, in the order they are offered. Fewer than two is not a
    /// variant archive — a single folder holding a <c>modinfo.ini</c> is just a mod that was packed
    /// inside a folder, and which folder is the mod root is the install dialog's question.
    /// </summary>
    public static List<string> FoldersIn(IEnumerable<string> entries)
    {
        var normalized = entries
            .Select(Normalize)
            .Where(e => e.Length > 0)
            .ToList();

        return normalized
            .Select(e => e.Split('/')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(folder => normalized.Any(e =>
                e.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(e).Equals("modinfo.ini", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(f => f)
            .ToList();
    }

    /// <summary>Whether the archive is worth taking away from the install dialog.</summary>
    public static bool IsVariantArchive(IEnumerable<string> entries) => FoldersIn(entries).Count >= 2;

    private static string Normalize(string entry) =>
        string.Join('/', entry
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(segment => segment != "."));
}
