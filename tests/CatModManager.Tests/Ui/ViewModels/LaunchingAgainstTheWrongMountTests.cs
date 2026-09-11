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
/// A launch reuses the mount that is up. That is right only while the mount is for the thing being
/// launched — otherwise the game runs against another game's files, and the app had no way to tell:
/// it could see that something was mounted and not what for.
/// </summary>
public class LaunchingAgainstTheWrongMountTests
{
    private readonly VfsLifecycleCoordinator _coordinator;
    private readonly IVfsOrchestrationService _orchestrator = Substitute.For<IVfsOrchestrationService>();

    private long   _gameId  = 1;
    private string _profile = "Default";
    private string? _asked;

    public LaunchingAgainstTheWrongMountTests()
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
            _orchestrator, logService, () => gameConfig, () => new ModListViewModel(), () => { },
            currentGameId: () => _gameId,
            profileName:   () => _profile);
    }

    private void Answering(bool switchMount) =>
        _coordinator.ConfirmSwitchingMount = what =>
        {
            _asked = what;
            return Task.FromResult(switchMount);
        };

    [Fact]
    public async Task LaunchingWhatIsAlreadyMountedAsksNothing()
    {
        Answering(true);
        await _coordinator.ToggleMountInternal();

        var res = await _coordinator.HoldForLaunchAsync();

        Assert.True(res.IsSuccess);
        Assert.Null(_asked);
        await _orchestrator.Received(1).MountAsync(Arg.Any<MountOptions>());
    }

    [Fact]
    public async Task AnotherProfileBeingMountedIsAskedAbout()
    {
        Answering(true);
        await _coordinator.ToggleMountInternal();

        _profile = "Testing";
        var res = await _coordinator.HoldForLaunchAsync();

        Assert.True(res.IsSuccess);
        Assert.Contains("Default", _asked);
        await _orchestrator.Received(1).UnmountAsync(Arg.Any<MountOwner?>());
        await _orchestrator.Received(2).MountAsync(Arg.Any<MountOptions>());
    }

    /// <summary>Cancelling cancels the launch, not the mount.</summary>
    [Fact]
    public async Task SayingNoLeavesTheMountAloneAndDoesNotLaunch()
    {
        Answering(false);
        await _coordinator.ToggleMountInternal();

        _gameId = 2;
        var res = await _coordinator.HoldForLaunchAsync();

        Assert.False(res.IsSuccess);
        Assert.True(_coordinator.IsVfsMounted);
        await _orchestrator.DidNotReceive().UnmountAsync(Arg.Any<MountOwner?>());
        Assert.Equal(0, _coordinator.Ownership.Holders);
    }

    /// <summary>
    /// A mount left by a version that recorded no owner cannot be taken to be for this game. Asking
    /// is the honest answer, and it happens once: whatever is mounted next says what it is for.
    /// </summary>
    [Fact]
    public async Task AMountThatCannotSayWhatItIsForIsAskedAbout()
    {
        Answering(true);
        _orchestrator.AdoptExistingMounts().Returns(new[] { "C:\\Game\\Data" });
        _orchestrator.MountedOwners.Returns([(MountOwner?)null]);
        _coordinator.AdoptWhatIsAlreadyMounted();

        var res = await _coordinator.HoldForLaunchAsync();

        Assert.True(res.IsSuccess);
        Assert.Contains("cannot tell", _asked);
        await _orchestrator.Received(1).UnmountAsync(Arg.Any<MountOwner?>());
    }

    /// <summary>
    /// An adopted mount that names the game being launched is the right mount, and is reused like
    /// any other.
    /// </summary>
    [Fact]
    public async Task AnAdoptedMountForThisGameIsReused()
    {
        Answering(true);
        _orchestrator.AdoptExistingMounts().Returns(new[] { "C:\\Game\\Data" });
        _orchestrator.MountedOwners.Returns([(MountOwner?)new MountOwner(1, "Default")]);
        _coordinator.AdoptWhatIsAlreadyMounted();

        var res = await _coordinator.HoldForLaunchAsync();

        Assert.True(res.IsSuccess);
        Assert.Null(_asked);
        await _orchestrator.DidNotReceive().UnmountAsync(Arg.Any<MountOwner?>());
        await _orchestrator.DidNotReceive().MountAsync(Arg.Any<MountOptions>());
    }

    /// <summary>
    /// With nobody to ask, the launch is refused. Running against the wrong files is worse than not
    /// running, and taking someone's mount down without asking is not ours to do.
    /// </summary>
    [Fact]
    public async Task WithNobodyToAskTheLaunchIsRefused()
    {
        await _coordinator.ToggleMountInternal();

        _gameId = 2;
        var res = await _coordinator.HoldForLaunchAsync();

        Assert.False(res.IsSuccess);
        Assert.True(_coordinator.IsVfsMounted);
        await _orchestrator.DidNotReceive().UnmountAsync(Arg.Any<MountOwner?>());
    }
}
