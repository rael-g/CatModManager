namespace CatModManager.PluginSdk;

/// <summary>An installation the user added to CMM.</summary>
/// <param name="Id">
/// Names this installation, unlike <see cref="IModManagerState.GameId"/>, which names the game
/// definition and is shared by two installations of the same game.
/// </param>
/// <param name="IsOpen">Whether it is the one on screen.</param>
/// <param name="NexusDomain">The Nexus Mods domain of its game definition, or null.</param>
/// <param name="DefinitionId">
/// The game definition, as <see cref="IModManagerState.GameId"/> names it.
/// </param>
public sealed record ManagedGame(long Id, string Name, bool IsOpen, string? NexusDomain = null,
    string? DefinitionId = null);
