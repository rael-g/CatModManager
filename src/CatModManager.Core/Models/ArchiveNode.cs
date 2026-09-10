using System;
using System.Collections.Generic;
using System.Linq;

namespace CatModManager.Core.Models;

/// <summary>
/// A directory inside an archive, as the install dialog shows it: the folders, not the files.
///
/// Built from the archive's file list, which is all any extractor promises. Directories are the
/// paths implied by that list, so an empty one does not appear — it holds nothing to install.
/// </summary>
public class ArchiveNode
{
    /// <summary>The folder's own name. Empty for the archive root.</summary>
    public string Name { get; init; } = "";

    /// <summary>
    /// Path from the archive root, backslash-separated, matching what
    /// <see cref="CatModManager.PluginSdk.IArchiveExtractor.GetFileList"/> returns. Empty for the
    /// root itself, which is what "install this archive as it came" means.
    /// </summary>
    public string Path { get; init; } = "";

    public List<ArchiveNode> Children { get; } = new();

    /// <summary>Files directly in this folder. Excludes the ones in its subfolders.</summary>
    public int FileCount { get; set; }

    /// <summary>Files here and everywhere below. What the user is really choosing the size of.</summary>
    public int TotalFileCount => FileCount + Children.Sum(c => c.TotalFileCount);

    /// <summary>
    /// The folder tree the entries imply, rooted at an unnamed node standing for the archive itself.
    /// </summary>
    /// <param name="entries">File paths relative to the archive root, separated by <c>\</c> or <c>/</c>.</param>
    public static ArchiveNode Build(IEnumerable<string> entries)
    {
        var root = new ArchiveNode();

        foreach (string entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry)) continue;

            var segments = entry.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0) continue;

            var current = root;
            // The last segment is the file. Everything before it is a folder that must exist.
            for (int i = 0; i < segments.Length - 1; i++)
            {
                string name = segments[i];
                var child = current.Children.FirstOrDefault(
                    c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

                if (child == null)
                {
                    child = new ArchiveNode
                    {
                        Name = name,
                        Path = current.Path.Length == 0 ? name : current.Path + "\\" + name,
                    };
                    current.Children.Add(child);
                }

                current = child;
            }

            current.FileCount++;
        }

        Sort(root);
        return root;
    }

    private static void Sort(ArchiveNode node)
    {
        node.Children.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        foreach (var child in node.Children) Sort(child);
    }

    /// <summary>
    /// The mapping that installs <paramref name="rootPath"/> as the mod root: every entry directly
    /// under it, mapped to its own name. An empty <paramref name="rootPath"/> is the archive itself,
    /// which is the mapping a verbatim extract would produce.
    /// </summary>
    public static Dictionary<string, string> MappingForRoot(string rootPath, IEnumerable<string> entries)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string prefix = string.IsNullOrEmpty(rootPath) ? "" : rootPath.Replace('/', '\\') + "\\";

        foreach (string entry in entries)
        {
            string normalized = entry.Replace('/', '\\');
            if (prefix.Length > 0 && !normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            string relative = normalized[prefix.Length..];
            string head = relative.Split('\\', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            if (head.Length == 0) continue;

            names.TryAdd(prefix + head, head);
        }

        return names;
    }
}
