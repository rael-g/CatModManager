using System.IO;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Models;

/// <summary>
/// Names the mod that holds what a session left in the game folder and the user chose to keep.
///
/// It is a mod because everything captured has to go back where it came from on the next mount, and
/// deploying a folder of files to a mount point is what a mod already is. Nothing about mounting,
/// priority or restoration needed a special case.
///
/// One per profile and mount point, because a mount point is a property of the mod rather than of
/// the file — one folder for all of them would have no way to say which target a captured file came
/// out of. That is what the name spells out, and only that: which folder belongs to which mount
/// point is recorded in <c>IOverwriteRegistry</c>, so this name is the user's to change.
/// </summary>
public static class OverwriteFolder
{
    /// <summary>The name a new capture folder is created under.</summary>
    public static string NameFor(string profile, string mountPointId) =>
        $"[overwrite] {Sanitize(profile)} — {Sanitize(mountPointId)}";

    /// <summary>
    /// The capture folder for this profile and mount point. One created under an earlier, looser
    /// spelling of the name is kept when it exists, so its captures are not split from new ones.
    /// </summary>
    public static string PathFor(string modsFolder, string profile, string mountPointId)
    {
        string legacy = LegacyPathFor(modsFolder, profile, mountPointId);
        return Directory.Exists(legacy) ? legacy : Path.Combine(modsFolder, NameFor(profile, mountPointId));
    }

    internal static string LegacyPathFor(string modsFolder, string profile, string mountPointId) =>
        Path.Combine(modsFolder,
            $"[overwrite] {LegacySanitize(profile)} \u2014 {LegacySanitize(mountPointId)}");

    /// <summary>
    /// A name a filesystem will take. A profile is named by the user and a mount point id comes from
    /// a game definition, and neither is under any obligation to be a legal folder name.
    /// </summary>
    private static string Sanitize(string part) => PortableFileName.Clean(part);

    private static string LegacySanitize(string part)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) part = part.Replace(c, '_');
        return part;
    }
}
