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
/// A mount has an owner, and only the owner's decision takes it down.
///
/// What this replaces counted one launch: a flag saying "this launch mounted", which made opening
/// tool A, opening tool B and closing A unmount while B was still running.
/// </summary>
public class MountOwnershipTests
{
    private readonly VfsLifecycleCoordinator _coordinator;
    private readonly IVfsOrchestrationService _orchestrator = Substitute.For<IVfsOrchestrationService>();

    public MountOwnershipTests()
    {
        var logService = Substitute.For<ILogService>();
        var gameConfig = new GameConfigViewModel(
            Substitute.For<IGameSupportService>(),
            Substitute.For<IGameDiscoveryService>(),
            logService)
        {
            ActiveGameSupport = Substitute.For<IGameSupport>(),
            BaseFolderPath    = "C:\\Game",
        };

        _orchestrator.MountAsync(Arg.Any<MountOptions>()).Returns(OperationResult.Success());
        _orchestrator.UnmountAsync(Arg.Any<MountOwner?>()).Returns(OperationResult.Success());

        _coordinator = new VfsLifecycleCoordinator(
            _orchestrator, logService, () => gameConfig, () => new ModListViewModel(), () => { });
    }

    [Fact]
    public async Task ALaunchThatPutTheMountUpTakesItDownAgain()
    {
        await _coordinator.HoldForLaunchAsync();
        Assert.True(_coordinator.IsVfsMounted);

        await _coordinator.ReleaseAfterLaunchAsync();

        Assert.False(_coordinator.IsVfsMounted);
        await _orchestrator.Received(1).UnmountAsync(Arg.Any<MountOwner?>());
    }

    /// <summary>
    /// The bug the counter exists for: two tools open, the first one closes, and the mount the
    /// second is still reading from comes out from under it.
    /// </summary>
    [Fact]
    public async Task TheFirstOfTwoToolsClosingLeavesTheMountForTheSecond()
    {
        await _coordinator.HoldForLaunchAsync();
        await _coordinator.HoldForLaunchAsync();

        await _coordinator.ReleaseAfterLaunchAsync();

        Assert.True(_coordinator.IsVfsMounted);
        await _orchestrator.DidNotReceive().UnmountAsync(Arg.Any<MountOwner?>());

        await _coordinator.ReleaseAfterLaunchAsync();

        Assert.False(_coordinator.IsVfsMounted);
    }

    /// <summary>A mount you made yourself is a decision of yours; a launch ending does not revoke it.</summary>
    [Fact]
    public async Task ALaunchEndingNeverTakesDownTheUsersMount()
    {
        await _coordinator.ToggleMountInternal();
        await _coordinator.HoldForLaunchAsync();

        await _coordinator.ReleaseAfterLaunchAsync();

        Assert.True(_coordinator.IsVfsMounted);
        await _orchestrator.DidNotReceive().UnmountAsync(Arg.Any<MountOwner?>());
    }

    /// <summary>Unmount is the last word, whatever the count says.</summary>
    [Fact]
    public async Task TheButtonEndsEveryHoldAtOnce()
    {
        await _coordinator.HoldForLaunchAsync();
        await _coordinator.HoldForLaunchAsync();

        await _coordinator.ToggleMountInternal();
        Assert.False(_coordinator.IsVfsMounted);

        // The tools close afterwards, and find nothing of theirs left to give up.
        await _coordinator.ReleaseAfterLaunchAsync();
        await _coordinator.ReleaseAfterLaunchAsync();

        Assert.False(_coordinator.IsVfsMounted);
        await _orchestrator.Received(1).UnmountAsync(Arg.Any<MountOwner?>());
    }

    /// <summary>
    /// Mounting by hand while a tool is holding does not hand the mount back to the tool: the user
    /// has said it is theirs, and the tool closing no longer decides.
    /// </summary>
    [Fact]
    public async Task MountingByHandDuringALaunchClaimsTheMount()
    {
        await _coordinator.HoldForLaunchAsync();

        await _coordinator.ToggleMountInternal();   // unmounts — the button is the last word
        await _coordinator.ToggleMountInternal();   // and back up, now the user's

        await _coordinator.ReleaseAfterLaunchAsync();

        Assert.True(_coordinator.IsVfsMounted);
    }

    /// <summary>
    /// Releasing a hold nobody took must not unmount. The game launching when a mount was already
    /// up and the tool that failed to start both land here.
    /// </summary>
    [Fact]
    public async Task ReleasingWithoutHoldingDoesNotUnmount()
    {
        await _coordinator.ToggleMountInternal();

        await _coordinator.ReleaseAfterLaunchAsync();

        Assert.True(_coordinator.IsVfsMounted);
        await _orchestrator.DidNotReceive().UnmountAsync(Arg.Any<MountOwner?>());
    }
}
