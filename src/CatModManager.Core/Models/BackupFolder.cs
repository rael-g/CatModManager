using System.IO;

namespace CatModManager.Core.Models;

/// <summary>
/// Names where the game's own files wait while mods stand over them.
///
/// Under the game folder rather than beside the mod library: setting a file aside is a rename, and a
/// rename only stays free while both names are on the same filesystem. The library is allowed to
/// live on another disk, and every covered file would become a full copy.
///
/// One tree per mount point, because mount points reaching into the same game share relative paths —
/// a Data and an Other both holding a foo.esp — and one tree for both restores the wrong original.
/// </summary>
public static class BackupFolder
{
    public static string RootFor(string gameFolder, string mountPointId) =>
        Path.Combine(gameFolder, "cmm", "backup", Sanitize(mountPointId));

    /// <summary>The folder that holds every mount point's tree — what a survey has to skip.</summary>
    public static string RootOf(string gameFolder) => Path.Combine(gameFolder, "cmm", "backup");

    /// <summary>A mount point id comes from a game definition, which owes the filesystem nothing.</summary>
    private static string Sanitize(string part)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) part = part.Replace(c, '_');
        return part;
    }
}
