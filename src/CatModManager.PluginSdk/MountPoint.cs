namespace CatModManager.PluginSdk;

/// <summary>A place a mod's files can be deployed to in the active game.</summary>
/// <param name="Id">What <see cref="IModInfo.MountPointId"/> names it by.</param>
/// <param name="Name">As the user reads it.</param>
/// <param name="Path">
/// As configured: relative to the game folder, absolute, or empty for the game folder itself.
/// </param>
public sealed record MountPoint(string Id, string Name, string Path);
