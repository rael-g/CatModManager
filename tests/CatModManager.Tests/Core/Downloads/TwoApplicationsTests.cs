using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.Core.Services.Downloads;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CatModManager.Tests.Core.Downloads;

[Integration]
public sealed class TwoApplicationsTests : IDisposable
{
    private readonly TempPathService _paths = new();
    private readonly LocalServer _server = new();
    private readonly HttpClient _http = new();
    private readonly FakeGameService _games = new();
    private readonly FakeSource _source = new();
    private readonly SqliteDownloadStore _store;
    private readonly string _folder;

    public TwoApplicationsTests()
    {
        _folder = Path.Combine(_paths.BaseDataPath, "game", "downloads");
        var database = new AppDatabase(_paths);
        _store = new SqliteDownloadStore(database);
        new SqliteGameService(database).SaveGameAsync(new() { DisplayName = "game" }).Wait();
        _games.Add("game", _folder);
        _source.Answer = r => Task.FromResult<DownloadAnswer>(
            new DownloadAnswer.Ready(_server.Url(r.Reference), r.Reference + ".zip"));
    }

    private DownloadService Start(FakeDownloadHost host, IClock clock)
    {
        var service = new DownloadService(_store, new FolderDownloadLock(_paths.BaseDataPath), _games,
            DownloadFakes.Supports(), [_source], host, new MockLogService(), clock, new FileTransfer(_http));
        service.GamesLoaded();
        return service;
    }

    [Fact]
    public async Task TheSecondChangesNothingAndTakesOverWhenTheFirstCloses()
    {
        var first = Start(new FakeDownloadHost(), new SystemClock());
        var halfWritten = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        first.Changed += item => { if (item.Progress > 0) halfWritten.TrySetResult(); };
        await first.Enqueue([new DownloadRequest("fake", "a")]);
        await halfWritten.Task;

        var host = new FakeDownloadHost();
        var clock = new ManualClock();
        var second = Start(host, clock);
        await second.Enqueue([new DownloadRequest("fake", "b")]);
        await second.ReceiveLink("fake://c");
        second.Cancel(first.Item("a").Id);
        second.Remove(first.Item("a").Id);

        Assert.Equal(DownloadState.Running, Assert.Single(second.Items).State);
        Assert.Single(Directory.GetFiles(_folder, "*.part"));
        Assert.All(host.Told, message => Assert.Contains("already open", message));
        Assert.Equal(4, host.Told.Count);
        Assert.Equal((false, true), (first.RunsElsewhere, second.RunsElsewhere));
        var taken = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        second.StateChanged += () => { if (!second.RunsElsewhere) taken.TrySetResult(); };

        await first.Shutdown();
        clock.Tick();
        await taken.Task.WaitAsync(TimeSpan.FromSeconds(10));

        _server.At("a").Release();
        second.Retry(second.Item("a").Id);
        await second.WhenIdle();

        Assert.Equal(DownloadState.Completed, second.Item("a").State);
        await second.Shutdown();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _server.Dispose();
        _http.Dispose();
        _paths.Dispose();
    }

    private sealed class ManualClock : IClock
    {
        private readonly TaskCompletionSource _tick = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public DateTime UtcNow => DateTime.UnixEpoch;

        public Task Delay(TimeSpan duration, CancellationToken ct = default) => _tick.Task.WaitAsync(ct);

        public void Tick() => _tick.TrySetResult();
    }
}
