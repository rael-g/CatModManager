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
/// A mount is state of the system, not of the process. Closing the app is not an instruction to
/// undo it, so the app asks — and what it recommends is not what it decides.
/// </summary>
public class MountSurvivesTheAppClosingTests
{
    private readonly VfsLifecycleCoordinator _coordinator;
    private readonly IVfsOrchestrationService _orchestrator = Substitute.For<IVfsOrchestrationService>();

    private string? _asked;

    public MountSurvivesTheAppClosingTests()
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

    private void Answering(bool unmount) =>
        _coordinator.ConfirmUnmountOnClose = what =>
        {
            _asked = what;
            return Task.FromResult(unmount);
        };

    [Fact]
    public async Task SayingNoLeavesTheMountUp()
    {
        Answering(false);
        await _coordinator.ToggleMountInternal();

        await _coordinator.CloseOutAsync("Skyrim with the profile Default");

        Assert.Equal("Skyrim with the profile Default", _asked);
        Assert.True(_coordinator.IsVfsMounted);
        await _orchestrator.DidNotReceive().UnmountAsync(Arg.Any<MountOwner?>());
    }

    [Fact]
    public async Task SayingYesTakesItDown()
    {
        Answering(true);
        await _coordinator.ToggleMountInternal();

        await _coordinator.CloseOutAsync("Skyrim with the profile Default");

        Assert.False(_coordinator.IsVfsMounted);
        await _orchestrator.Received(1).UnmountAsync(Arg.Any<MountOwner?>());
    }

    /// <summary>Nothing mounted is the common case, and it has nothing to ask about.</summary>
    [Fact]
    public async Task ClosingWithNothingMountedAsksNothing()
    {
        Answering(true);

        await _coordinator.CloseOutAsync("Skyrim with the profile Default");

        Assert.Null(_asked);
        await _orchestrator.DidNotReceive().UnmountAsync(Arg.Any<MountOwner?>());
    }

    /// <summary>
    /// Not being able to ask is not an answer. Closing without a window to ask through — a shutdown
    /// nobody is watching — leaves the mount exactly as it was.
    /// </summary>
    [Fact]
    public async Task WithNobodyToAskTheMountStays()
    {
        await _coordinator.ToggleMountInternal();

        await _coordinator.CloseOutAsync("Skyrim with the profile Default");

        Assert.True(_coordinator.IsVfsMounted);
        await _orchestrator.DidNotReceive().UnmountAsync(Arg.Any<MountOwner?>());
    }

    /// <summary>
    /// A mount found standing at startup belongs to the user: the session that made it is gone, and
    /// nothing is left to give up a hold on it.
    /// </summary>
    [Fact]
    public async Task AMountFoundAtStartupIsTheUsers()
    {
        _orchestrator.AdoptExistingMounts().Returns(new[] { "C:\\Game\\Data" });
        _orchestrator.MountedOwners.Returns([(MountOwner?)null]);

        _coordinator.AdoptWhatIsAlreadyMounted();
        Assert.True(_coordinator.IsVfsMounted);

        // A tool runs and closes against the adopted mount.
        await _coordinator.HoldForLaunchAsync();
        await _coordinator.ReleaseAfterLaunchAsync();

        Assert.True(_coordinator.IsVfsMounted);
        await _orchestrator.DidNotReceive().UnmountAsync(Arg.Any<MountOwner?>());
    }

    [Fact]
    public void StartingWithNothingMountedShowsNothingMounted()
    {
        _orchestrator.AdoptExistingMounts().Returns([]);

        _coordinator.AdoptWhatIsAlreadyMounted();

        Assert.False(_coordinator.IsVfsMounted);
    }
}
