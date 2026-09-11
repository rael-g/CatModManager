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
/// Only one game and profile is mounted at a time. Not because the mechanism cannot do more — two
/// games are two folders and share nothing — but because mounted files the mod manager is not
/// showing you are files the game tells you about instead, and two profiles of one game over the
/// same folder is worse still.
///
/// Being a rule and not a limit is what makes it a question. It is asked wherever a mount would go
/// up: the button, launching the game, and running a tool. Saying no cancels the mount, and
/// whatever needed it fails with it.
/// </summary>
public class OneThingMountedAtATimeTests
{
    private readonly VfsLifecycleCoordinator _coordinator;
    private readonly MockVfsOrchestrationService _orchestrator = new();

    private long   _gameId  = 1;
    private string _profile = "Default";
    private string? _asked;

    public OneThingMountedAtATimeTests()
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
        Assert.Equal(1, _orchestrator.MountCount);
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
        Assert.Equal(1, _orchestrator.UnmountCount);
        Assert.Equal(2, _orchestrator.MountCount);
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
        Assert.True(_orchestrator.IsMounted, "The other game's mount was taken down anyway.");
        Assert.Equal(0, _orchestrator.UnmountCount);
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
        _orchestrator.Adoptable.Add("C:\\Game\\Data");
        _coordinator.AdoptWhatIsAlreadyMounted();

        var res = await _coordinator.HoldForLaunchAsync();

        Assert.True(res.IsSuccess);
        Assert.Contains("cannot tell", _asked);
        Assert.Equal(1, _orchestrator.UnmountCount);
    }

    /// <summary>
    /// An adopted mount that names the game being launched is the right mount, and is reused like
    /// any other.
    /// </summary>
    [Fact]
    public async Task AnAdoptedMountForThisGameIsReused()
    {
        Answering(true);
        _orchestrator.Adoptable.Add("C:\\Game\\Data");
        _orchestrator.AdoptedOwner = new MountOwner(1, "Default");
        _coordinator.AdoptWhatIsAlreadyMounted();

        var res = await _coordinator.HoldForLaunchAsync();

        Assert.True(res.IsSuccess);
        Assert.Null(_asked);
        Assert.Equal(0, _orchestrator.UnmountCount);
        Assert.Equal(0, _orchestrator.MountCount);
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
        Assert.True(_orchestrator.IsMounted, "The other game's mount was taken down anyway.");
        Assert.Equal(0, _orchestrator.UnmountCount);
    }

    // ── the button ───────────────────────────────────────────────────────────

    /// <summary>
    /// The button offers Mount for the game on screen, not Unmount for the one that happens to be
    /// standing. What is mounted is another game's business, and taking it down is asked about.
    /// </summary>
    [Fact]
    public async Task MountingAnotherGameByHandAsksAboutTheOneStanding()
    {
        Answering(true);
        await _coordinator.ToggleMountInternal();

        _gameId = 2;
        Assert.False(_coordinator.IsVfsMounted);
        Assert.Equal("Mount", _coordinator.MountButtonText);

        var res = await _coordinator.ToggleMountInternal();

        Assert.True(res.IsSuccess);
        Assert.Contains("Another game", _asked);
        Assert.True(_coordinator.IsVfsMounted);
        Assert.Equal([new MountOwner(2, "Default")], _orchestrator.MountedOwners);
    }

    [Fact]
    public async Task SayingNoToTheButtonMountsNothingAndTakesNothingDown()
    {
        Answering(false);
        await _coordinator.ToggleMountInternal();

        _gameId = 2;
        var res = await _coordinator.ToggleMountInternal();

        Assert.False(res.IsSuccess);
        Assert.Equal([new MountOwner(1, "Default")], _orchestrator.MountedOwners);
        Assert.Equal(1, _orchestrator.MountCount);
        Assert.Equal(0, _orchestrator.UnmountCount);
    }

    /// <summary>
    /// Two profiles of one game deploy over the same folder, which is the confusing case rather than
    /// the impossible one. Asked about like any other.
    /// </summary>
    [Fact]
    public async Task MountingAnotherProfileOfTheSameGameIsAskedAbout()
    {
        Answering(true);
        await _coordinator.ToggleMountInternal();

        _profile = "Testing";
        await _coordinator.ToggleMountInternal();

        Assert.Contains("profile 'Default'", _asked);
        Assert.Equal([new MountOwner(1, "Testing")], _orchestrator.MountedOwners);
    }

    /// <summary>Unmount takes down what is on screen, not whatever else may be standing.</summary>
    [Fact]
    public async Task UnmountingNamesWhatIsOnScreen()
    {
        await _coordinator.ToggleMountInternal();

        await _coordinator.ToggleMountInternal();

        Assert.Equal(new MountOwner(1, "Default"), _orchestrator.LastUnmountAskedFor);
    }
}
