using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.Plugins;

/// <summary>What the inspector's tabs can see and ask for through <see cref="IModManagerState"/>.</summary>
public class InspectorContractTests
{
    private readonly FakeGlobalToolService _globals   = new();
    private readonly IConflictResolver     _conflicts = Substitute.For<IConflictResolver>();

    private async Task<(MainWindowViewModel, IModManagerState)> Open()
    {
        var log     = new MockLogService();
        var process = new MockProcessService();
        var games   = new MockGameSupportService();
        var session = new AppSessionState();

        var vm = new MainWindowViewModel(
            new MockModScanner(),
            new FakeProfileService(),
            new FakeGameService(),
            new MockModManagementService(),
            new LibArchiveExtractor(),
            process,
            new MockVfsOrchestrationService(),
            new GameLaunchService(process, log),
            new MockFileService(),
            new MockPathService(),
            log,
            new MockConfigService(),
            games,
            new GameDiscoveryService(games, Enumerable.Empty<IGameScanner>()),
            _globals,
            session,
            new MockPluginLoader(),
            conflictResolver: _conflicts);
        await vm.InitialLoadTask;

        return (vm, new ModManagerStateAdapter(session));
    }

    [AvaloniaFact]
    public async Task ConflictsAreHandedOverWithForwardSlashesAndTheWinner()
    {
        var (vm, state) = await Open();
        var mod = new Mod("Alpha", "/mods/alpha", 0);
        vm.Library.AllMods.Add(mod);
        _conflicts.GetConflictReport(default!).ReturnsForAnyArgs(
        [
            new ConflictReport
            {
                Mod       = mod,
                Conflicts =
                [
                    new ModConflictInfo(@"textures\a.dds", "Beta", ConflictType.Wins),
                    new ModConflictInfo("b.ini", "Gamma", ConflictType.Loses),
                ]
            }
        ]);

        var found = await state.GetConflictsAsync(mod);

        Assert.Equal(
            [new ModConflict("textures/a.dds", "Beta", true), new ModConflict("b.ini", "Gamma", false)],
            found);
    }

    [AvaloniaFact]
    public async Task AnAddedToolIsListedSavedAndAnnounced()
    {
        var (_, state) = await Open();
        int changes = 0;
        state.ToolsChanged += () => changes++;

        var tool = state.AddTool();
        tool.IsGlobal = true;
        state.SaveTools();

        Assert.Same(tool, Assert.Single(state.Tools));
        Assert.Same(tool, Assert.Single(_globals.Saved));
        Assert.Equal(1, changes);
    }

    [AvaloniaFact]
    public async Task SavingToolsClearsWhatTheLastLaunchSaid()
    {
        var (vm, state) = await Open();
        vm.Tools.StatusMessage = "Could not launch.";

        state.SaveTools();

        Assert.Equal("", state.ToolStatus);
    }
}
