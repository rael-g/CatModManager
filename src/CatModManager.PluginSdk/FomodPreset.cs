using System.Collections.Generic;

namespace CatModManager.PluginSdk;

/// <summary>
/// Choices of a FOMOD installer made ahead of time. A step, a group and an option are found by
/// position when the name there agrees, else by name when only one has it. When one cannot be found
/// the user is asked, with the others already selected.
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
