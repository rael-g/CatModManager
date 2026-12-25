using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CatModManager.PluginSdk;

/// <summary>A file a plugin already had on disk, or had listed.</summary>
public sealed record AdoptedDownload(DownloadRequest Request, string? FilePath);

/// <summary>The downloads of every game.</summary>
[ImplementedBy(ImplementedBy.Cmm)]
public interface IDownloads
{
    IReadOnlyList<DownloadItem> Items { get; }

    /// <summary>The registered sources.</summary>
    IReadOnlyList<IDownloadSource> Sources { get; }

    /// <summary>Raised on the UI thread. A removed item arrives as <see cref="DownloadState.Removed"/>.</summary>
    event Action<DownloadItem>? Changed;

    /// <summary>Raised on the UI thread when a file is complete.</summary>
    event Action<DownloadItem>? Completed;

    /// <param name="gameId">Null lets CMM choose the game by the files.</param>
    Task Enqueue(IReadOnlyList<DownloadRequest> requests, long? gameId = null);

    void Cancel(long itemId);

    /// <summary>
    /// Starts again a failed, cancelled or interrupted item, and opens again the page of a waiting one.
    /// </summary>
    void Retry(long itemId);

    /// <summary>Takes the item off the list and leaves the file on disk.</summary>
    void Remove(long itemId);

    /// <summary>Installs a completed item.</summary>
    Task Install(long itemId);

    /// <summary>Takes the file the user chose for an item that an import waits for.</summary>
    /// <returns>False when it is not that file; the item says so.</returns>
    Task<bool> SupplyAsync(long itemId, string file) => Task.FromResult(false);

    Task ReceiveLink(string uri);

    Task Adopt(IReadOnlyList<AdoptedDownload> files);

    bool IsPaused { get; }

    /// <summary>Another CMM on the same data runs the downloads, and this one only lists them.</summary>
    bool RunsElsewhere { get; }

    /// <summary>
    /// Raised on the UI thread when <see cref="IsPaused"/> or <see cref="RunsElsewhere"/> changes, and
    /// when the list of the other CMM may have.
    /// </summary>
    event Action? StateChanged;

    /// <summary>Keeps queued items from starting. What runs or waits for the user goes on.</summary>
    void Pause();

    void Resume();

    /// <summary>Cancels what is queued or waiting for the user.</summary>
    void CancelBatch();
}
