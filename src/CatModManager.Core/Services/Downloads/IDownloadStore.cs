using System;
using System.Collections.Generic;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Services.Downloads;

/// <summary>What is kept of a download item.</summary>
public sealed class DownloadRecord
{
    /// <summary>Zero until first saved.</summary>
    public long Id { get; set; }

    public long          GameId    { get; set; }
    public long          Position  { get; set; }
    public string        Source    { get; set; } = "";
    public string        Reference { get; set; } = "";
    public string        Name      { get; set; } = "";
    public string?       Version   { get; set; }
    public string?       Group     { get; set; }

    /// <summary>Where the file goes. The file is there only when the item is complete.</summary>
    public string        FilePath  { get; set; } = "";

    public DownloadState State     { get; set; }
    public string?       Message   { get; set; }
    public ImportHold    Hold      { get; set; }
    public InstallerChoices? Choices { get; set; }
    public DateTime      AddedAt   { get; set; }

    /// <summary>The parts of imports waiting for this file.</summary>
    public List<ImportWant> Wants  { get; set; } = [];
}

/// <summary>A package of a mod of an import that waits for a file.</summary>
/// <param name="Mod">The position of the mod in the recipe.</param>
/// <param name="Part">Which of its packages.</param>
/// <param name="Page">Where the user looks for the file, or null.</param>
public sealed record ImportWant(long ImportId, int Mod, int Part, string? Page = null)
{
    public bool IsFor(ImportWant other) => ImportId == other.ImportId && Mod == other.Mod && Part == other.Part;
}

/// <summary>An item some import waits for.</summary>
/// <param name="FilePath">The file, when it is complete.</param>
public sealed record WantedItem(
    long Id, long GameId, DownloadState State, string? FilePath, IReadOnlyList<ImportWant> Wants);

public interface IDownloadStore
{
    /// <summary>Every item, in list order.</summary>
    IReadOnlyList<DownloadRecord> Load();

    /// <summary>Inserts or updates, assigning the id of a new record.</summary>
    void Save(DownloadRecord record);

    void Delete(long id);
}
