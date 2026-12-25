using System;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using CatModManager.VirtualFileSystem;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CatModManager.Tests.Cycle;

/// <summary>The whole application over the database of a <see cref="CycleRig"/>.</summary>
internal static class App
{
    /// <summary>The application over the rig's database, as opening it and waiting for it leaves it.</summary>
    public static async Task<MainWindowViewModel> StartAsync(
        CycleRig rig, AppSessionState? session = null, IProfileService? profiles = null, IModScanner? scanner = null,
        IModManagementService? management = null, IGameLaunchService? launcher = null,
        Action<IServiceProvider>? composed = null, Action<IServiceCollection>? replace = null)
    {
        var services = new ServiceCollection();
        CatModManager.Ui.App.ConfigureServices(services);

        // What would reach the machine of whoever runs the tests, or is the rig's to watch and break.
        services.AddSingleton<ICatPathService>(new TempPathService(rig.AppData));
        services.AddSingleton<ILogService>(rig.Log);
        services.RemoveAll<IGameScanner>();
        services.AddSingleton<PluginLoader>(new MockPluginLoader());
        services.AddSingleton(rig.Vfs as IVfsOrchestrationService);
        services.AddSingleton<IFileDecisionMemory>(rig.Decisions);
        services.AddSingleton<IOverwriteRegistry>(rig.Overwrites);
        services.AddSingleton<IPluginDataStore>(rig.PluginData);
        services.AddSingleton<IProfileService>(profiles ?? rig.Profiles);
        services.AddSingleton<IGameService>(rig.Games);
        services.AddSingleton(session ?? new AppSessionState());
        if (scanner != null) services.AddSingleton(scanner);
        if (management != null) services.AddSingleton(management);
        if (launcher != null) services.AddSingleton(launcher);

        replace?.Invoke(services);
        var provider = services.BuildServiceProvider();
        CatModManager.Ui.App.Compose(provider, loadPlugins: _ => { });
        var app = provider.GetRequiredService<MainWindowViewModel>();
        await app.InitialLoadTask;
        composed?.Invoke(provider);

        if (app.GameConfig.UserMountPoints.Count == 0)
            app.GameConfig.UserMountPoints.Add(
                new MountPointDef { Id = CycleRig.MountPointId, Name = "Data", Path = "Data" });
        app.Vfs.ConfirmUnmountOnClose = _ => Task.FromResult(true);
        app.Vfs.ConfirmSwitchingMount = _ => Task.FromResult(true);
        app.Vfs.ReviewAppearedFiles = _ => Task.CompletedTask;

        return app;
    }
}
