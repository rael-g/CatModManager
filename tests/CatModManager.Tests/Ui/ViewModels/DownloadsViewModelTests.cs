using System.Collections.Specialized;
using System.Linq;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

public class DownloadsViewModelTests
{
    private readonly IModManagerState _state = Substitute.For<IModManagerState>();
    private readonly FakeDownloads _downloads = new();

    public DownloadsViewModelTests() => Open(1);

    private void Open(long gameId) => _state.Games.Returns(
        [new ManagedGame(1, "One", gameId == 1), new ManagedGame(2, "Two", gameId == 2)]);

    private DownloadsViewModel Screen() => new(_state, _downloads, Substitute.For<IPluginLogger>());

    [Fact]
    public void WhatRunsOrWaitsComesFirstInQueueOrderThenTheRestNewestFirst()
    {
        _downloads.Add(1, DownloadState.Completed);
        _downloads.Add(2, DownloadState.Running);
        _downloads.Add(3, DownloadState.Failed);
        _downloads.Add(4, DownloadState.WaitingForUser);
        _downloads.Add(5, DownloadState.Queued);
        _downloads.Add(6, DownloadState.Queued, gameId: 2);

        Assert.Equal([2, 4, 5, 3, 1], Screen().Rows.Select(r => r.Id));
    }

    [Theory]
    [InlineData(DownloadState.Queued, "cancel")]
    [InlineData(DownloadState.Running, "cancel")]
    [InlineData(DownloadState.WaitingForUser, "page cancel")]
    [InlineData(DownloadState.Completed, "install remove")]
    [InlineData(DownloadState.Failed, "retry remove")]
    [InlineData(DownloadState.Cancelled, "retry remove")]
    [InlineData(DownloadState.Interrupted, "retry remove")]
    public void EachStateAllowsItsActions(DownloadState state, string expected)
    {
        _downloads.Add(1, state);

        var row = Assert.Single(Screen().Rows);

        Assert.Equal(expected, string.Join(' ', new[]
        {
            row.CanOpenPage ? "page" : null, row.CanInstall ? "install" : null, row.CanRetry ? "retry" : null,
            row.CanCancel ? "cancel" : null, row.CanRemove ? "remove" : null,
        }.Where(a => a != null)));
        Assert.NotEmpty(row.StateText);
    }

    [Fact]
    public void AFailedDownloadShowsWhy()
    {
        _downloads.Add(1, DownloadState.Failed, message: "No space left.");

        Assert.Equal("No space left.", Assert.Single(Screen().Rows).Failure);
    }

    [Fact]
    public void TheActionsReachTheDownloads()
    {
        _downloads.Add(1, DownloadState.WaitingForUser);
        var screen = Screen();

        screen.RetryCommand.Execute(screen.Rows[0]);
        screen.CancelCommand.Execute(screen.Rows[0]);
        screen.InstallCommand.Execute(screen.Rows[0]);
        screen.RemoveCommand.Execute(screen.Rows[0]);
        screen.CancelBatchCommand.Execute(null);

        Assert.Equal(["retry 1", "cancel 1", "install 1", "remove 1", "cancel batch"], _downloads.Asked);
    }

    [Fact]
    public void ProgressUpdatesItsRowAndLeavesTheListAlone()
    {
        var running = _downloads.Add(1, DownloadState.Running);
        for (var id = 2; id <= 300; id++) _downloads.Add(id, DownloadState.Queued);
        var screen = Screen();
        var row = screen.Rows[0];
        var changes = 0;
        screen.Rows.CollectionChanged += (_, _) => changes++;

        _downloads.Change(running with { Progress = 40 });

        Assert.Same(row, screen.Rows[0]);
        Assert.Equal((40, "Downloading, 40%", 0), (row.Progress, row.StateText, changes));
    }

    [Fact]
    public void AFinishedDownloadMovesItsRowDownWithoutRebuildingTheList()
    {
        var running = _downloads.Add(1, DownloadState.Running);
        _downloads.Add(2, DownloadState.Queued);
        var screen = Screen();
        var row = screen.Rows[0];
        var actions = new System.Collections.Generic.List<NotifyCollectionChangedAction>();
        screen.Rows.CollectionChanged += (_, e) => actions.Add(e.Action);

        _downloads.Change(running with { State = DownloadState.Completed });

        Assert.Same(row, screen.Rows[1]);
        Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, actions);
    }

    [Fact]
    public void ARemovedDownloadLeavesTheList()
    {
        var item = _downloads.Add(1, DownloadState.Completed);
        var screen = Screen();

        _downloads.Change(item with { State = DownloadState.Removed });

        Assert.Empty(screen.Rows);
        Assert.True(screen.IsEmpty);
    }

    [Fact]
    public void ChangingGameShowsItsDownloads()
    {
        _downloads.Add(1, DownloadState.Completed);
        _downloads.Add(2, DownloadState.Completed, gameId: 2);
        var screen = Screen();

        Open(2);
        _state.SessionChanged += Raise.Event<System.Action>();

        Assert.Equal(2, Assert.Single(screen.Rows).Id);
    }

    [Fact]
    public void TheBatchCountsWhatWaitsInEveryGameAndCanBePaused()
    {
        _downloads.Add(1, DownloadState.WaitingForUser);
        _downloads.Add(2, DownloadState.Queued, gameId: 2);
        var screen = Screen();
        Assert.Equal((true, "2 waiting, 1 of them in other games", "Pause"),
                     (screen.ShowBatch, screen.BatchText, screen.PauseText));

        screen.TogglePauseCommand.Execute(null);

        Assert.Equal(("2 waiting, 1 of them in other games. Paused.", "Resume"), (screen.BatchText, screen.PauseText));
    }

    [Fact]
    public void WithNothingWaitingThereIsNoBatch()
    {
        _downloads.Add(1, DownloadState.Running);

        Assert.False(Screen().ShowBatch);
    }

    [Fact]
    public void WhenAnotherCmmRunsTheDownloadsNoActionIsOffered()
    {
        _downloads.RunsElsewhere = true;
        _downloads.Add(1, DownloadState.Queued);
        _downloads.Add(2, DownloadState.Failed);
        var screen = Screen();

        Assert.True(screen.RunsElsewhere);
        Assert.False(screen.ShowBatch);
        Assert.All(screen.Rows, r =>
            Assert.False(r.CanCancel || r.CanOpenPage || r.CanInstall || r.CanRetry || r.CanRemove));
    }

    [Fact]
    public void AnEmptyListSaysHowToGetADownload()
    {
        Assert.Contains("download button", Screen().EmptyText);
    }

    [Fact]
    public void EachSourceShowsItsStatusOnce()
    {
        var view = new object();
        var source = Substitute.For<IDownloadSource>();
        source.CreateStatusView().Returns(view);
        _downloads.SourceList.Add(source);
        _downloads.SourceList.Add(Substitute.For<IDownloadSource>());
        var screen = Screen();

        Assert.Same(view, Assert.Single(screen.StatusViews));
        Assert.Same(screen.StatusViews, screen.StatusViews);
    }
}
