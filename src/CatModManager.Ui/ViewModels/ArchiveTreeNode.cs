using System.Collections.Generic;
using System.Linq;
using CatModManager.Capabilities;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// One entry of the archive being installed, as the install dialog shows it.
///
/// Files are there to be read, not picked: a mod root is a folder, and a tree that hid the files
/// would make the user recognise a folder by its name alone — which is exactly what is unreliable
/// about a badly packed archive.
/// </summary>
public class ArchiveTreeNode : FileTreeNode
{
    public ArchiveTreeNode(string relPath, string name) : base(relPath, name) { }

    /// <inheritdoc/>
    public override bool IsSelectable => IsDirectory;

    /// <inheritdoc/>
    public override string Details => IsDirectory ? $"{FileCount} file(s)" : "";

    /// <summary>
    /// Archive-relative path, backslash-separated, which is the spelling
    /// <see cref="Core.Models.ArchiveLayout.MappingForRoot"/> matches entries against.
    /// </summary>
    public string ArchivePath => RelPath.Replace('/', '\\');

    /// <summary>
    /// The archive's own contents as a tree, under a root standing for the archive itself.
    ///
    /// Only that root comes expanded. A deep archive opened whole is a wall, and the answer is
    /// nearly always at the top.
    /// </summary>
    public static ArchiveTreeNode Build(IEnumerable<string> entries, string rootName)
    {
        var root = Build(entries.Select(entry => (entry, 0L)), rootName,
                         (relPath, name) => new ArchiveTreeNode(relPath, name));

        root.IsExpanded = true;
        return root;
    }
}
