using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.Core.Services.Downloads;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Downloads;

public class DownloadImportTests
{
    private readonly FakeGameService _games = new();
    private readonly FakeSource _source = new();
    private readonly FakeDownloadHost _host = new();
    private readonly MemoryDownloadStore _store = new();
    private readonly long _game;

    public DownloadImportTests() => _game = _games.Add("game");

    private DownloadService Service()
    {
        var service = new DownloadService(_store, new UncontestedLock(), _games, DownloadFakes.Supports(), [_source],
            _host, new MockLogService(), new SystemClock(), new FileTransfer(new HttpClient()));
        service.GamesLoaded();
        return service;
    }

    private static DownloadRequest File(string reference, string source = "fake") => new(source, reference);

    private static ImportWant Want(long import, string? page = null) => new(import, 0, 0, page);

    [Fact]
    public async Task TwoWaitingForOnePackageAskTheSourceOnce()
    {
        var service = Service();
        service.Pause();

        service.Want(_game, File("a"), Want(1));
        service.Want(_game, File("a"), Want(2));
        service.Want(_game, File("a"), Want(2));
        service.Resume();
        await service.WhenIdle();

        Assert.Equal([Want(1), Want(2)], Assert.Single(service.Wanted).Wants);
        Assert.Single(_source.Resolved);
        Assert.True(service.Item("a").ForImport);
    }

    [Fact]
    public async Task AFileNoSourceHasWaitsForTheUserThroughRestartAndCancelAll()
    {
        var service = Service();
        service.Want(_game, File("x", ""), Want(1, "https://example.test/x"), "Get the blue one.");

        service.CancelBatch();
        await service.Shutdown();
        var item = Service().Item("x");

        Assert.Equal((DownloadState.WaitingForUser, "Get the blue one.", "https://example.test/x"),
                     (item.State, item.Message, item.Page));
    }

    [Fact]
    public void TheFileTheUserGivesIsAnnounced()
    {
        var service = Service();
        var arrived = 0;
        service.WantedArrived += () => arrived++;
        service.Want(_game, File("x", ""), Want(1));

        service.Supply(service.Item("x").Id, "/downloads/x.7z");

        Assert.Equal(1, arrived);
        Assert.Equal("/downloads/x.7z", Assert.Single(service.Wanted).FilePath);
    }

    [Fact]
    public async Task InstallingAWaitedFileAsksTheImportInstead()
    {
        var service = Service();
        var asked = new List<long>();
        service.AnswerRequested += asked.Add;
        service.Want(_game, File("a"), Want(1), file: "/downloads/a.7z");

        await service.Install(service.Item("a").Id);

        Assert.Equal([service.Item("a").Id], asked);
        Assert.Empty(_host.Installed);
        Assert.Empty(_host.Told);

        service.Settle(service.Item("a").Id, Want(1));

        Assert.False(service.Item("a").ForImport);
        Assert.Empty(service.Wanted);
    }

    [Fact]
    public void RemovingAnItemGivesUpOnWhatWaitedForIt()
    {
        var service = Service();
        var given = new List<ImportWant>();
        service.GivenUp += wants => given.AddRange(wants);
        service.Want(_game, File("x", ""), Want(1));

        service.Remove(service.Item("x").Id);

        Assert.Equal([Want(1)], given);
    }

    [Fact]
    public void DiscardingDropsOnlyWhatNothingElseWaitsFor()
    {
        var service = Service();
        service.Want(_game, File("alone", ""), Want(1));
        service.Want(_game, File("shared", ""), Want(1));
        service.Want(_game, File("shared", ""), Want(2));

        service.Discard(w => w.ImportId == 1);

        Assert.Equal("shared", Assert.Single(service.Items).Reference);
        Assert.Equal([Want(2)], Assert.Single(service.Wanted).Wants);
    }
}
