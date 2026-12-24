using System.Collections.Generic;

namespace CatModManager.PluginSdk;

/// <summary>
/// Choices of a FOMOD installer made ahead of time. A step, a group and an option are identified by
/// position, and the names are what the installer checks them against: if any disagrees, the
/// choices are not those of this installer and the user is asked.
/// </summary>
public class FomodPreset
{
    public List<FomodPresetStep> Steps { get; set; } = new();
}

public class FomodPresetStep
{
    public string Name { get; set; } = string.Empty;
    public List<FomodPresetGroup> Groups { get; set; } = new();
}

public class FomodPresetGroup
{
    public string Name { get; set; } = string.Empty;
    /// <summary>The selected options. None leaves the group with the installer's defaults.</summary>
    public List<FomodPresetOption> Options { get; set; } = new();
}

/// <param name="Index">Position of the option in its group.</param>
public record FomodPresetOption(int Index, string Name);
