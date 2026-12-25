using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using CatModManager.PluginSdk;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

[Integration]
public sealed class ScanStatusCountTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CMM_ScanCount_" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public async Task AScanThatChangesNothingCountsTheModsTheFooterCounts()
    {
        Mod[] mods =
        [
            new Mod("SkyUI", Folder("SkyUI"), 2),
            new Mod("SKSE", Folder("SKSE"), 1),
            new Mod("kept", Folder("kept"), 0) { IsOverwrite = true },
        ];
        var scanner = new MockModScanner { ModsToReturn = mods };
        var vm = Shell(scanner);
        vm.GameConfig.ModsFolderPath = _dir;
        foreach (var mod in mods) vm.Library.AllMods.Add(mod);

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("Up to date, 2 mods.", vm.StatusMessage);
        Assert.EndsWith("/ 2 Mods", vm.ModList.ModCountSummary);
    }

    private string Folder(string name)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private MainWindowViewModel Shell(MockModScanner scanner)
    {
        var log = new LogService("");
        var processes = new MockProcessService();
        var supports = new MockGameSupportService();

        return new MainWindowViewModel(
            scanner,
            new FakeProfileService(),
            new FakeGameService(),
            new MockModManagementService(),
            new LibArchiveExtractor(),
            processes,
            new MockVfsOrchestrationService(),
            new GameLaunchService(processes, log),
            new PhysicalFileService(),
            new MockPathService { BaseDataPath = Folder("app") },
            log,
            new MockConfigService(),
            supports,
            new GameDiscoveryService(supports, Enumerable.Empty<IGameScanner>()),
            new FakeGlobalToolService(),
            new CatModManager.Ui.Plugins.AppSessionState(),
            new MockPluginLoader());
    }
}
