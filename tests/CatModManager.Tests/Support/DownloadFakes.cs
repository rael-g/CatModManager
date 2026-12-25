using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.Downloads;
using CatModManager.PluginSdk;
using NSubstitute;

namespace CatModManager.Tests.Support;

/// <summary>A source whose links read <c>scheme://reference?grant</c>.</summary>
public sealed class FakeSource(string id = "fake") : IDownloadSource
{
    public string Id => id;
    public string DisplayName => "Fake " + id;
    public IReadOnlyList<string> LinkSchemes => [id];

    public List<DownloadRequest> Resolved { get; } = [];

    public Func<DownloadRequest, Task<DownloadAnswer>> Answer { get; set; } =
        _ => Task.FromResult<DownloadAnswer>(new DownloadAnswer.Refused("no"));

    public Func<string, ManagedGame, bool?> For { get; set; } = (_, _) => true;

    public Func<string, ManagedGame, bool?> ListFor { get; set; } = (_, _) => null;

    public bool? IsListFor(string domain, ManagedGame game) => ListFor(domain, game);

    public string? Folder { get; set; }

    public DownloadRequest? Read(string link)
    {
        if (!link.StartsWith(id + "://", StringComparison.Ordinal)) return null;

        var parts = link[(id.Length + 3)..].Split('?', 2);
        return new DownloadRequest(id, parts[0]) { Grant = parts.Length > 1 ? parts[1] : null };
    }

    public bool? IsFor(string reference, ManagedGame game) => For(reference, game);

    public CancellationToken LastCancellation { get; private set; }

    public Task<DownloadAnswer> ResolveAsync(DownloadRequest request, CancellationToken cancellation)
    {
        LastCancellation = cancellation;
        lock (Resolved) Resolved.Add(request);
        return Answer(request);
    }

    public string? InstalledFolder(string reference) => Folder;

    public object? CreateStatusView() => null;

    /// <summary>The hashes asked about.</summary>
    public List<string> Asked { get; } = [];

    public Func<string, ManagedGame, Task<IReadOnlyList<RecognisedFile>>> Recognises { get; set; } =
        (_, _) => Task.FromResult<IReadOnlyList<RecognisedFile>>([]);

    public Task<IReadOnlyList<RecognisedFile>> RecogniseAsync(
        string md5, ManagedGame game, CancellationToken cancellation)
    {
        lock (Asked) Asked.Add(md5);
        return Recognises(md5, game);
    }

    public void Always(DownloadAnswer answer) => Answer = _ => Task.FromResult(answer);

    public void NeedsUser() => Answer = r => Task.FromResult<DownloadAnswer>(r.Grant == null
        ? new DownloadAnswer.NeedsUser("https://example.test/" + r.Reference)
        : new DownloadAnswer.Refused("granted"));
}

public sealed class FakeDownloadHost : IDownloadHost
{
    public long? OpenGameId { get; set; }
    public List<string> Pages { get; } = [];
    public List<string> Told { get; } = [];
    public List<InstallRequest> Installed { get; } = [];

    public string? OpenPage(string url)
    {
        lock (Pages) Pages.Add(url);
        return null;
    }

    public void Tell(string message) => Told.Add(message);

    public Task Install(InstallRequest request)
    {
        Installed.Add(request);
        return Task.CompletedTask;
    }
}

public sealed class UncontestedLock : IDownloadLock
{
    public bool TryTake() => true;

    public void Release() { }
}

public sealed class MemoryDownloadStore : IDownloadStore
{
    private long _next = 1;

    public Dictionary<long, DownloadRecord> Records { get; } = [];

    public IReadOnlyList<DownloadRecord> Load() => Records.Values.OrderBy(r => r.Position).Select(Copy).ToList();

    public void Save(DownloadRecord record)
    {
        if (record.Id == 0) record.Id = _next++;
        Records[record.Id] = Copy(record);
    }

    public void Delete(long id) => Records.Remove(id);

    private static DownloadRecord Copy(DownloadRecord record) =>
        JsonSerializer.Deserialize<DownloadRecord>(JsonSerializer.Serialize(record))!;
}

public static class DownloadFakes
{
    /// <summary>Game definitions whose id is also their domain.</summary>
    public static IGameSupportService Supports()
    {
        var supports = Substitute.For<IGameSupportService>();
        supports.GetSupportById(default).ReturnsForAnyArgs(call =>
        {
            var support = Substitute.For<IGameSupport>();
            support.NexusDomain.Returns(call.Arg<string?>());
            return support;
        });
        return supports;
    }

    public static long Add(this IGameService games, string name, string downloads = "") => games
        .SaveGameAsync(new Game { DisplayName = name, GameSupportId = name, DownloadsFolderPath = downloads })
        .Result;

    /// <summary>Completes once an item with this reference is in the state.</summary>
    public static Task<DownloadItem> Reaches(this DownloadService downloads, string reference, DownloadState state)
    {
        var reached = new TaskCompletionSource<DownloadItem>(TaskCreationOptions.RunContinuationsAsynchronously);

        bool Matches(DownloadItem item) => item.Reference == reference && item.State == state;
        downloads.Changed += item => { if (Matches(item)) reached.TrySetResult(item); };
        if (downloads.Items.FirstOrDefault(Matches) is { } now) reached.TrySetResult(now);

        return reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    public static DownloadItem Item(this DownloadService downloads, string reference) =>
        downloads.Items.Single(i => i.Reference == reference);
}
