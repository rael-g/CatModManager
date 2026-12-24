using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.Services;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.Core.Vfs;
using CatModManager.VirtualFileSystem;
using CatModManager.PluginSdk;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace CatModManager.Ui;

public partial class App : Application
{
    public IServiceProvider? Services { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var serviceCollection = new ServiceCollection();
        ConfigureServices(serviceCollection);
        Services = serviceCollection.BuildServiceProvider();

        LoadPlugins(Services);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = Services.GetRequiredService<MainWindowViewModel>();
            desktop.MainWindow = new MainWindow
            {
                DataContext = vm
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void LoadPlugins(IServiceProvider services)
    {
        var pathService = services.GetRequiredService<ICatPathService>();
        var uiHost      = services.GetRequiredService<UiExtensionHost>();
        var eventBus    = services.GetRequiredService<IEventBus>();

        var loader         = services.GetRequiredService<PluginLoader>();
        var pluginBrowserVm = services.GetRequiredService<PluginBrowserViewModel>();
        pluginBrowserVm.SetPluginLoader(loader);

        CatModManager.Ui.Views.BuiltinUi.Register(uiHost, services.GetRequiredService<IModManagerState>(),
            () => services.GetRequiredService<MainWindowViewModel>(),
            services.GetRequiredService<IPluginLogger>());
        loader.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "plugins"));
        loader.LoadFrom(Path.Combine(pathService.BaseDataPath, "plugins"));

        var vm = services.GetRequiredService<MainWindowViewModel>();
        foreach (var tab    in uiHost.InspectorTabs)           vm.InspectorTabs.Add(tab);
        foreach (var tab    in uiHost.WorkspaceTabs)           vm.WorkspaceTabs.Add(tab);
        foreach (var action in uiHost.SidebarActionsObservable) vm.SidebarActions.Add(action);

        string? pendingNxm = Program.ConsumePendingNxmArg();
        if (pendingNxm != null)
            eventBus.Publish(new CatModManager.PluginSdk.NxmLinkEvent(pendingNxm));

        Program.NxmReceived += nxm =>
        {
            eventBus.Publish(new CatModManager.PluginSdk.NxmLinkEvent(nxm));
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                desktop.MainWindow?.Activate();
        };
    }

    private void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<ICatPathService, CatPathService>();
        services.AddSingleton<AppDatabase>();
        services.AddSingleton<ILogService, LogService>();
        services.AddSingleton<IFileService, PhysicalFileService>();
        services.AddSingleton<SettingsStores>(sp => new SettingsStores(
            sp.GetRequiredService<ICatPathService>(),
            new LogServiceAdapter(sp.GetRequiredService<ILogService>())));
        services.AddSingleton<IConfigService>(sp => new ConfigService(
            sp.GetRequiredService<SettingsStores>().For(SettingsStores.Cmm),
            sp.GetRequiredService<AppDatabase>(),
            sp.GetRequiredService<ILogService>()));
        services.AddSingleton<IGameSupportService, GameSupportService>();
        services.AddSingleton<IRegistryService, WindowsRegistryService>();
        services.AddSingleton<IGameScanner, SteamScanner>();
        services.AddSingleton<IGameScanner, GogScanner>();
        services.AddSingleton<IGameScanner, EpicScanner>();
        services.AddSingleton<IGameScanner, HeroicScanner>();
        services.AddSingleton<IGameScanner, DeclaredFolderScanner>();
        services.AddSingleton<IGameDiscoveryService, GameDiscoveryService>();

        services.AddSingleton<IArchiveExtractor, LibArchiveExtractor>();
        services.AddSingleton<IProcessService, ProcessService>();
        services.AddSingleton<IManagedPath, TempWorkspace.Paths>();
        services.AddSingleton<IModScanner, LocalModScanner>();
        services.AddSingleton<IProfileService, SqliteProfileService>();
        services.AddSingleton<IGameService, SqliteGameService>();
        services.AddSingleton<IGlobalToolService, SqliteGlobalToolService>();
        services.AddSingleton<IModManagementService, ModManagementService>();

        services.AddSingleton<IConflictResolver, SimpleConflictResolver>();
        services.AddSingleton<IHardlinkStateStore>(sp => new SqliteHardlinkStateStore(sp.GetRequiredService<AppDatabase>()));

        services.AddSingleton<IFileDecisionMemory>(sp =>
            new SqliteFileDecisionMemory(sp.GetRequiredService<AppDatabase>()));
        services.AddSingleton<IOverwriteRegistry>(sp =>
            new SqliteOverwriteRegistry(sp.GetRequiredService<AppDatabase>()));
        services.AddSingleton<ICapturedFileService>(sp => new CapturedFileService(
            sp.GetRequiredService<IFileDecisionMemory>(),
            sp.GetRequiredService<ILogService>()));
        services.AddSingleton<IDispositionApplier>(sp => new DispositionApplier(
            sp.GetRequiredService<IFileDecisionMemory>(),
            sp.GetRequiredService<ILogService>()));

        services.AddSingleton<IVfsOrchestrationService>(sp => new VfsOrchestrationService(
            sp.GetRequiredService<IConflictResolver>(),
            sp.GetRequiredService<IHardlinkStateStore>(),
            sp.GetRequiredService<ILogService>(),
            sp.GetRequiredService<UiExtensionHost>().VfsHooks,
            driverFactory: null,
            dispositions: sp.GetRequiredService<IDispositionApplier>(),
            overwrites:   sp.GetRequiredService<IOverwriteRegistry>(),
            pathRewriters: sp.GetRequiredService<UiExtensionHost>().PathRewriters,
            profiles:     sp.GetRequiredService<IProfileService>()));
        services.AddSingleton<IGameLaunchService>(sp => new GameLaunchService(
            sp.GetRequiredService<IProcessService>(),
            sp.GetRequiredService<ILogService>(),
            sp.GetRequiredService<UiExtensionHost>().LaunchHooks));

        services.AddSingleton<IEventBus, EventBus>();
        services.AddSingleton<UiExtensionHost>();
        services.AddSingleton<IPluginRegistrar>(sp => sp.GetRequiredService<UiExtensionHost>());
        services.AddSingleton<IPluginLogger>(sp => new LogServiceAdapter(sp.GetRequiredService<ILogService>()));
        services.AddSingleton<AppSessionState>();
        services.AddSingleton<IModManagerState>(sp =>
            new ModManagerStateAdapter(sp.GetRequiredService<AppSessionState>()));
        services.AddSingleton<PluginLoader>(sp => new PluginLoader(
            sp.GetRequiredService<ILogService>(),
            sp.GetRequiredService<IPluginLogger>(),
            sp.GetRequiredService<IEventBus>(),
            sp.GetRequiredService<IPluginRegistrar>(),
            sp.GetRequiredService<IModManagerState>(),
            sp.GetRequiredService<IArchiveExtractor>(),
            sp.GetRequiredService<ICatPathService>(),
            sp.GetRequiredService<SettingsStores>()));

        services.AddSingleton<NuGetPluginService>();
        services.AddSingleton<PluginBrowserViewModel>();

        services.AddSingleton<MainWindowViewModel>();
    }
}
