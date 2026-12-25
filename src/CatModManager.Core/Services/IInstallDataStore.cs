using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Services;

/// <summary>A package recorded by name only, and the folder it may still be in.</summary>
public sealed record OwedPackage(long ModId, int Position, string DownloadsFolder, string FileName);

/// <summary>A mod of a game, whether or not any profile has it.</summary>
public sealed record StoredMod(long Id, string Folder, string Name, string Version);

/// <summary>The install data of each mod of each game. It goes when the game forgets the mod.</summary>
public interface IInstallDataStore
{
    /// <summary>Replaces the install data, adding the mod to the game when it is not there yet.</summary>
    Task SaveAsync(long gameId, Mod mod, InstallData data);

    /// <summary>Adds the data of one more package, after those the mod has.</summary>
    Task AppendAsync(long gameId, Mod mod, InstallData data);

    /// <summary>The data of each package of the mod, in the order they were installed.</summary>
    /// <summary>What every mod of the game was installed from, by its folder, in one read.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<InstallData>>> LoadAllAsync(long gameId);

    Task<IReadOnlyList<InstallData>> LoadAsync(long gameId, string modRootPath);

    /// <summary>
    /// Gives the package of that mod with that MD5 the origin, unless it has one.
    /// </summary>
    Task SetOriginAsync(long gameId, string modRootPath, string md5, ModOrigin origin);

    /// <summary>Every mod of the game but the capture folders, which belong to a profile.</summary>
    IReadOnlyList<StoredMod> ModsOf(long gameId);

    /// <inheritdoc cref="IModOrigins.From"/>
    IReadOnlyList<InstalledOrigin> OriginsOf(string source);

    /// <inheritdoc cref="IModOrigins.Adopt"/>
    Task AdoptAsync(IReadOnlyList<AdoptedOrigin> origins);

    /// <summary>The packages with a name and no hashes, of every game.</summary>
    IReadOnlyList<OwedPackage> PackagesWithoutHashes();

    Task SetPackageAsync(long modId, int position, InstallPackage package);
}
