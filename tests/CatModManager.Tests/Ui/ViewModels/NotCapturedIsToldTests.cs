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

public class NotCapturedIsToldTests
{
    private readonly IVfsOrchestrationService _orchestrator = Substitute.For<IVfsOrchestrationService>();
    private readonly List<string> _told = [];
    private readonly VfsLifecycleCoordinator _coordinator;

    public NotCapturedIsToldTests()
    {
        _coordinator = new VfsLifecycleCoordinator(
            _orchestrator,
            Substitute.For<ILogService>(),
            () => new GameConfigViewModel(Substitute.For<IGameSupportService>(),
                                          Substitute.For<IGameDiscoveryService>(),
                                          Substitute.For<ILogService>()),
            () => new ModLibrary(),
            () => { },
            currentGameId: () => 7,
            profileName: () => "Default");

        _orchestrator.MountedOwners.Returns([(MountOwner?)new MountOwner(7, "Default")]);
        _orchestrator.UnmountAsync(Arg.Any<MountOwner?>()).Returns(Task.FromResult(OperationResult.Success()));
        _coordinator.Tell = (_, detail) => { _told.Add(detail); return Task.CompletedTask; };
    }

    [Fact]
    public async Task AnUnmountSaysHowManyFilesWereNotCaptured()
    {
        _orchestrator.NotCaptured.Returns(2);

        await _coordinator.UnmountAsync();

        const string expected = "2 file(s) could not be captured and are still in the game folder.";
        Assert.Equal(expected, Assert.Single(_told));
        Assert.Equal(expected, _coordinator.StatusMessage);
    }

    [Fact]
    public async Task ClosingTheAppSaysItToo()
    {
        _orchestrator.NotCaptured.Returns(1);
        _coordinator.ConfirmUnmountOnClose = _ => Task.FromResult(true);

        await _coordinator.CloseOutAsync("Fixture");

        Assert.Single(_told);
    }

    [Fact]
    public async Task TheReviewAtStartupSaysItToo()
    {
        _orchestrator.NotCaptured.Returns(1);

        await _coordinator.ReviewWhatAppearedAsync();

        Assert.Single(_told);
    }

    [Fact]
    public async Task AnUnmountThatCapturedEverythingSaysNothing()
    {
        await _coordinator.UnmountAsync();

        Assert.Empty(_told);
    }
}
