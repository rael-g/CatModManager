using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

[Integration]
public sealed class ReturnCaptureTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CMM_Return_" + Guid.NewGuid().ToString("N"));
    private readonly ICapturedFileService _captured = Substitute.For<ICapturedFileService>();
    private readonly AppSessionState _session = new();
    private readonly MainWindowViewModel _vm;

    public ReturnCaptureTests()
    {
        Directory.CreateDirectory(_dir);
        var log = new LogService("");
        var processes = new MockProcessService();
        var supports = new MockGameSupportService();

        _vm = new MainWindowViewModel(
            new MockModScanner(),
            new FakeProfileService(),
            new FakeGameService(),
            new MockModManagementService(),
            new LibArchiveExtractor(),
            processes,
            new MockVfsOrchestrationService(),
            new GameLaunchService(processes, log),
            new MockFileService(),
            new MockPathService { BaseDataPath = _dir },
            log,
            new MockConfigService(),
            supports,
            new GameDiscoveryService(supports, Enumerable.Empty<IGameScanner>()),
            new FakeGlobalToolService(),
            _session,
            new MockPluginLoader(),
            capturedFiles: _captured);

        _captured.ReturnToOriginAsync(default, default!, default!, default!)
                 .ReturnsForAnyArgs(Task.FromResult(OperationResult.Success()));
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private async Task OpenAGameAsync()
    {
        await _vm.InitialLoadTask;
        _vm.GameManager.CurrentGame = new Game { Id = 1, DisplayName = "Game", BaseDataPath = _dir };
        _vm.GameConfig.BaseFolderPath = _dir;
        _vm.GameConfig.UserMountPoints.Clear();
        _vm.GameConfig.UserMountPoints.Add(new MountPointDef { Id = "data", Name = "Data", Path = "Data" });
        _vm.GameConfig.UserMountPoints.Add(new MountPointDef { Id = "root", Name = "Root", Path = "Root" });
    }

    [Fact]
    public async Task ACaptureFolderThatNamesNoMountPointGoesBackToTheFirst()
    {
        await OpenAGameAsync();
        var captures = new Mod("kept", Path.Combine(_dir, "kept"), 0) { IsOverwrite = true };

        var returned = await _session.ReturnCaptureAction!(captures, "a.ini");

        Assert.True(returned, _vm.StatusMessage);
        await _captured.Received().ReturnToOriginAsync(
            1, captures.ModRootPath, "a.ini", _vm.GameConfig.EffectiveMountPoints[0].ResolveAbsolute(_dir));
    }
}
