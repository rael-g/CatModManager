using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Threading;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.Plugins;

/// <summary>The download service as plugins see it: its events arrive on the UI thread.</summary>
public sealed class DownloadsAdapter : IDownloads
{
    private readonly IDownloads _downloads;

    public DownloadsAdapter(IDownloads downloads)
    {
        _downloads = downloads;
        downloads.Changed += item => Raise(Changed, item);
        downloads.Completed += item => Raise(Completed, item);
        downloads.StateChanged += () =>
        {
            if (Dispatcher.UIThread.CheckAccess()) StateChanged?.Invoke();
            else Dispatcher.UIThread.Post(() => StateChanged?.Invoke());
        };
    }

    public event Action<DownloadItem>? Changed;
    public event Action<DownloadItem>? Completed;
    public event Action? StateChanged;

    public IReadOnlyList<DownloadItem> Items => _downloads.Items;
    public IReadOnlyList<IDownloadSource> Sources => _downloads.Sources;
    public bool IsPaused => _downloads.IsPaused;
    public bool RunsElsewhere => _downloads.RunsElsewhere;

    public Task Enqueue(IReadOnlyList<DownloadRequest> requests, long? gameId = null) =>
        _downloads.Enqueue(requests, gameId);

    public void Cancel(long itemId) => _downloads.Cancel(itemId);
    public void Retry(long itemId) => _downloads.Retry(itemId);
    public void Remove(long itemId) => _downloads.Remove(itemId);
    public Task Install(long itemId) => _downloads.Install(itemId);
    public Task<bool> SupplyAsync(long itemId, string file) => _downloads.SupplyAsync(itemId, file);
    public Task ReceiveLink(string uri) => _downloads.ReceiveLink(uri);
    public Task Adopt(IReadOnlyList<AdoptedDownload> files) => _downloads.Adopt(files);
    public void Pause() => _downloads.Pause();
    public void Resume() => _downloads.Resume();
    public void CancelBatch() => _downloads.CancelBatch();

    private static void Raise(Action<DownloadItem>? changed, DownloadItem item)
    {
        if (changed is null) return;

        if (Dispatcher.UIThread.CheckAccess()) changed(item);
        else Dispatcher.UIThread.Post(() => changed(item));
    }
}
