using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Tests.Cycle;

/// <summary>The whole application over the database of a <see cref="CycleRig"/>.</summary>
internal static class App
{
    /// <summary>The application over the rig's database, as opening it and waiting for it leaves it.</summary>
    public static async Task<MainWindowViewModel> StartAsync(
        CycleRig rig, AppSessionState? session = null, IProfileService? profiles = null, IModScanner? scanner = null,
        IModManagementService? management = null, IGameLaunchService? launcher = null)
    {
        var files = new PhysicalFileService();
        var paths = new TempPathService(rig.AppData);
        var supports = new GameSupportService(paths, rig.Log);
        var processes = new ProcessService(rig.Log);

        var app = new MainWindowViewModel(
            scanner ?? new LocalModScanner(files), profiles ?? rig.Profiles, rig.Games,
            management ?? new ModManagementService(files, rig.Log, new LibArchiveExtractor()), new LibArchiveExtractor(),
            processes, rig.Vfs, launcher ?? new GameLaunchService(processes, rig.Log), files, paths, rig.Log,
            new MockConfigService(), supports, new GameDiscoveryService(supports, []),
            new FakeGlobalToolService(), session ?? new AppSessionState(), new MockPluginLoader(),
            fileDecisions: rig.Decisions, overwrites: rig.Overwrites);
        await app.InitialLoadTask;

        if (app.GameConfig.UserMountPoints.Count == 0)
            app.GameConfig.UserMountPoints.Add(
                new MountPointDef { Id = CycleRig.MountPointId, Name = "Data", Path = "Data" });
        app.Vfs.ConfirmUnmountOnClose = _ => Task.FromResult(true);
        app.Vfs.ConfirmSwitchingMount = _ => Task.FromResult(true);
        app.Vfs.ReviewAppearedFiles = _ => Task.CompletedTask;

        return app;
    }
}
