namespace CatModManager.PluginSdk;

/// <summary>One file two mods both claim, seen from one of them.</summary>
/// <param name="Path">Inside the mod, '/'-separated.</param>
/// <param name="OtherMod">Name of the other mod.</param>
/// <param name="Wins">Whether the game sees this mod's file rather than <paramref name="OtherMod"/>'s.</param>
public sealed record ModConflict(string Path, string OtherMod, bool Wins);
