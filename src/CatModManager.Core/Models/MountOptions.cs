using System.Collections.Generic;

namespace CatModManager.Core.Models;

public class MountOptions
{
    /// <summary>Real game root folder (e.g. C:\Games\Skyrim\). Never touched by the VFS.</summary>
    public string? GameFolderPath { get; set; }

    public List<Mod> ActiveMods { get; set; } = new();

    /// <summary>
    /// Effective mount points for this session.
    /// Built by combining game-defined + user-defined mount points.
    /// </summary>
    public List<MountPointDef> MountPoints { get; set; } = new();

    /// <summary>
    /// Folders that belong to CMM rather than to the game — where mods and downloads are kept.
    ///
    /// They default to living inside the game folder, so without this the base folder scan reads
    /// the whole mod library as if it were the game's own files.
    /// </summary>
    public List<string> WorkingFolders { get; set; } = new();

    /// <summary>
    /// The installation being mounted, so that what the session leaves in the game folder can be
    /// matched against what the user already decided about it. Zero disables that entirely.
    /// </summary>
    public long GameId { get; set; }

    /// <summary>
    /// The mod library captured files are kept in, as a mod of their own per mount point. Empty
    /// leaves capture unavailable, and a file decided that way stays in the game folder rather than
    /// being moved somewhere nobody named.
    /// </summary>
    public string OverwriteFolderPath { get; set; } = "";

    /// <summary>Names the overwrite mod, which is one per profile as well as per mount point.</summary>
    public string ProfileName { get; set; } = "";

    /// <summary>
    /// Whose the capture folders this session fills are. The name above is what they are called and
    /// the user may change it; this is what says they are this profile's and not another's.
    /// </summary>
    public long ProfileId { get; set; }
}
