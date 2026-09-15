using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// Mounting, unmounting and taking a hold for a launch all change one thing, and they have to take
/// turns at it.
///
/// The unmount that follows a tool closing runs on its own, in the background, and takes as long as
/// the driver takes. Pressing Launch during that window asked "is it mounted?", was told yes because
/// the teardown had not finished, and started the game on files that were about to disappear.
/// </summary>
public class MountChangesQueueTests
{
    private readonly VfsLifecycleCoordinator _coordinator;
    private readonly MockVfsOrchestrationService _orchestrator = new();

    public MountChangesQueueTests()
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
    public async Task ALaunchDuringAnUnmountWaitsForItAndMountsAgain()
    {
        await _coordinator.HoldForLaunchAsync();
        Assert.Equal(1, _orchestrator.MountCount);

        // The tool has closed and its unmount is under way, stopped halfway.
        _orchestrator.HoldUnmountOpen = new TaskCompletionSource();
        var unmounting = _coordinator.ReleaseAfterLaunchAsync();

        var launching = _coordinator.HoldForLaunchAsync();
        Assert.False(launching.IsCompleted);

        _orchestrator.HoldUnmountOpen.SetResult();
        _orchestrator.HoldUnmountOpen = null;

        await unmounting;
        var held = await launching;

        Assert.True(held.IsSuccess);
        Assert.True(_coordinator.IsVfsMounted);

        // The point of the whole thing: the launch put the mount back up rather than trusting the
        // one that was on its way down.
        Assert.Equal(2, _orchestrator.MountCount);
    }

    /// <summary>
    /// Closing the window while a mount is still deploying left the app free to go: nothing was
    /// mounted yet, so it asked nothing, and the mount finished into a process that had exited.
    /// </summary>
    [Fact]
    public async Task ClosingDuringAMountStillFindsItMountedAndAsks()
    {
        bool asked = false;
        _coordinator.ConfirmUnmountOnClose = _ => { asked = true; return Task.FromResult(true); };

        _orchestrator.HoldMountOpen = new TaskCompletionSource();
        var mounting = _coordinator.ToggleMountInternal();

        var closing = _coordinator.CloseOutAsync("Skyrim");
        Assert.False(closing.IsCompleted);

        _orchestrator.HoldMountOpen.SetResult();
        _orchestrator.HoldMountOpen = null;

        await mounting;
        await closing;

        Assert.True(asked);
        Assert.Equal(1, _orchestrator.UnmountCount);
        Assert.False(_coordinator.IsVfsMounted);
    }
}
