using CatModManager.Core.Plugins.Feed;
using Avalonia.Controls;
using System.Threading;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.Services;
using CatModManager.Core.Imports;
using CatModManager.Core.Plugins;
using CatModManager.Core.Recipes;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.Core.Services.Downloads;
using CatModManager.Core.Vfs;
using CatModManager.VirtualFileSystem;
using CatModManager.PluginSdk;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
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
            if (ChecksPluginsAtStart)
                desktop.MainWindow.Opened += async (_, _) => await LookAtPluginsAsync(Services, desktop.MainWindow, vm);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Set where the process starts. A test that composes the application asks nuget.org nothing.
    /// </summary>
    internal static bool ChecksPluginsAtStart { get; set; }

    private static async Task LookAtPluginsAsync(IServiceProvider services, Window main, MainWindowViewModel vm)
    {
        var log = services.GetRequiredService<ILogService>();
        try
        {
            var startup = services.GetRequiredService<PluginStartup>();
            if (startup.OwesFirstRun(!Program.AnotherIsRunning, Program.NoPlugins))
                await new PluginOfferWindow(services.GetRequiredService<FirstRunViewModel>()).ShowDialog(main);
            else if (startup.LeftBehind() is { Count: > 0 } left)
                await new PluginOfferWindow(new LeftBehindViewModel(left,
                    services.GetRequiredService<PluginStore>(), services.GetRequiredService<PluginCatalog>(),
                    services.GetRequiredService<PluginInstalls>(), log)).ShowDialog(main);

            vm.PluginUpdates = await startup.CountUpdatesAsync(CancellationToken.None);
        }
        catch (Exception ex) { log.LogError("Could not look at the plugins", ex); }
    }

    private void LoadPlugins(IServiceProvider services)
    {
        Compose(services, loader =>
        {
            var folders = DevelopmentPlugins.Folders(
                Environment.GetEnvironmentVariable(DevelopmentPlugins.Variable), AppContext.BaseDirectory);
            var options = new PluginStartOptions(
                DevelopmentPlugins.In(folders, services.GetRequiredService<ILogService>()),
                Program.NoPlugins, !Program.AnotherIsRunning);

            services.GetRequiredService<PluginSession>().Start(options, loader.Load);
        });

        var downloads = services.GetRequiredService<DownloadService>();
        var log       = services.GetRequiredService<ILogService>();

        void Receive(string link) => _ = Logged(downloads.ReceiveLink(link), log);

        if (Program.ConsumePendingLink() is { } pending) Receive(pending);

        Program.LinkReceived += link =>
        {
            Receive(link);
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                desktop.MainWindow?.Activate();
        };
    }

    /// <summary>Joins the registered services into the application, plugins included.</summary>
    internal static void Compose(IServiceProvider services, Action<PluginLoader> loadPlugins)
    {
        var uiHost = services.GetRequiredService<UiExtensionHost>();

        var loader          = services.GetRequiredService<PluginLoader>();

        CatModManager.Ui.Views.BuiltinUi.Register(uiHost, services.GetRequiredService<IModManagerState>(),
            services.GetRequiredService<IDownloads>(),
            services.GetRequiredService<IRecipeExport>(),
            () => services.GetRequiredService<MainWindowViewModel>(),
            services.GetRequiredService<IPluginLogger>());
        RenamedPluginFiles.Move(services.GetRequiredService<ICatPathService>().BaseDataPath,
            services.GetRequiredService<ILogService>());
        loadPlugins(loader);

        var vm = services.GetRequiredService<MainWindowViewModel>();
        vm.Vfs.WhatUnmountingGoesWithout = services.GetRequiredService<PluginSession>().UnmountingGoesWithout;
        vm.NewPluginsView = () => services.GetRequiredService<PluginsViewModel>();
        foreach (var tab    in uiHost.InspectorTabs)           vm.InspectorTabs.Add(tab);
        foreach (var tab    in uiHost.WorkspaceTabs)           vm.WorkspaceTabs.Add(tab);
        foreach (var action in uiHost.SidebarActionsObservable) vm.SidebarActions.Add(action);

        var downloads = services.GetRequiredService<DownloadService>();
        var log       = services.GetRequiredService<ILogService>();
        var session   = services.GetRequiredService<AppSessionState>();

        vm.Installer.InstallData            = services.GetRequiredService<InstallDataRecorder>();
        vm.Installer.Deployed           = services.GetRequiredService<DeployedFiles>();
        session.DescribeDownload        = downloads.Describe;
        session.ReadHasRunningDownloads = () => downloads.HasRunning;
        session.StopDownloads           = downloads.Shutdown;
        session.SessionChanged         += () => _ = Logged(downloads.GamesChanged(), log);
        WireImports(services, vm, downloads);
        _ = Logged(OpenToLinks(vm, downloads, services.GetRequiredService<ImportRunner>()), log);
        _ = services.GetRequiredService<ModOrigins>().HashOwedPackagesAsync();
    }

    private static HttpClient DownloadClient()
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CatModManager");
        return client;
    }

    private static void WireImports(IServiceProvider services, MainWindowViewModel vm, DownloadService downloads)
    {
        var runner = services.GetRequiredService<ImportRunner>();
        var import = services.GetRequiredService<RecipeImport>();
        var log = services.GetRequiredService<ILogService>();

        downloads.Supplier = runner.SupplyAsync;
        runner.ProfileRemoved += () => Dispatcher.UIThread.Post(() =>
            _ = Logged(vm.ProfileManager.RefreshListAsync(vm.ProfileManager.ShownProfileId), log));
        vm.ProfileManager.ProfileDeleted = () => _ = Logged(runner.AdvanceAsync(), log);
        vm.OpenImport = (path, fromDownload) => ImportRecipeWindow.OpenAsync(vm, import, path, fromDownload);
        vm.Installer.OfferImport = async path =>
            import.MayBeRecipe(path)
            && await vm.OpenImport(path, downloads.Describe(path) != null)
                is not (ImportOutcome.NotARecipe or ImportOutcome.AsMod);

        var offered = Task.CompletedTask;
        downloads.Completed += item => Dispatcher.UIThread.Post(() =>
        {
            if (item.ForImport || item.GameId != vm.CurrentGameId || item.FilePath is not { } path
                || !import.MayBeRecipe(path)) return;

            offered = OfferAsync(offered, path);
        });

        async Task OfferAsync(Task earlier, string path)
        {
            await earlier;
            try
            {
                if (await vm.OpenImport(path, true) == ImportOutcome.AsMod)
                    await vm.Installer.InstallAsModAsync(downloads.Describe(path) ?? new InstallRequest(path));
            }
            catch (Exception ex) { log.LogError($"Could not offer '{path}' as a recipe", ex); }
        }
    }

    private static async Task OpenToLinks(MainWindowViewModel vm, DownloadService downloads, ImportRunner imports)
    {
        try { await vm.InitialLoadTask; }
        finally { downloads.GamesLoaded(); }

        await imports.AdvanceAsync();
    }

    private static async Task Logged(Task work, ILogService log)
    {
        try { await work; }
        catch (Exception ex) { log.LogError("The downloads failed", ex); }
    }

    internal static void ConfigureServices(IServiceCollection services)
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
            profiles:     sp.GetRequiredService<IProfileService>(),
            beforeMount:  () => sp.GetRequiredService<PluginSession>().RecordMounted()));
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
        services.AddSingleton<PackageHasher>();
        services.AddSingleton<IPluginDataStore, SqlitePluginDataStore>();
        services.AddSingleton<IInstallDataStore, SqliteInstallDataStore>();
        services.AddSingleton<InstallDataRecorder>();
        services.AddSingleton<DeployedFiles>();
        services.AddSingleton<ImportStore>();
        services.AddSingleton<ImportTargets>();
        services.AddSingleton<IImportHost>(sp => new UiImportHost(sp.GetRequiredService<MainWindowViewModel>));
        services.AddSingleton<ImportRunner>();
        services.AddSingleton<Importer>();
        services.AddSingleton(sp => new RecipeImport(
            sp.GetRequiredService<IGameService>(),
            sp.GetRequiredService<ImportTargets>(),
            sp.GetRequiredService<Importer>(),
            sp.GetRequiredService<IArchiveExtractor>(),
            () => sp.GetRequiredService<UiExtensionHost>().RecipeReaders,
            () => sp.GetRequiredService<UiExtensionHost>().DownloadSources,
            () => sp.GetRequiredService<PluginLoader>().LoadedPlugins.Select(p => p.Metadata.Id).ToList(),
            Path.Combine(sp.GetRequiredService<ICatPathService>().BaseDataPath, "import")));
        services.AddSingleton(sp => new WaitingDownloads(
            sp.GetRequiredService<ImportStore>(),
            () => sp.GetRequiredService<DownloadService>().Wanted,
            () => sp.GetRequiredService<DownloadService>().Items));
        services.AddSingleton(sp => new RecipeExporter(
            sp.GetRequiredService<IInstallDataStore>(),
            sp.GetRequiredService<IPluginDataStore>(),
            () => sp.GetRequiredService<UiExtensionHost>().DownloadSources,
            sp.GetRequiredService<ILogService>())
        {
            Waiting = profileId => sp.GetRequiredService<WaitingDownloads>().Of(profileId),
        });
        services.AddSingleton<IRecipeExport, RecipeExportAdapter>();
        services.AddSingleton<ModOrigins>();
        services.AddSingleton<IModOrigins>(sp => sp.GetRequiredService<ModOrigins>());
        services.AddSingleton<IDownloadStore>(sp => new SqliteDownloadStore(sp.GetRequiredService<AppDatabase>()));
        services.AddSingleton<IDownloadHost, UiDownloadHost>();
        services.AddSingleton<DownloadService>(sp => new DownloadService(
            sp.GetRequiredService<IDownloadStore>(),
            new FolderDownloadLock(sp.GetRequiredService<ICatPathService>().BaseDataPath),
            sp.GetRequiredService<IGameService>(),
            sp.GetRequiredService<IGameSupportService>(),
            sp.GetRequiredService<UiExtensionHost>().DownloadSources,
            sp.GetRequiredService<IDownloadHost>(),
            sp.GetRequiredService<ILogService>(),
            new SystemClock(),
            new FileTransfer(DownloadClient()),
            sp.GetRequiredService<PackageHasher>()));
        services.AddSingleton<IDownloads>(sp => new DownloadsAdapter(sp.GetRequiredService<DownloadService>()));
        services.AddSingleton<PluginLoader>(sp => new PluginLoader(
            sp.GetRequiredService<ILogService>(),
            sp.GetRequiredService<IPluginLogger>(),
            sp.GetRequiredService<IEventBus>(),
            sp.GetRequiredService<IPluginRegistrar>(),
            sp.GetRequiredService<IModManagerState>(),
            sp.GetRequiredService<IArchiveExtractor>(),
            sp.GetRequiredService<ICatPathService>(),
            sp.GetRequiredService<SettingsStores>(),
            sp.GetRequiredService<IDownloads>(),
            sp.GetRequiredService<IModOrigins>(),
            sp.GetRequiredService<IPluginDataStore>(),
            sp.GetRequiredService<IRecipeExport>()));

        services.AddSingleton(sp => new PluginStore(
            sp.GetRequiredService<ICatPathService>(),
            sp.GetRequiredService<AppDatabase>(),
            sp.GetRequiredService<ILogService>()));
        services.AddSingleton<PluginSession>();
        services.AddSingleton(_ => NuGetOfThisApp.Feed(Environment.GetEnvironmentVariable(NuGetOfThisApp.Variable)));
        services.AddSingleton<PluginCatalog>();
        services.AddSingleton<PluginInstalls>();
        services.AddSingleton<PluginStartup>();
        services.AddTransient<PluginsViewModel>();
        services.AddTransient<FirstRunViewModel>();

        services.AddSingleton<MainWindowViewModel>();
    }
}
