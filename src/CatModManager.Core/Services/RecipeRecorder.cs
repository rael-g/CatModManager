using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;

namespace CatModManager.Core.Services;

/// <summary>What an install records about itself.</summary>
public sealed class RecipeRecorder(IModRecipeStore recipes, PackageHasher packages)
{
    /// <summary>Reads the package off the caller's thread, unless its hashes are already known.</summary>
    public Task<RecipePackage> IdentifyAsync(string packagePath, CancellationToken ct) =>
        packages.IdentifyAsync(packagePath, ct);

    public Task RecordAsync(long gameId, Mod mod, ModRecipe recipe) => recipes.SaveAsync(gameId, mod, recipe);
}
