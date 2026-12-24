using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Services;

/// <summary>A package recorded by name only, and the folder it may still be in.</summary>
public sealed record OwedPackage(long ModId, string DownloadsFolder, string FileName);

/// <summary>The recipe of each mod of each game. It goes when the game forgets the mod.</summary>
public interface IModRecipeStore
{
    /// <summary>Replaces the recipe, adding the mod to the game when it is not there yet.</summary>
    Task SaveAsync(long gameId, Mod mod, ModRecipe recipe);

    Task<ModRecipe?> LoadAsync(long gameId, string modRootPath);

    /// <inheritdoc cref="IModOrigins.From"/>
    IReadOnlyList<InstalledOrigin> OriginsOf(string source);

    /// <inheritdoc cref="IModOrigins.Adopt"/>
    Task AdoptAsync(IReadOnlyList<AdoptedOrigin> origins);

    /// <summary>The packages with a name and no hashes, of every game.</summary>
    IReadOnlyList<OwedPackage> PackagesWithoutHashes();

    Task SetPackageAsync(long modId, RecipePackage package);
}
