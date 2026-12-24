namespace CatModManager.PluginSdk;

/// <summary>Everything one install needs, travelling together.</summary>
/// <param name="Path">The archive or folder to install.</param>
public sealed record InstallRequest(string Path)
{
    /// <summary>Null lets CMM ask the download list.</summary>
    public ModOrigin? Origin { get; init; }

    /// <summary>Reaches only the installer it names.</summary>
    public InstallerChoices? Choices { get; init; }

    /// <summary>The folder of the mod to update. Null makes a new mod.</summary>
    public string? FolderToUpdate { get; init; }

    /// <summary>Suggested to the user, who can type over it.</summary>
    public string? Name { get; init; }

    public string? Version { get; init; }
    public string? Group   { get; init; }
}
