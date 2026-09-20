using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Capabilities;
using CatModManager.Core.Models;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// One entry of a mod's own folder, as the Files tab shows it, and who else lays claim to it.
/// </summary>
public class ModFileNode : FileTreeNode
{
    public ModFileNode(string relPath, string name) : base(relPath, name) { }

    /// <summary>
    /// The mod that reaches the game folder with this path instead of this one, or null when nobody
    /// disputes it. A file that has one is a file this mod ships and the game never sees.
    /// </summary>
    public string? LosesTo { get; private set; }

    /// <summary>Whether this file ships and the game never sees it.</summary>
    public bool IsLost => LosesTo != null;

    /// <summary>The mods whose version of this path this one covers.</summary>
    public IReadOnlyList<string> Beats { get; private set; } = [];

    /// <summary>How many files under this are lost to another mod. Zero on a file that is not.</summary>
    public int LostCount { get; private set; }

    /// <inheritdoc/>
    public override string Details => IsDirectory
        ? $"{FileCount} file(s), {MountScan.Bytes(Size)}{Lost}"
        : $"{MountScan.Bytes(Size)}{Claims}";

    /// <summary>
    /// Counts only what this mod loses. "overridden" alone would read as the count of the rows
    /// below saying "overrides", which is the opposite set.
    /// </summary>
    private string Lost => LostCount == 0 ? "" : $", {LostCount} overridden away";

    private string Claims => (LosesTo, Beats.Count) switch
    {
        (null, 0)   => "",
        (null, _)   => $" · overrides {string.Join(", ", Beats)}",
        (var m, 0)  => $" · overridden by {m}",
        (var m, _)  => $" · overridden by {m}, overrides {string.Join(", ", Beats)}"
    };

    /// <summary>
    /// Where this sits inside the mod, spelled for the filesystem. Empty on the root, which is the
    /// mod folder itself and names nothing to act on.
    /// </summary>
    public string ModPath => RelPath.Replace('/', Path.DirectorySeparatorChar);

    /// <summary>
    /// What is in <paramref name="mod"/>'s folder right now, under a root named for the mod, with
    /// nothing said yet about who disputes it — see <see cref="Mark"/>.
    ///
    /// Read whole rather than a folder at a time: a capture folder is worth seeing at once, and the
    /// question it raises — what is in here that I did not put here — is not one that answers itself
    /// one level down.
    /// </summary>
    public static ModFileNode Of(Mod mod)
    {
        IEnumerable<(string, long)> files = [];

        if (Directory.Exists(mod.ModRootPath))
            files = Directory.EnumerateFiles(mod.ModRootPath, "*", SearchOption.AllDirectories)
                             .Select(full => (Path.GetRelativePath(mod.ModRootPath, full),
                                              new FileInfo(full).Length));

        var root = Build(files, mod.Name, (relPath, name) => new ModFileNode(relPath, name));
        root.IsExpanded = true;
        return root;
    }

    /// <summary>
    /// Spreads this mod's entry in the conflict report over the tree, replacing whatever was marked
    /// before. The report keys files the way the mount does — backslash, case-insensitive — and the
    /// tree keys them the way a path splits, so the join happens here rather than leaving either
    /// side to guess the other's spelling.
    /// </summary>
    public void Mark(IEnumerable<ModConflictInfo> conflicts)
    {
        var byPath = conflicts
            .GroupBy(c => c.FilePath.Replace('\\', '/'), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        Spread(byPath);
    }

    private int Spread(IReadOnlyDictionary<string, List<ModConflictInfo>> byPath)
    {
        if (!IsDirectory)
        {
            var mine = byPath.TryGetValue(RelPath, out var found) ? found : [];

            LosesTo = mine.FirstOrDefault(c => c.Type == ConflictType.Loses)?.OtherModName;
            Beats   = mine.Where(c => c.Type == ConflictType.Wins)
                          .Select(c => c.OtherModName).Distinct().ToList();

            OnPropertyChanged(nameof(LosesTo));
            OnPropertyChanged(nameof(IsLost));
            OnPropertyChanged(nameof(Beats));
            OnPropertyChanged(nameof(Details));

            return LosesTo == null ? 0 : 1;
        }

        LostCount = Children.Cast<ModFileNode>().Sum(c => c.Spread(byPath));

        OnPropertyChanged(nameof(LostCount));
        OnPropertyChanged(nameof(Details));

        return LostCount;
    }
}
