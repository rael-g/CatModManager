using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.Core.Models;

namespace CatModManager.Core.Services;

/// <summary>
/// Stores the installations the user manages.
///
/// Separate from <see cref="IProfileService"/>: an installation is not a side effect of saving a
/// profile, and writing it through one lets a profile the user is not looking at edit it.
/// </summary>
public interface IGameService
{
    /// <summary>Every game, ordered by display name.</summary>
    Task<IReadOnlyList<Game>> ListGamesAsync();

    /// <summary>The game, or null when there is no such row.</summary>
    Task<Game?> LoadGameAsync(long gameId);

    /// <summary>
    /// The game already managing this folder, or null. What makes adding a game the user already
    /// has adopt it rather than duplicate it.
    /// </summary>
    Task<Game?> FindByBasePathAsync(string baseDataPath);

    /// <summary>Stores the game, and returns its id — assigned here when it was zero.</summary>
    Task<long> SaveGameAsync(Game game);

    /// <summary>
    /// Removes the game, its profiles and its mod inventory. Nothing on disk is touched: the mods
    /// stay in their folder, and adding the game back finds them again.
    /// </summary>
    Task DeleteGameAsync(long gameId);
}
