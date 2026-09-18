namespace CatModManager.Ui.Models;

/// <summary>
/// One loaded plugin, as the menu that lists them reads it.
/// </summary>
/// <param name="Label">Name and version, which is what identifies a plugin to whoever installed it.</param>
/// <param name="Contributions">
/// What it put into the UI — "2 inspector tabs · 1 installer" — or a sentence saying it put nothing,
/// because an empty line under a name reads as a rendering bug rather than as an answer.
/// </param>
public record LoadedPluginItem(string Label, string Contributions);
