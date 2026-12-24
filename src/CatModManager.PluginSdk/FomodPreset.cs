using System.Collections.Generic;

using System.Text.Json;

namespace CatModManager.PluginSdk;

/// <summary>
/// The format of the FOMOD installer's choices, shared by the installer and whoever translates
/// choices from elsewhere. CMM never reads it. A step, a group and an option are found by
/// position when the name there agrees, else by name when only one has it. When one cannot be found
/// the user is asked, with the others already selected.
/// </summary>
public class FomodPreset
{
    public const string Installer = "fomod";

    public InstallerChoices ToChoices() => new(Installer, JsonSerializer.Serialize(this));

    /// <summary>Null when the text is not this format.</summary>
    public static FomodPreset? Parse(string data)
    {
        try { return JsonSerializer.Deserialize<FomodPreset>(data); }
        catch (JsonException) { return null; }
    }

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
    /// <summary>The selected options. None empties the group, where its type allows that.</summary>
    public List<FomodPresetOption> Options { get; set; } = new();
}

/// <param name="Index">Position of the option in its group.</param>
public record FomodPresetOption(int Index, string Name);
