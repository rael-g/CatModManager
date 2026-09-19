using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Capabilities;
using CatModManager.Core.Models;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// One entry of a mod's own folder, as the Files tab shows it.
/// </summary>
public class ModFileNode : FileTreeNode
{
    public ModFileNode(string relPath, string name) : base(relPath, name) { }

    /// <inheritdoc/>
    public override string Details => IsDirectory
        ? $"{FileCount} file(s), {MountScan.Bytes(Size)}"
        : MountScan.Bytes(Size);

    /// <summary>
    /// Where this sits inside the mod, spelled for the filesystem. Empty on the root, which is the
    /// mod folder itself and names nothing to act on.
    /// </summary>
    public string ModPath => RelPath.Replace('/', Path.DirectorySeparatorChar);

    /// <summary>
    /// What is in <paramref name="modRootPath"/> right now, under a root named for the mod.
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
}
