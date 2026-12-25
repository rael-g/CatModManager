using System.Collections.Generic;

namespace CatModManager.Core.Plugins;

public enum PluginRemoval
{
    None,
    KeepData,
    DeleteData,
}

/// <summary>What is kept about an installed plugin.</summary>
/// <param name="Version">The installed version, the one to load from the next start on.</param>
public sealed record PluginRecord(string Id, string Version)
{
    /// <summary>The last version that loaded, or null when none has.</summary>
    public string? Proven { get; init; }

    /// <summary>The owners its source named, or null when it was installed from a file.</summary>
    public IReadOnlyList<string>? Owners { get; init; }

    public bool Off { get; init; }

    public PluginRemoval Removal { get; init; }

    /// <summary>The data copied before an update is to be put back.</summary>
    public bool PutBack { get; init; }

    /// <summary>The version CMM died while loading, skipped until tried again.</summary>
    public string? Died { get; init; }

    /// <summary>The version an update failed with, and why.</summary>
    public string? FailedVersion { get; init; }

    public string? FailedReason { get; init; }

    public bool IsUpdating => Proven != null && Proven != Version;
}
