using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.PluginSdk;

namespace CatModManager.Tests.Support;

/// <summary>A download list a test fills and changes by hand, which records what it is asked.</summary>
public sealed class FakeDownloads : IDownloads
{
    private readonly List<DownloadItem> _items = [];

    public IReadOnlyList<DownloadItem> Items => _items.ToList();
    public List<IDownloadSource> SourceList { get; } = [];
    public IReadOnlyList<IDownloadSource> Sources => SourceList;
    public List<string> Asked { get; } = [];
    public bool IsPaused { get; private set; }
    public bool RunsElsewhere { get; set; }

    public event Action<DownloadItem>? Changed;
    public event Action<DownloadItem>? Completed { add { } remove { } }
    public event Action? StateChanged;

    public DownloadItem Add(long id, DownloadState state, long gameId = 1, double progress = 0,
        string? message = null, string? name = null)
    {
        var item = new DownloadItem(id, gameId, "picture", $"file/{id}")
        {
            Name = name ?? $"Mod {id}",
            FileName = $"mod-{id}.zip",
            Version = "1.0",
            State = state,
            Progress = progress,
            Message = message,
            AddedAt = DateTime.UnixEpoch.AddMinutes(id),
        };
        _items.Add(item);
        Changed?.Invoke(item);
        return item;
    }

    public void Change(DownloadItem item)
    {
        var index = _items.FindIndex(i => i.Id == item.Id);
        if (item.State == DownloadState.Removed) _items.RemoveAt(index);
        else _items[index] = item;
        Changed?.Invoke(item);
    }

    public Task Enqueue(IReadOnlyList<DownloadRequest> requests, long? gameId = null) => Task.CompletedTask;
    public void Cancel(long itemId) => Asked.Add($"cancel {itemId}");
    public void Retry(long itemId) => Asked.Add($"retry {itemId}");
    public void Remove(long itemId) => Asked.Add($"remove {itemId}");

    public Task Install(long itemId)
    {
        Asked.Add($"install {itemId}");
        return Task.CompletedTask;
    }

    public Task ReceiveLink(string uri) => Task.CompletedTask;
    public Task Adopt(IReadOnlyList<AdoptedDownload> files) => Task.CompletedTask;

    public void Pause()
    {
        IsPaused = true;
        StateChanged?.Invoke();
    }

    public void Resume()
    {
        IsPaused = false;
        StateChanged?.Invoke();
    }

    public void CancelBatch() => Asked.Add("cancel batch");
}
