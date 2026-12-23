namespace CatModManager.PluginSdk;

/// <summary>A profile of the open game.</summary>
/// <param name="IsOpen">Whether it is the one on screen.</param>
public sealed record GameProfile(long Id, string Name, bool IsOpen);
