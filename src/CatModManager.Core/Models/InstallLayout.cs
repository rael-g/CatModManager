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
public sealed record InstallLayoutRequest(
    string SourcePath,
    ArchiveNode Tree,
    IReadOnlyList<MountPointDef> MountPoints,
    string? DefaultMountPointId);

/// <summary>
/// The user's answer. Null instead of one of these means they cancelled, and cancelling installs
/// nothing rather than installing a guess.
/// </summary>
/// <param name="RootPath">
/// Archive-relative path of the folder to treat as the mod root, backslash-separated. Empty is the
/// archive itself — the common case, where the mod was packed correctly and Enter accepts.
/// </param>
/// <param name="MountPointId">Null means the game's default mount point.</param>
public sealed record InstallLayoutChoice(string RootPath, string? MountPointId);
