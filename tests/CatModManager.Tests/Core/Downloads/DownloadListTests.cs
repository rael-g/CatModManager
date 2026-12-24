using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.Core.Services.Downloads;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Downloads;

public class DownloadListTests
{
    private readonly FakeGameService _games = new();
    private readonly FakeSource _source = new();
    private readonly List<IDownloadSource> _sources = [];
    private readonly FakeDownloadHost _host = new();
    private readonly MemoryDownloadStore _store = new();
    private readonly MockLogService _log = new();

    public DownloadListTests() => _sources.Add(_source);

    private DownloadService Service(bool loaded = true)
    {
        var service = new DownloadService(_store, new UncontestedLock(), _games, DownloadFakes.Supports(), _sources, _host, _log,
            new SystemClock(), new FileTransfer(new HttpClient()));
        if (loaded) service.GamesLoaded();
        return service;
    }

    private static DownloadRequest Request(string reference, string source = "fake") => new(source, reference);

    private async Task Asked(DownloadService service, params string[] references)
    {
        await service.Enqueue(references.Select(r => Request(r)).ToList());
        await service.WhenIdle();
    }

    [Fact]
    public async Task ALinkBeforeTheGamesAreLoadedWaitsForThem()
    {
        var service = Service(loaded: false);
        var link = service.ReceiveLink("fake://1");
        Assert.False(link.IsCompleted);
        Assert.Empty(service.Items);

        _host.OpenGameId = _games.Add("open");
        service.GamesLoaded();
        await link;

        Assert.Equal(_host.OpenGameId, service.Item("1").GameId);
    }

    [Fact]
    public async Task AnOldListHandedOverBeforeTheGamesAreLoadedWaitsForThem()
    {
        var service = Service(loaded: false);
        var adoption = service.Adopt([new AdoptedDownload(Request("1"), null)]);
        await service.Enqueue([], gameId: 0);
        Assert.False(adoption.IsCompleted);

        _games.Add("game");
        _source.For = (_, _) => true;
        service.GamesLoaded();
        await adoption;

        Assert.Single(service.Items);
    }

    [Fact]
    public void PausingResumingAndCancellingTheBatchSayThatTheStateChanged()
    {
        var service = Service();
        var states = new List<bool>();
        service.StateChanged += () => states.Add(service.IsPaused);

        service.Pause();
        service.Resume();
        service.Pause();
        service.CancelBatch();

        Assert.Equal([true, false, true, false], states);
    }

    [Fact]
    public async Task ARepeatedLinkStartsAnEndedItemAgainInItsPlaceAndLeavesAQueuedOneAlone()
    {
        _games.Add("game");
        var service = Service();
        await Asked(service, "1", "2");
        service.Pause();
        await Asked(service, "1");
        await Asked(service, "1");

        Assert.Equal(DownloadState.Queued, service.Item("1").State);
        Assert.Equal(2, _source.Resolved.Count);

        await service.ReceiveLink("fake://2");
        await service.WhenIdle();

        Assert.Equal(["1", "2"], service.Items.Select(i => i.Reference));
        Assert.Equal(3, _source.Resolved.Count);
    }

    [Fact]
    public async Task ALinkNobodyReadsIsToldWithoutItsGrant()
    {
        var service = Service();

        await service.ReceiveLink("other://file?secret");

        Assert.Contains("other://", Assert.Single(_host.Told));
        Assert.DoesNotContain("secret", _host.Told[0]);
        Assert.Empty(service.Items);
    }

    [Theory]
    [InlineData("open", "open", "open")]
    [InlineData("open", "closed", "closed")]
    [InlineData("open", null, "open")]
    [InlineData(null, "closed", "closed")]
    public async Task TheGameOfALinkFollowsTheFiles(string? open, string? isFor, string expected)
    {
        var ids = new Dictionary<string, long> { ["closed"] = _games.Add("closed"), ["open"] = _games.Add("open") };
        _host.OpenGameId = open == null ? null : ids[open];
        _source.For = (_, game) => isFor == null ? null : game.NexusDomain == isFor;

        await Service().ReceiveLink("fake://1");

        Assert.Equal(ids[expected], Assert.Single(_store.Records.Values).GameId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFileForAGameThatIsNotInCmmIsNotDownloaded(bool anyGame)
    {
        if (anyGame) _host.OpenGameId = _games.Add("game");
        _source.For = (_, _) => anyGame ? false : null;
        var service = Service();

        await service.ReceiveLink("fake://1");

        Assert.Contains("not in CMM", Assert.Single(_host.Told));
        Assert.Empty(service.Items);
    }

    [Fact]
    public async Task ABatchThatNeedsTheUserOpensOnePageAtATimeInOrder()
    {
        _host.OpenGameId = _games.Add("game");
        _source.NeedsUser();
        var service = Service();

        await Asked(service, "1", "2", "3");
        Assert.Equal(["https://example.test/1"], _host.Pages);
        Assert.Equal(DownloadState.Queued, service.Item("2").State);

        await service.ReceiveLink("fake://1?key");
        await service.WhenIdle();

        Assert.Equal(["https://example.test/1", "https://example.test/2"], _host.Pages);
        Assert.Equal("key", _source.Resolved.Single(r => r.Grant != null).Grant);
        Assert.Equal(DownloadState.WaitingForUser, service.Item("2").State);
    }

    [Fact]
    public async Task RetryOnAWaitingItemOpensItsPageAgain()
    {
        _games.Add("game");
        _source.NeedsUser();
        var service = Service();
        await Asked(service, "1");

        service.Retry(service.Item("1").Id);
        await service.WhenIdle();

        Assert.Equal(["https://example.test/1", "https://example.test/1"], _host.Pages);
        Assert.Equal(DownloadState.WaitingForUser, service.Item("1").State);
    }

    [Fact]
    public async Task CancellingTheItemWhosePageIsOpenOpensTheNext()
    {
        _games.Add("game");
        _source.NeedsUser();
        var service = Service();
        await Asked(service, "1", "2");

        service.Cancel(service.Item("1").Id);
        await service.WhenIdle();

        Assert.Equal(DownloadState.Cancelled, service.Item("1").State);
        Assert.Equal(DownloadState.WaitingForUser, service.Item("2").State);
    }

    [Fact]
    public async Task APausedBatchOpensNothingUntilResumed()
    {
        _games.Add("game");
        _source.NeedsUser();
        var service = Service();
        await Asked(service, "1", "2");

        service.Pause();
        service.Cancel(service.Item("1").Id);
        await service.WhenIdle();
        Assert.Single(_host.Pages);

        service.Resume();
        await service.WhenIdle();
        Assert.Equal(2, _host.Pages.Count);
    }

    [Fact]
    public async Task ACancelledBatchLeavesNothingWaiting()
    {
        _games.Add("game");
        _source.NeedsUser();
        var service = Service();
        await Asked(service, "1", "2");

        service.CancelBatch();
        await service.WhenIdle();

        Assert.All(service.Items, i => Assert.Equal(DownloadState.Cancelled, i.State));
        Assert.Single(_host.Pages);
    }

    [Fact]
    public async Task ALinkWithAnotherReferenceIsAnOrdinaryDownload()
    {
        _host.OpenGameId = _games.Add("game");
        _source.NeedsUser();
        var service = Service();
        await Asked(service, "1");

        await service.ReceiveLink("fake://9?key");
        await service.WhenIdle();

        Assert.Equal("granted", service.Item("9").Message);
        Assert.Equal(DownloadState.WaitingForUser, service.Item("1").State);
    }

    [Fact]
    public async Task AnExpansionReplacesTheItemAndKeepsTheOrder()
    {
        _games.Add("game");
        _source.Answer = r => Task.FromResult<DownloadAnswer>(r.Reference == "collection"
            ? new DownloadAnswer.Expands([Request("a"), Request("b", "missing"), Request("c")])
            : new DownloadAnswer.Refused("no"));
        var service = Service();
        service.Pause();
        await Asked(service, "first", "collection", "last");

        service.Resume();
        await service.WhenIdle();

        Assert.Equal(["first", "a", "b", "c", "last"], service.Items.Select(i => i.Reference));
        Assert.Equal(["first", "a", "b", "c", "last"],
            _store.Records.Values.OrderBy(r => r.Position).Select(r => r.Reference));
        Assert.Contains("'missing'", service.Item("b").Message);
        Assert.Equal(DownloadState.Failed, service.Item("b").State);
    }

    [Theory]
    [InlineData("Game.exe", "cannot import a list of mods yet")]
    [InlineData("", "which game it is for")]
    public async Task ARecipeFromASourceIsHeldToTheRulesOfAFile(string executable, string said)
    {
        _games.Add("game");
        var recipe = new Recipe { Game = new RecipeGame(null, executable) };
        _source.Answer = _ => Task.FromResult<DownloadAnswer>(new DownloadAnswer.WithRecipe(recipe, []));
        var service = Service();

        await Asked(service, "list");
        await service.WhenIdle();

        Assert.Equal(DownloadState.Failed, service.Item("list").State);
        Assert.Contains(said, service.Item("list").Message);
    }

    [Fact]
    public async Task ASourceMissingAtTheNextStartKeepsItsItemsAndIsNamedOnRetry()
    {
        _games.Add("game");
        await Asked(Service(), "1");
        _sources.Clear();
        var service = Service();

        service.Retry(service.Item("1").Id);
        await service.WhenIdle();

        Assert.Contains("'fake'", service.Item("1").Message);
    }

    [Fact]
    public async Task AGrantReachesNeitherTheStoreNorTheLog()
    {
        _host.OpenGameId = _games.Add("game");
        _source.Answer = r => throw new InvalidOperationException("bad key " + r.Grant);
        var lines = new List<string>();
        _log.OnLog += entry => lines.Add(entry.Text);
        var service = Service();

        await service.ReceiveLink("fake://1?secret123");
        await service.WhenIdle();

        var record = Assert.Single(_store.Records.Values);
        Assert.Equal("bad key ...", record.Message);
        Assert.NotEmpty(lines);
        Assert.DoesNotContain(lines, l => l.Contains("secret123"));
        Assert.DoesNotContain("secret123", _source.Resolved[0].ToString());
    }

    [Fact]
    public async Task CancellingAnItemCancelsItsResolve()
    {
        _games.Add("game");
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _source.Answer = _ =>
        {
            asked.SetResult();
            return new TaskCompletionSource<DownloadAnswer>().Task;
        };
        var service = Service();
        await service.Enqueue([Request("1")]);
        await asked.Task;

        service.Cancel(service.Item("1").Id);
        await service.WhenIdle();

        Assert.True(_source.LastCancellation.IsCancellationRequested);
    }

    [Fact]
    public async Task RemovingAnItemTakesItOffTheList()
    {
        _games.Add("game");
        var service = Service();
        await Asked(service, "1");
        var removed = service.Reaches("1", DownloadState.Removed);

        service.Remove(service.Item("1").Id);

        await removed;
        Assert.Empty(service.Items);
        Assert.Empty(_store.Records);
    }

    [Fact]
    public async Task WhatBelongsToNoGameIsNotAdopted()
    {
        _games.Add("game");
        _source.For = (reference, _) => reference == "1";
        var service = Service();
        var files = new[] { new AdoptedDownload(Request("1"), null), new AdoptedDownload(Request("2"), null) };

        await service.Adopt(files);
        await service.Adopt(files);

        Assert.Equal(DownloadState.Interrupted, Assert.Single(service.Items).State);
    }
}
