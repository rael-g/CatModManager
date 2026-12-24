using System.Threading.Tasks;
using CatModManager.Core.Models;

namespace CatModManager.Core.Services;

/// <summary>The recipe of each mod of each game. It goes when the game forgets the mod.</summary>
public interface IModRecipeStore
{
    /// <summary>Replaces the recipe, adding the mod to the game when it is not there yet.</summary>
    Task SaveAsync(long gameId, Mod mod, ModRecipe recipe);

    Task<ModRecipe?> LoadAsync(long gameId, string modRootPath);
}
