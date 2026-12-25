using System;

namespace CatModManager.PluginSdk;

public enum DownloadState
{
    Queued,
    Running,
    WaitingForUser,
    Completed,
    Failed,
    Cancelled,
    Interrupted,
    Removed,
}

/// <summary>Why the file of an import is here and its mod is not in the game yet.</summary>
public enum ImportHold
{
    None,

    /// <summary>The installer has a question for the user.</summary>
    Answer,

    /// <summary>Other packages of the same mod are still to arrive.</summary>
    OtherPackages,
}

/// <summary>One entry of the download list, as it was when it was handed over.</summary>
public sealed record DownloadItem(long Id, long GameId, string Source, string Reference)
{
    /// <summary>The reference while the file has no name yet.</summary>
    public string Name { get; init; } = "";

    public string?       FileName { get; init; }
    public string?       Version  { get; init; }
    public string?       Group    { get; init; }
    public DownloadState State    { get; init; }

    /// <summary>0 to 100. Stays at 0 while the size is unknown.</summary>
    public double Progress { get; init; }

    /// <summary>Why it failed, or the page it waits on.</summary>
    public string? Message { get; init; }

    /// <summary>Set only once the file is complete.</summary>
    public string? FilePath { get; init; }

    public DateTime AddedAt { get; init; }

    /// <summary>An import waits for the file: CMM installs it, not the user.</summary>
    public bool ForImport { get; init; }

    public ImportHold Hold { get; init; }

    /// <summary>Where the user looks for the file of an import that no source can fetch, or null.</summary>
    public string? Page { get; init; }
}
