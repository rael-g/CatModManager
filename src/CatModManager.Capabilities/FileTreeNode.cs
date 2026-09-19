using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CatModManager.Capabilities;

/// <summary>
/// One entry of a file tree on screen: the archive being installed, the files that appeared in the
/// game folder, a mod's own folder. What differs between those is what a row lets the user do, not
/// what a row is, so the shape and the totals live here and the verbs live in a subclass.
///
/// Built from flat paths, which is what every source of one of these actually has.
/// </summary>
public partial class FileTreeNode : ObservableObject
{
    /// <summary>Path from the root, separated by <c>/</c>. Empty on the root itself.</summary>
    public string RelPath { get; }

    /// <summary>The entry's own name, without the path. On the root, whatever the root is called.</summary>
    public string Name { get; }

    /// <summary>
    /// Set while building, not derived from having children: a folder shipped empty is still a
    /// folder, and calling it a file because nothing is under it is a lie the user can see.
    /// </summary>
    public bool IsDirectory { get; private set; }

    public ObservableCollection<FileTreeNode> Children { get; } = [];

    /// <summary>The node this hangs from, or null on the root.</summary>
    protected FileTreeNode? Parent { get; private set; }

    /// <summary>Bytes in this file, or in everything below this folder.</summary>
    public long Size { get; private set; }

    /// <summary>One for a file; how many files are below it for a folder.</summary>
    public int FileCount { get; private set; }

    /// <summary>
    /// Whether the user can pick this row. A tree that shows more than it can act on says so by
    /// refusing the click rather than by hiding what it will not take.
    /// </summary>
    public virtual bool IsSelectable => true;

    /// <summary>The subdued text beside the name. Empty says nothing, which is a valid answer.</summary>
    public virtual string Details => "";

    /// <summary>
    /// Whether this row is open. Lives on the node rather than in the tree so that what opens on
    /// first sight is decided where the tree is built, by whoever knows how deep the answer is.
    /// </summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    public FileTreeNode(string relPath, string name)
    {
        RelPath = relPath;
        Name    = name;
    }

    /// <summary>
    /// The tree a flat list of file paths implies, under a root of its own.
    /// </summary>
    /// <param name="entries">Each file's path from the root, and its size in bytes.</param>
    /// <param name="rootName">What the root row reads as — the archive, the mount point, the mod.</param>
    /// <param name="make">
    /// Builds one node, so a caller that needs verbs on a row gets its own subclass back rather than
    /// this one. Takes the path from the root and the entry's own name.
    /// </param>
    public static T Build<T>(
        IEnumerable<(string Path, long Size)> entries, string rootName, Func<string, string, T> make)
        where T : FileTreeNode
    {
        var root = make("", rootName);
        root.IsDirectory = true;

        foreach (var (path, size) in entries)
        {
            var segments = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0) continue;

            FileTreeNode node = root;

            for (int i = 0; i < segments.Length; i++)
            {
                string childPath = string.Join('/', segments.Take(i + 1));
                var child = node.Children.FirstOrDefault(c => c.Name == segments[i]);

                if (child == null)
                {
                    child = make(childPath, segments[i]);
                    child.Parent = node;
                    child.IsDirectory = i < segments.Length - 1;
                    node.Children.Add(child);
                }

                node = child;
            }

            node.Size      = size;
            node.FileCount = 1;
        }

        root.Total();
        root.Sort();
        return root;
    }

    private void Total()
    {
        if (Children.Count == 0) return;

        Size      = 0;
        FileCount = 0;

        foreach (var child in Children)
        {
            child.Total();
            Size      += child.Size;
            FileCount += child.FileCount;
        }
    }

    /// <summary>Folders first and largest first: what is worth a decision is what takes up room.</summary>
    private void Sort()
    {
        var ordered = Children.OrderByDescending(c => c.IsDirectory)
                              .ThenByDescending(c => c.Size)
                              .ThenBy(c => c.Name, StringComparer.Ordinal)
                              .ToList();

        Children.Clear();
        foreach (var child in ordered) { Children.Add(child); child.Sort(); }
    }
}
