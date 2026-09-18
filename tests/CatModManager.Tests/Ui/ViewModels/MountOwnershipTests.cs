using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.Tests.Support;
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
    private readonly MockVfsOrchestrationService _orchestrator = new();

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


        _coordinator = new VfsLifecycleCoordinator(
            _orchestrator, logService, () => gameConfig, () => new ModListViewModel(), () => { });
    }

    [Fact]
    public async Task ALaunchThatPutTheMountUpTakesItDownAgain()
    {
        var hold = await _coordinator.HoldForLaunchAsync();
        Assert.True(_coordinator.IsVfsMounted);

        await _coordinator.ReleaseAfterLaunchAsync(hold);

        Assert.False(_coordinator.IsVfsMounted);
        Assert.Equal(1, _orchestrator.UnmountCount);
    }

    /// <summary>
    /// The bug the counter exists for: two tools open, the first one closes, and the mount the
    /// second is still reading from comes out from under it.
    /// </summary>
    [Fact]
    public async Task TheFirstOfTwoToolsClosingLeavesTheMountForTheSecond()
    {
        var first  = await _coordinator.HoldForLaunchAsync();
        var second = await _coordinator.HoldForLaunchAsync();

        await _coordinator.ReleaseAfterLaunchAsync(first);

        Assert.True(_coordinator.IsVfsMounted);
        Assert.Equal(0, _orchestrator.UnmountCount);

        await _coordinator.ReleaseAfterLaunchAsync(second);

        Assert.False(_coordinator.IsVfsMounted);
    }

    /// <summary>A mount you made yourself is a decision of yours; a launch ending does not revoke it.</summary>
    [Fact]
    public async Task ALaunchEndingNeverTakesDownTheUsersMount()
    {
        await _coordinator.ToggleMountInternal();
        var hold = await _coordinator.HoldForLaunchAsync();

        await _coordinator.ReleaseAfterLaunchAsync(hold);

        Assert.True(_coordinator.IsVfsMounted);
        Assert.Equal(0, _orchestrator.UnmountCount);
    }

    /// <summary>Unmount is the last word, whatever the count says.</summary>
    [Fact]
    public async Task TheButtonEndsEveryHoldAtOnce()
    {
        var first  = await _coordinator.HoldForLaunchAsync();
        var second = await _coordinator.HoldForLaunchAsync();

        await _coordinator.ToggleMountInternal();
        Assert.False(_coordinator.IsVfsMounted);

        await _coordinator.ReleaseAfterLaunchAsync(first);
        await _coordinator.ReleaseAfterLaunchAsync(second);

        Assert.False(_coordinator.IsVfsMounted);
        Assert.Equal(1, _orchestrator.UnmountCount);
    }

    /// <summary>
    /// Mounting by hand while a tool is holding does not hand the mount back to the tool: the user
    /// has said it is theirs, and the tool closing no longer decides.
    /// </summary>
    [Fact]
    public async Task MountingByHandDuringALaunchClaimsTheMount()
    {
        var hold = await _coordinator.HoldForLaunchAsync();

        await _coordinator.ToggleMountInternal();   // unmounts — the button is the last word
        await _coordinator.ToggleMountInternal();   // and back up, now the user's

        await _coordinator.ReleaseAfterLaunchAsync(hold);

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

        await _coordinator.ReleaseAfterLaunchAsync(MountHold.None);

        Assert.True(_coordinator.IsVfsMounted);
        Assert.Equal(0, _orchestrator.UnmountCount);
    }

    /// <summary>
    /// His: the game is closed, CMM has not noticed yet, so he unmounts by hand and presses LAUNCH.
    /// The previous launch then finishes unwinding and gives back a hold it no longer has — and what
    /// it spends is the hold the new launch is relying on, so the game he is starting loses its
    /// mount while it is loading.
    /// </summary>
    [Fact]
    public async Task ALaunchUnwindingAfterAnUnmountDoesNotSpendTheNextLaunchsHold()
    {
        var first = await _coordinator.HoldForLaunchAsync();

        await _coordinator.ToggleMountInternal();     // by hand, while the game is already gone

        var second = await _coordinator.HoldForLaunchAsync();
        await _coordinator.ReleaseAfterLaunchAsync(first);

        Assert.True(_coordinator.IsVfsMounted);

        await _coordinator.ReleaseAfterLaunchAsync(second);
        Assert.False(_coordinator.IsVfsMounted);
    }
}
