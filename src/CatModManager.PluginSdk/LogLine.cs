namespace CatModManager.PluginSdk;

/// <summary>One line of CMM's log.</summary>
public sealed record LogLine(string Text, bool IsError);
