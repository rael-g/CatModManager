using System.Collections.Generic;
using System.Linq;

namespace CatModManager.Core.Models;

/// <summary>
/// Defines a location where mod files can be deployed.
/// <para>
/// <see cref="Path"/> can be:
///   • Relative (e.g. "Data") → resolved against the game folder at mount time.
///   • Absolute (e.g. "C:\Users\...\AppData\Local\...") → used as-is.
///   • Empty string → game root folder itself.
/// </para>
/// </summary>
public class MountPointDef
{
    /// <summary>Machine-readable key. Must be unique within a profile.</summary>
    public string Id   { get; set; } = "";

    /// <summary>Human-readable label shown in the UI.</summary>
    public string Name { get; set; } = "";

    /// <summary>Relative-to-game-folder or absolute path of the mount target.</summary>
    public string Path { get; set; } = "";

    /// <summary>
    /// True when this mount point comes from the game definition TOML (read-only in UI).
    /// False when added by the user.
    /// </summary>
    public bool IsGameDefined { get; set; }

    /// <summary>
    /// The mount points of a game, the default first: those of its definition, each replaced by the
    /// user's of the same id, and then the user's own.
    /// </summary>
    public static IReadOnlyList<MountPointDef> Effective(
        IReadOnlyList<MountPointDef> defined, IReadOnlyList<MountPointDef> user)
    {
        static bool Same(MountPointDef one, MountPointDef other) =>
            string.Equals(one.Id, other.Id, System.StringComparison.OrdinalIgnoreCase);

        var result = defined.Select(mp => user.FirstOrDefault(u => Same(u, mp)) ?? mp).ToList();
        foreach (var mp in user)
            if (!result.Any(e => Same(e, mp))) result.Add(mp);
        return result;
    }

    /// <summary>This mount point's absolute target, following the three rules documented above.</summary>
    public string ResolveAbsolute(string? gameFolder) => Resolve(Path, gameFolder);

    /// <summary>
    /// Turns a mount-point path into an absolute one, following the three rules documented above.
    ///
    /// The single place that decides them: an empty path, an unset game folder and an unexpanded
    /// environment variable are all edge cases a caller is likely to get wrong on its own.
    /// </summary>
    public static string Resolve(string? path, string? gameFolder)
    {
        var expanded = System.Environment.ExpandEnvironmentVariables(path ?? "");

        // Empty means the game root itself, not "the current directory".
        if (string.IsNullOrEmpty(expanded)) return gameFolder ?? "";

        if (System.IO.Path.IsPathRooted(expanded)) return expanded;

        return string.IsNullOrEmpty(gameFolder)
            ? expanded
            : System.IO.Path.Combine(gameFolder, expanded);
    }

    public MountPointDef() { }

    public MountPointDef(string id, string name, string path, bool isGameDefined = false)
    {
        Id            = id;
        Name          = name;
        Path          = path;
        IsGameDefined = isGameDefined;
    }
}
