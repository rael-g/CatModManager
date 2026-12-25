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
            _orchestrator, logService, () => gameConfig, () => new ModLibrary(), () => { });
    }

    [Fact]
    public async Task ALaunchDuringAnUnmountWaitsForItAndMountsAgain()
    {
        var hold = await _coordinator.HoldForLaunchAsync();
        Assert.Equal(1, _orchestrator.MountCount);

        _orchestrator.HoldUnmountOpen = new TaskCompletionSource();
        var unmounting = _coordinator.ReleaseAfterLaunchAsync(hold);

        var launching = _coordinator.HoldForLaunchAsync();
        Assert.False(launching.IsCompleted);

        _orchestrator.HoldUnmountOpen.SetResult();
        _orchestrator.HoldUnmountOpen = null;

        await unmounting;
        var held = await launching;

        Assert.True(held.IsSuccess);
        Assert.True(_coordinator.IsVfsMounted);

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

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task UnmountingWithoutAPluginOfTheMountAsksFirst(bool goAhead, int unmounts)
    {
        string? asked = null;
        _coordinator.WhatUnmountingGoesWithout = () => "without Some.Plugin";
        _coordinator.ConfirmUnmountWithout = text => { asked = text; return Task.FromResult(goAhead); };
        await _coordinator.MountAsync();

        await _coordinator.UnmountAsync();

        Assert.Equal("without Some.Plugin", asked);
        Assert.Equal(unmounts, _orchestrator.UnmountCount);
    }
}
