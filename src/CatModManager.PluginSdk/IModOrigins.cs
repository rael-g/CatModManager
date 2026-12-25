using System.Collections.Generic;
using System.Threading.Tasks;

namespace CatModManager.PluginSdk;

/// <summary>An installed mod of a game that came from a download.</summary>
/// <param name="ModFolder">As <see cref="IModInfo.ModRootPath"/> names it.</param>
/// <param name="PackageName">The file name of the package, or null when CMM does not know it.</param>
public sealed record InstalledOrigin(long GameId, string ModFolder, ModOrigin Origin, string? PackageName);

/// <summary>The origin a plugin knew for a mod installed before CMM kept it.</summary>
/// <param name="PackagePath">Where the package was, or null.</param>
public sealed record AdoptedOrigin(string ModFolder, ModOrigin Origin, string? PackagePath);

/// <summary>Where the installed mods of every game came from. CMM keeps it, a mod has one.</summary>
[ImplementedBy(ImplementedBy.Cmm)]
public interface IModOrigins
{
    /// <summary>The installed mods whose package came from that source.</summary>
    IReadOnlyList<InstalledOrigin> From(string source);

    /// <summary>
    /// Gives each mod named the origin, unless it has one. A folder that is no mod of a game is
    /// ignored.
    /// </summary>
    Task Adopt(IReadOnlyList<AdoptedOrigin> origins);
}
