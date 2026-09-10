using System.Collections.Generic;

namespace CatModManager.Core.Models;

/// <summary>
/// What the install dialog is asked, for one archive: which folder in it is the mod root, and which
/// mount point the mod goes to.
///
/// Both at once because they are the same decision seen twice — SKSE ships wrapped in a folder
/// <em>and</em> belongs at the game root, and answering only half of that installs it wrong.
/// </summary>
/// <param name="SourcePath">The archive or folder being installed. Shown as the dialog's subject.</param>
/// <param name="Tree">The folders inside it, for the user to point at.</param>
/// <param name="MountPoints">Every mount point this game offers.</param>
/// <param name="DefaultMountPointId">Preselected. Null means the game's first mount point.</param>
/// <param name="SuggestedName">
/// What to call the mod before the user types over it. A file name is what is left when nobody knows
/// better, and a Nexus download's file name carries the ids the site needs and the user does not.
/// </param>
public sealed record InstallLayoutRequest(
    string SourcePath,
    ArchiveNode Tree,
    IReadOnlyList<MountPointDef> MountPoints,
    string? DefaultMountPointId,
    string SuggestedName);

/// <summary>
/// One mod the archive turns out to contain.
/// </summary>
/// <param name="Path">
/// Archive-relative path of the folder to treat as this mod's root, backslash-separated. Empty is
/// the archive itself — the common case, where the mod was packed correctly and Enter accepts.
/// </param>
/// <param name="Name">What the mod is called in the list.</param>
/// <param name="MountPointId">Null means the game's default mount point.</param>
public sealed record InstallRoot(string Path, string Name, string? MountPointId = null);

/// <summary>
/// The user's answer. Null instead of one of these means they cancelled, and cancelling installs
/// nothing rather than installing a guess.
///
/// A list because <b>one root is one mod, and two roots are two mods</b>. That single rule is what
/// answers the archive holding separate things — the ENB with <c>Main/</c> and <c>Optional/</c>, the
/// mod shipping SKSE alongside itself. Each root gets its own row, its own priority, and its own
/// mount point, so turning the optional half off is a checkbox rather than deleting files.
/// </summary>
public sealed record InstallLayoutChoice(IReadOnlyList<InstallRoot> Roots)
{
    /// <summary>The ordinary answer: this whole archive is one mod.</summary>
    public InstallLayoutChoice(string rootPath, string name, string? mountPointId = null)
        : this([new InstallRoot(rootPath, name, mountPointId)]) { }
}
