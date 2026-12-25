namespace CatModManager.Ui.Models;

public class InstalledPluginItem
{
    public string DisplayName { get; init; } = string.Empty;
    public string Version     { get; init; } = string.Empty;
    public string Author      { get; init; } = string.Empty;
    public string Status      { get; init; } = string.Empty;
    public bool   CanUninstall { get; init; }
    public string? PackageId  { get; init; }

    /// <summary>
    /// What this plugin put into the UI, already counted and spelled out — "2 inspector tabs ·
    /// 1 installer". Empty for a plugin that registered nothing, which is a plugin doing nothing.
    /// </summary>
    public string Contributions { get; init; } = string.Empty;

    public bool HasContributions => Contributions.Length > 0;
}
