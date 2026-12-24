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
    public InstallerChoices? Choices { get; set; }
    public DateTime      AddedAt   { get; set; }
}

public interface IDownloadStore
{
    /// <summary>Every item, in list order.</summary>
    IReadOnlyList<DownloadRecord> Load();

    /// <summary>Inserts or updates, assigning the id of a new record.</summary>
    void Save(DownloadRecord record);

    void Delete(long id);
}
