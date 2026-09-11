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
            () => "/profiles/Default/overwrite");

        coordinator.IsVfsMounted = true;
        coordinator.ReviewAppearedFiles = r => { _asked.Add(r); return Task.CompletedTask; };
        return coordinator;
    }

    private void Unmounts(params MountAftermath[] pending)
    {
        _orchestrator.UnmountAsync().Returns(Task.FromResult(OperationResult.Success()));
        _orchestrator.PendingReview.Returns(pending);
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
