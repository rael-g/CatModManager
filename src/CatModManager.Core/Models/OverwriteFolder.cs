using System;
using System.IO;

namespace CatModManager.Core.Models;

/// <summary>
/// The mod that holds what a session left in the game folder and the user chose to keep.
///
/// It is a mod because everything captured has to go back where it came from on the next mount, and
/// deploying a folder of files to a mount point is what a mod already is. Nothing about mounting,
/// priority or restoration needed a special case; only the name says it was made rather than
/// installed.
///
/// One per profile and mount point, because a mount point is a property of the mod rather than of
/// the file — one folder for all of them would have no way to say which target a captured file came
/// out of.
/// </summary>
public static class OverwriteFolder
{
    private const string Prefix    = "[overwrite] ";
    private const string Separator = " — ";

    /// <summary>The folder name for one profile's captures out of one mount point.</summary>
    public static string NameFor(string profile, string mountPointId) =>
        $"{Prefix}{Sanitize(profile)}{Separator}{Sanitize(mountPointId)}";

    public static string PathFor(string modsFolder, string profile, string mountPointId) =>
        Path.Combine(modsFolder, NameFor(profile, mountPointId));

    /// <summary>Whether a mod of this name was made by CMM rather than installed by the user.</summary>
    public static bool IsOverwrite(string? modName) =>
        modName != null && modName.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>
    /// Which mount point the captures in a folder of this name came out of, or null when the name is
    /// not one of ours. What makes restoration land on the path the file was taken from.
    /// </summary>
    public static string? MountPointIdOf(string? modName)
    {
        if (!IsOverwrite(modName)) return null;

        int cut = modName!.LastIndexOf(Separator, StringComparison.Ordinal);
        return cut < 0 ? null : modName[(cut + Separator.Length)..];
    }

    /// <summary>
    /// A name a filesystem will take. A profile is named by the user and a mount point id comes from
    /// a game definition, and neither is under any obligation to be a legal folder name.
    /// </summary>
    private static string Sanitize(string part)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) part = part.Replace(c, '_');
        return part.Replace(Separator, " - ");
    }
}
