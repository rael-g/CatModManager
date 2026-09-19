using System.Collections.Generic;

namespace CatModManager.Core.Models;

/// <summary>
/// What the install dialog is asked, for one archive: which folder in it is the mod root, and which
/// mount point the mod goes to.
/// </summary>
/// <param name="SourcePath">The archive or folder being installed. Shown as the dialog's subject.</param>
/// <param name="Entries">
/// Every file in it, by path from its root. The dialog builds its own tree out of these: a folder is
/// whatever a path implies, which is all an extractor promises.
/// </param>
/// <param name="MountPoints">Every mount point this game offers.</param>
/// <param name="DefaultMountPointId">Preselected. Null means the game's first mount point.</param>
/// <param name="SuggestedName">What to call the mod before the user types over it.</param>
public sealed record InstallLayoutRequest(
    string SourcePath,
    IReadOnlyList<string> Entries,
    IReadOnlyList<MountPointDef> MountPoints,
    string? DefaultMountPointId,
    string SuggestedName);

/// <summary>
/// One mod the archive turns out to contain.
/// </summary>
/// <param name="Path">
/// Archive-relative path of the folder to treat as this mod's root, backslash-separated. Empty is
/// the archive itself.
/// </param>
/// <param name="Name">What the mod is called in the list.</param>
/// <param name="MountPointId">Null means the game's default mount point.</param>
public sealed record InstallRoot(string Path, string Name, string? MountPointId = null);

/// <summary>
/// The user's answer. Null instead of one of these means they cancelled.
/// </summary>
/// <param name="Roots">In the order the user picked them, which is the order they install in.</param>
/// <param name="Merge">
/// True folds every root into one mod, where a file present in two roots comes from the one picked
/// later. False gives each root its own mod. Meaningless below two roots.
/// </param>
public sealed record InstallLayoutChoice(IReadOnlyList<InstallRoot> Roots, bool Merge = true)
{
    /// <summary>The ordinary answer: this whole archive is one mod.</summary>
    public InstallLayoutChoice(string rootPath, string name, string? mountPointId = null)
        : this([new InstallRoot(rootPath, name, mountPointId)]) { }

    /// <summary>The mod the merge is named and mounted after.</summary>
    public InstallRoot Primary => Roots[0];
}
