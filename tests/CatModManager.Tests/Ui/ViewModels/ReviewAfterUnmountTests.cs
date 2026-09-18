using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.Ui.ViewModels;
using CatModManager.VirtualFileSystem;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// What happens between the unmount finishing and the user being asked about the game folder.
///
/// Every piece of this works on its own; the wiring is what silently does nothing when it is wrong,
/// and nobody notices, because doing nothing is also what a settled setup looks like.
/// </summary>
public class ReviewAfterUnmountTests
{
    private readonly IVfsOrchestrationService _orchestrator = Substitute.For<IVfsOrchestrationService>();
    private readonly List<OverwriteReviewRequest> _asked = [];

    private VfsLifecycleCoordinator Coordinator(long gameId = 7)
    {
        var coordinator = new VfsLifecycleCoordinator(
            _orchestrator,
            Substitute.For<ILogService>(),
            () => new GameConfigViewModel(Substitute.For<IGameSupportService>(),
                                          Substitute.For<IGameDiscoveryService>(),
                                          Substitute.For<ILogService>()),
            () => new ModListViewModel(),
            () => { },
            Substitute.For<IFileDecisionMemory>(),
            () => gameId,
            () => "/profiles/Default/overwrite",
            () => "Default");

        _orchestrator.MountedOwners.Returns([(MountOwner?)new MountOwner(gameId, "Default")]);
        coordinator.ReviewAppearedFiles = r => { _asked.Add(r); return Task.CompletedTask; };
        return coordinator;
    }

    private void Unmounts(params MountAftermath[] pending)
    {
        _orchestrator.UnmountAsync(Arg.Any<MountOwner?>()).Returns(Task.FromResult(OperationResult.Success()));
        _orchestrator.PendingReview.Returns(pending);
    }

    /// <summary>
    /// Capturing makes a folder on disk and a row in the database, and the mods list is built from
    /// neither. The capture folder existed, held the files, and stayed invisible until the user
    /// thought to rescan the mods folder by hand — a mod the app made and did not mention.
    /// </summary>
    [Fact]
    public async Task TheModsListIsToldToLookAgainWhenSomethingWasCaptured()
    {
        Unmounts();
        _orchestrator.ApplyPendingAsync(Arg.Any<long>(), Arg.Any<IReadOnlyDictionary<string, CaptureTarget>?>())
                     .Returns(Task.FromResult(3));

        int rescans = 0;
        var coordinator = Coordinator();
        coordinator.ModsChangedOnDisk = _ => { rescans++; return Task.CompletedTask; };

        await coordinator.ToggleMountInternal();

        Assert.Equal(1, rescans);
    }

    /// <summary>
    /// A settled setup asks nothing: every file that appears is already decided, so the unmount
    /// captures them itself and nothing is ever pending. Counting only what the review captured read
    /// that as "nothing happened", and the folder the unmount had just filled stayed off the screen
    /// until the user switched profiles.
    /// </summary>
    [Fact]
    public async Task TheUnmountCapturingOnItsOwnAlsoCountsAsSomethingHappening()
    {
        Unmounts();
        _orchestrator.CapturedWhileUnmounting.Returns(47);
        _orchestrator.ApplyPendingAsync(Arg.Any<long>(), Arg.Any<IReadOnlyDictionary<string, CaptureTarget>?>())
                     .Returns(Task.FromResult(0));

        int rescans = 0;
        var coordinator = Coordinator();
        coordinator.ModsChangedOnDisk = _ => { rescans++; return Task.CompletedTask; };

        await coordinator.ToggleMountInternal();

        Assert.Equal(1, rescans);
    }

    /// <summary>
    /// Rescanning walks the whole mods folder. Doing it after every unmount charges hundreds of mods
    /// for a review that decided nothing.
    /// </summary>
    [Fact]
    public async Task TheModsListIsLeftAloneWhenNothingWasCaptured()
    {
        Unmounts();
        _orchestrator.ApplyPendingAsync(Arg.Any<long>(), Arg.Any<IReadOnlyDictionary<string, CaptureTarget>?>())
                     .Returns(Task.FromResult(0));

        int rescans = 0;
        var coordinator = Coordinator();
        coordinator.ModsChangedOnDisk = _ => { rescans++; return Task.CompletedTask; };

        await coordinator.ToggleMountInternal();

        Assert.Equal(0, rescans);
    }

    [Fact]
    public async Task WhatHasNoAnswerIsPutInFrontOfTheUser()
    {
        Unmounts(new MountAftermath("/games/skyrim", [new AppearedFile("d3d11.log", 412)], 2));

        await Coordinator().ToggleMountInternal();

        var asked = Assert.Single(_asked);
        Assert.Equal("/games/skyrim", asked.MountPoint);
        Assert.Equal(7, asked.GameId);
        Assert.Equal(2, asked.RewrittenGameFiles);
        Assert.Equal("d3d11.log", Assert.Single(asked.Appeared).RelPath);
    }

    /// <summary>
    /// The answers just given are worth nothing until something acts on them, and the dialog only
    /// writes them down.
    /// </summary>
    [Fact]
    public async Task TheAnswersAreActedOnAsSoonAsTheyAreGiven()
    {
        Unmounts(new MountAftermath("/games/skyrim", [new AppearedFile("d3d11.log", 412)], 0));

        await Coordinator().ToggleMountInternal();

        await _orchestrator.Received().ApplyPendingAsync(7, Arg.Any<IReadOnlyDictionary<string, CaptureTarget>?>());
    }

    /// <summary>
    /// The settled setup: everything that turned up already had an answer, so nothing interrupts.
    /// This is the state the feature exists to reach, not an edge case.
    /// </summary>
    [Fact]
    public async Task NothingLeftToAskAsksNothing()
    {
        Unmounts();

        await Coordinator().ToggleMountInternal();

        Assert.Empty(_asked);
    }

    /// <summary>
    /// Decisions are the game's. Without one there is nothing to consult and nothing to record
    /// against, so asking would be collecting answers with nowhere to put them.
    /// </summary>
    [Fact]
    public async Task NoGameMeansNoQuestion()
    {
        Unmounts(new MountAftermath("/games/skyrim", [new AppearedFile("d3d11.log", 412)], 0));

        await Coordinator(gameId: 0).ToggleMountInternal();

        Assert.Empty(_asked);
        await _orchestrator.DidNotReceive().ApplyPendingAsync(
            Arg.Any<long>(), Arg.Any<IReadOnlyDictionary<string, CaptureTarget>?>());
    }
}
