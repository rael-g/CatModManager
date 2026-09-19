using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;

namespace CatModManager.Capabilities;

/// <summary>
/// Keeps a <see cref="TreeView"/>'s selection inside what its nodes say is selectable.
///
/// A tree that shows more than it can act on — every file in an archive, when only a folder can be a
/// mod root — has to refuse somewhere. Refusing the selection keeps the row readable, which is why it
/// is on screen at all, and the refusal is visible: nothing highlights.
/// </summary>
public static class FileTreeSelection
{
    /// <summary>
    /// Makes <paramref name="tree"/> drop any selection of a node whose
    /// <see cref="FileTreeNode.IsSelectable"/> is false, for as long as the tree lives.
    /// </summary>
    public static void RefuseUnselectable(TreeView tree)
    {
        bool undoing = false;

        tree.SelectionChanged += (_, e) =>
        {
            if (undoing || tree.SelectedItems == null) return;

            var refused = e.AddedItems.OfType<object>()
                .Where(item => NodeOf(item) is { IsSelectable: false })
                .ToList();

            if (refused.Count == 0) return;

            undoing = true;
            try { foreach (var item in refused) tree.SelectedItems.Remove(item); }
            finally { undoing = false; }
        };
    }

    /// <summary>
    /// The node behind a selected item, which is the item itself when the tree is bound to nodes and
    /// its <see cref="Control.Tag"/> when the tree was built out of containers.
    /// </summary>
    private static FileTreeNode? NodeOf(object item) =>
        item as FileTreeNode ?? (item as Control)?.Tag as FileTreeNode;
}
