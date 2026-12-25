using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Media;
using CatModManager.Core.Models;
using CatModManager.Core.Recipes;
using CatModManager.Core.Services;
using CatModManager.VirtualFileSystem;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.PluginSdk;
using CatModManager.Ui.Models;
using CatModManager.Ui.Plugins;

namespace CatModManager.Ui.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly IModScanner              _modScanner;
    private readonly IModManagementService    _modManagementService;
    private readonly IProcessService          _processService;
    private readonly IVfsOrchestrationService _vfsOrchestrator;
    private readonly IGameLaunchService       _gameLauncher;
    private readonly IFileService             _fileService;
    private readonly ICatPathService          _pathService;
    private readonly ILogService              _logService;
    private readonly IConfigService           _configService;

    /// <summary>Exposed for the dialogs that let the user edit a setting directly.</summary>
    public IConfigService ConfigService => _configService;

    /// <summary>Held for uninstall, which is a change to the game's inventory and not to a profile.</summary>
    private readonly IProfileService          _profileService;
    private readonly IGameService            _gameService;
    private readonly AppSessionState          _sessionState;
    private readonly PluginLoader             _pluginLoader;
    private readonly IGameSupportService      _gameSupports;
    private readonly UiExtensionHost?         _uiExtensionHost;

    public ProfileCoordinator         Profiles  { get; }
    public VfsLifecycleCoordinator    Vfs       { get; }
    public ModInstallationCoordinator Installer { get; }

    public GameManagerViewModel    GameManager    { get; }
    public ProfileManagerViewModel ProfileManager { get; }
    public GameConfigViewModel      GameConfig     { get; }
    public ModLibrary               Library        { get; } = new();
    public ModListViewModel         ModList        { get; }
    public ModInspectorViewModel    Inspector      { get; }
    public ToolLibrary              Tools          { get; }

    /// <summary>
    /// The plugin browser's state. Owned here rather than created on demand so the search results and
    /// the installed list survive closing the window. The view opens it — showing a window needs an
    /// owner, which is not something a view model should know about.
    /// </summary>
    /// <summary>Makes what the window of plugins shows, once the application is composed.</summary>
    public Func<PluginsViewModel>? NewPluginsView { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PluginCountSummary))]
    private int _pluginUpdates;

    partial void OnPluginUpdatesChanged(int value)
    {
        if (value > 0)
            StatusMessage = value == 1
                ? "A plugin has an update. See Tools ▸ Browse Plugins."
                : $"{value} plugins have updates. See Tools ▸ Browse Plugins.";
    }

    public bool HasActiveDownloads => _sessionState.ReadHasRunningDownloads?.Invoke() ?? false;

    public string AppDataPath => _pathService.BaseDataPath;

    [ObservableProperty] private string _statusMessage = "Ready";
    /// <summary>Every inspector tab, CMM's and plugins', in the order they are shown.</summary>
    public ObservableCollection<IInspectorTab>   InspectorTabs         { get; } = new();

    /// <summary>Every workspace screen, CMM's and plugins', in the order they are shown.</summary>
    public ObservableCollection<IWorkspaceTab>   WorkspaceTabs         { get; } = new();

    /// <summary>
    /// The blocks contributed into tabs that already exist, in reading order. Which tab each one
    /// lands in is its own answer, asked when the tab is built.
    /// </summary>
    public IReadOnlyList<IInspectorSection> InspectorSections =>
        _uiExtensionHost?.InspectorSections.OrderBy(s => s.Order).ToList()
        ?? (IReadOnlyList<IInspectorSection>)Array.Empty<IInspectorSection>();

    public IReadOnlyList<ISidebarSection>        SidebarSections         => _uiExtensionHost?.SidebarSections ?? Array.Empty<ISidebarSection>();
    public ObservableCollection<ISidebarAction>  SidebarActions        { get; } = new();
    public IReadOnlyList<IModActionEntry>        ModActions              => _uiExtensionHost?.ModActions ?? Array.Empty<IModActionEntry>();
    public IReadOnlyList<MenuGroup>              TopMenus                => _uiExtensionHost?.MenuActionsByMenu ?? Array.Empty<MenuGroup>();

    /// <summary>
    /// Every plugin that loaded, with what it contributed. Loading is done before the window exists,
    /// so this never changes while the app runs.
    /// </summary>
    public IReadOnlyList<LoadedPluginItem> LoadedPlugins =>
        _pluginLoader.LoadedPlugins
            .Select(p => new LoadedPluginItem(
                $"{p.Metadata.Name}  v{p.Metadata.Version}",
                _uiExtensionHost?.DescribeContributions(p.Metadata.Id) is { Length: > 0 } what
                    ? what
                    : "contributes nothing to the interface"))
            .ToList();

    public string PluginCountSummary =>
        (_pluginLoader.LoadedPlugins.Count == 1 ? "1 plugin" : $"{_pluginLoader.LoadedPlugins.Count} plugins")
        + PluginUpdates switch { 0 => "", 1 => " · 1 update", var several => $" · {several} updates" };

    public event Action? RequestClearFocus;

    /// <summary>
    /// Republishes a coordinator's notifications as our own, copying its status text into
    /// <see cref="StatusMessage"/> by value rather than passing the colliding name through.
    /// </summary>
    private void AdoptStatus(INotifyPropertyChanged source, Func<string> readStatus)
    {
        source.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(StatusMessage)) StatusMessage = readStatus();
            else OnPropertyChanged(e.PropertyName);
        };
    }

    /// <summary>Opens the recorded file decisions. Wired by the window.</summary>
    public Func<Task>? ManageDecisions { get; set; }

    /// <summary>What the user decided about files that appear in the game folder. Null when nothing
    /// registered a memory, which leaves the screens that read it closed.</summary>
    public IFileDecisionMemory? FileDecisions { get; }

    private readonly ModConflictIndex?     _conflicts;
    private readonly IOverwriteRegistry?   _overwrites;
    private readonly ICapturedFileService? _capturedFiles;

    /// <summary>The installation on screen, or zero when none is.</summary>
    public long CurrentGameId => GameManager.CurrentGame is { Id: > 0 } g ? g.Id : 0;

    public MainWindowViewModel(
        IModScanner              modScanner,
        IProfileService          profileService,
        IGameService             gameService,
        IModManagementService    modManagementService,
        IArchiveExtractor        archiveExtractor,
        IProcessService          processService,
        IVfsOrchestrationService vfsOrchestrator,
        IGameLaunchService       gameLauncher,
        IFileService             fileService,
        ICatPathService          pathService,
        ILogService              logService,
        IConfigService           configService,
        IGameSupportService      gameSupportService,
        IGameDiscoveryService    gameDiscoveryService,
        IGlobalToolService       globalToolService,
        AppSessionState          sessionState,
        PluginLoader             pluginLoader,
        UiExtensionHost?         uiExtensionHost = null,
        IFileDecisionMemory?     fileDecisions   = null,
        IOverwriteRegistry?      overwrites      = null,
        ICapturedFileService?    capturedFiles   = null,
        IConflictResolver?       conflictResolver = null)
    {
        _gameService          = gameService;
        _modScanner           = modScanner;
        _modManagementService = modManagementService;
        _processService       = processService;
        _vfsOrchestrator      = vfsOrchestrator;
        _gameLauncher         = gameLauncher;
        _fileService          = fileService;
        _pathService          = pathService;
        _logService           = logService;
        _configService        = configService;
        _profileService       = profileService;
        _sessionState         = sessionState;
        _gameSupports         = gameSupportService;
        _pluginLoader         = pluginLoader;
        _uiExtensionHost      = uiExtensionHost;
        FileDecisions         = fileDecisions;
        _overwrites           = overwrites;
        _capturedFiles        = capturedFiles;

        GameConfig = new GameConfigViewModel(gameSupportService, gameDiscoveryService, logService);
        ModList    = new ModListViewModel(new ModManagerStateAdapter(sessionState));
        Inspector  = new ModInspectorViewModel();
        Tools      = new ToolLibrary(processService, logService, globalToolService);

        Profiles  = new ProfileCoordinator(profileService, configService, logService, sessionState, () => GameConfig, () => Library, () => Tools, RefreshModMountPointDisplayNames, SyncActiveModsToState);
        Vfs       = new VfsLifecycleCoordinator(vfsOrchestrator, logService, () => GameConfig, () => Library, SyncActiveModsToState,
            fileDecisions,
            () => CurrentGameId,
            () => GameConfig.ModsFolderPath ?? "",
            () => ProfileManager.CurrentProfileName ?? "Default",
            () => ProfileManager.CurrentProfile?.Id ?? 0)
        {
            ModsChangedOnDisk = RefreshAdopting,
        };
        Installer = new ModInstallationCoordinator(modManagementService, modScanner, archiveExtractor, fileService, logService, sessionState, uiExtensionHost, () => GameConfig, () => Library,
            (mod, source) => { SyncActiveModsToState(); ProfileManager.AutoSave(); });

        // Forwarding a coordinator's PropertyChanged re-raises the *name* on this object, so a
        // coordinator property that shares a name with one of ours makes the binding re-read ours
        // and show its unchanged value. StatusMessage is the collision that exists; it is adopted
        // by value here, and every other name is passed through untouched.
        AdoptStatus(Vfs,       () => Vfs.StatusMessage);
        AdoptStatus(Installer, () => Installer.StatusMessage);

        ModList.ApplySavedSort(ParseSortColumn(_configService.Current.ModSortColumn),
                               _configService.Current.ModSortAscending);
        ModList.SortPreferenceChanged = (column, ascending) =>
        {
            _configService.Current.ModSortColumn    = column.ToString();
            _configService.Current.ModSortAscending = ascending;
            _configService.Save();
        };
        
        GameManager = new GameManagerViewModel(gameService, profileService, logService);
        GameManager.IsDeployed = gameId => _vfsOrchestrator.MountedOwners.Any(o => o?.GameId == gameId);

        ProfileManager = new ProfileManagerViewModel(profileService, configService, logService);
        ProfileManager.BuildSaveData  = () => Profiles.BuildCurrentProfile(ProfileManager.CurrentProfileName ?? "Untitled");
        ProfileManager.IsVfsMounted   = () => Vfs.IsVfsMounted;
        ProfileManager.PrepareCopy    = CopyCaptureFoldersAsync;
        ProfileManager.CopySaved      = RecordCaptureFoldersOfAsync;
        ProfileManager.DiscardWhatIsOnlyMine = DiscardOwnCaptureFoldersAsync;
        ProfileManager.DeletionEnded = TellWhatTheDeletionLeftAsync;
        ProfileManager.CurrentGameId  = () => GameManager.CurrentGame is { Id: > 0 } g ? g.Id : null;
        ProfileManager.ApplyProfile = Profiles.ApplyLoadedProfile;
        ProfileManager.ProfileLoaded = async _ =>
        {
            // Which rows are capture folders is not in the profile — it is in the registry, which
            // only a scan reads. Without one here the list is whatever was saved, and a capture
            // folder stays a mod until the user happens to press Refresh.
            await RefreshAdopting(null);

            Vfs.RefreshMountState();
        };

        // Switching game is: show its configuration, then open its profiles. In that order — the
        // profile's mod list is read against the game's inventory, and applying it over the previous
        // game's paths leaves the list looking empty.
        GameManager.GameActivated += async game =>
        {
            var saved = ProfileManager.LeaveScreen();
            Profiles.ApplyLoadedGame(game);
            Profiles.SaveLastOpened(game?.Id, null);
            await ProfileManager.OpenGameProfilesAsync(
                game?.Id == _configService.Current.LastGameId
                    ? _configService.Current.LastProfileId : null);
            await saved;

            Vfs.RefreshMountState();
        };

        GameConfig.SaveGame = () =>
        {
            SyncActiveModsToState();
            if (GameManager.CurrentGame is not { Id: > 0 } game) return;
            Profiles.ApplyConfigToGame(game);
            _ = GameManager.SaveCurrentGameAsync();
            PublishLibraryState();
        };
        GameConfig.Initialize();

        if (conflictResolver != null)
            _conflicts = new ModConflictIndex(conflictResolver, () => Library.AllMods);

        Library.AutoSave         = () => ProfileManager.AutoSave();
        Library.SuppressAutoSave = () => ProfileManager.SuppressAutoSave();
        Library.SyncActiveMods   = SyncActiveModsToState;
        Library.MountPointChanged = OnModMountPointChanged;

        Library.Changed += _sessionState.NotifyModsChanged;
        Inspector.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ModInspectorViewModel.Mod)) _sessionState.NotifyInspectedModChanged();
        };
        _sessionState.ReadInspectedMod = () => Inspector.Mod;
        _sessionState.InspectAction    = mod => Inspector.Mod = mod as Mod;

        Tools.IsVfsMounted   = () => Vfs.IsVfsMounted;
        Tools.EnsureMounted  = () => Vfs.HoldForLaunchAsync();
        Tools.RequestUnmount = hold => Vfs.ReleaseAfterLaunchAsync(hold);
        Tools.AutoSave = () => GameConfig.SaveGame?.Invoke();

        _sessionState.RequestInstallModAction = order =>
            Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
            {
                try { await Installer.InstallAsync(order); }
                catch (Exception ex) { _logService.LogError($"Install of '{order.Path}' failed", ex); }
            });

        _sessionState.SetLoadOrderAction = ordered =>
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                Library.ApplyLoadOrder(ordered.OfType<Mod>()));

        _sessionState.MoveModAction = (mod, onto) =>
        {
            if (mod is Mod moved && onto is Mod place) Library.MoveMod(moved, place);
        };
        _sessionState.HoldSavesAction = Library.HoldSaves;

        GameConfig.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(GameConfigViewModel.ResolvedGameDefinedMountPoints)) return;
            RefreshModMountPointDisplayNames();
            _sessionState.NotifyModsChanged();
        };

        _sessionState.ReadMountPoints  = () => GameConfig.EffectiveMountPoints
            .Select(mp => new MountPoint(mp.Id, mp.Name, mp.Path)).ToList();
        _sessionState.ReadIsMounted       = () => Vfs.IsVfsMounted;
        _sessionState.ReadIsGameMounted   = () => Vfs.IsGameMounted;
        _sessionState.ReadOpenGameId      = () => CurrentGameId is > 0 and var id ? id : null;
        _sessionState.SwitchGameAction    = GameManager.SwitchToAsync;
        _sessionState.SwitchProfileAction = ProfileManager.SwitchToAsync;
        _sessionState.MountAction         = () => SayWhyNot(Vfs.MountAsync());
        _sessionState.UnmountAction       = async () => (await Vfs.UnmountAsync()).IsSuccess;
        _sessionState.LaunchAction        = () => LaunchGameCommand.ExecuteAsync(null);
        _sessionState.InstallModAction    = path => Installer.InstallModAtMountPointAsync(path, null);
        PublishTheLibrary();
        _sessionState.ReadProfileSnapshot = SnapshotProfile;
        _sessionState.RescanModsAction = Refresh;
        _sessionState.RemoveModsAction = mods => AskAndRemoveAsync(mods.OfType<Mod>().Where(Library.AllMods.Contains).ToList());
        _sessionState.ChangeTogetherAction = change => Library.Batch(() => { change(); return true; });

        WireInspectorContract();

        _logService.OnLog += AddLog;
        RegisterOwnFolderTargets();
        Vfs.AdoptWhatIsAlreadyMounted();

        InitialLoadTask = Task.Run(async () =>
        {
            // Before the game, because loading one rebuilds the tools list and the global half has
            // to already be in hand — otherwise the first game opened shows no global tools until
            // something else causes a switch.
            await Tools.InitializeAsync();
            await GameManager.LoadInitialGameAsync(_configService.Current.LastGameId);
        });
    }

    /// <summary>
    /// The startup profile load, kicked off by the constructor. Exposed rather than fire-and-forget
    /// because it ends in RefreshListAsync, which clears AvailableProfiles and refills it from a
    /// snapshot of the profiles folder taken when the load began. Anything that adds a profile
    /// while it is still in flight gets erased by that clear — the snapshot predates it. Awaiting
    /// this is how a caller says "the list is settled" instead of hoping it is.
    /// </summary>
    public Task InitialLoadTask { get; }


    private ProfileSnapshot? SnapshotProfile()
    {
        if (GameManager.CurrentGame is not { Id: > 0 } game) return null;

        var support = GameConfig.ActiveGameSupport;
        return new ProfileSnapshot
        {
            Game = new ManagedGame(game.Id, game.DisplayName, IsOpen: true, support?.NexusDomain, support?.GameId),
            ProfileId = ProfileManager.CurrentProfile?.Id ?? 0,
            ProfileName = ProfileManager.CurrentProfileName ?? "Default",
            Definition = support?.GameId,
            ExecutablePath = GameConfig.GameExecutablePath ?? "",
            GameFolder = GameConfig.BaseFolderPath ?? "",
            MountPoints = GameConfig.EffectiveMountPoints,
            Mods = Library.AllMods
                .Select(m => new ProfileMod(m.Name, m.Version,
                    m.Groups.Where(g => g != Mod.NoGroup).ToList(), m.IsPinned, m.IsEnabled, m.MountPointId,
                    m.ModRootPath, m.IsOverwrite, m.AwaitsFirstInstall))
                .ToList(),
            PrivateFolders = new[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), _pathService.BaseDataPath,
                    GameConfig.ModsFolderPath, GameConfig.DownloadsFolderPath, GameConfig.WinePrefixPath,
                }
                .OfType<string>().ToList(),
        };
    }

    private void WireInspectorContract()
    {
        _sessionState.SetPinnedAction = (mod, pinned) =>
        {
            if (mod is Mod m) Library.SetPinned(m, pinned);
        };
        _sessionState.ReadConflicts        = ConflictsForAsync;
        _sessionState.PromoteCaptureAction = (mod, path) => OnCaptures(mod, path, PromoteCapturedAsync);
        _sessionState.ReturnCaptureAction  = (mod, path) => OnCaptures(mod, path, ReturnCapturedAsync);
        _sessionState.ShowStatusAction     = message => StatusMessage = message;
        _sessionState.ReadLogFilePath      = () => string.IsNullOrEmpty(_logService.LogFilePath) ? null : _logService.LogFilePath;

        Tools.Changed += _sessionState.NotifyToolsChanged;
        _sessionState.ReadTools        = () => Tools.Tools.OrderBy(t => t.IsGlobal).ToList<IExternalTool>();
        _sessionState.ReadToolStatus   = () => Tools.StatusMessage;
        _sessionState.AddToolAction    = Tools.AddBlankTool;
        _sessionState.RemoveToolAction = tool => Tools.RemoveTool(tool as ExternalTool);
        _sessionState.SaveToolsAction  = Tools.NotifyEdited;
        _sessionState.LaunchToolAction = tool => Tools.LaunchTool(tool as ExternalTool);
    }

    private async Task<IReadOnlyList<ModConflict>> ConflictsForAsync(IModInfo mod)
    {
        if (_conflicts == null || mod is not Mod m) return [];

        return (await _conflicts.ForAsync(m))
            .Select(c => new ModConflict(c.FilePath.Replace('\\', '/'), c.OtherModName, c.Type == ConflictType.Wins))
            .ToList();
    }

    private Task<bool> OnCaptures(IModInfo mod, string path, Func<Mod, string, Task<bool>> act)
    {
        if (mod is Mod { IsOverwrite: true } captures)
            return act(captures, path.Replace('/', Path.DirectorySeparatorChar));

        StatusMessage = $"'{mod.Name}' is not a capture folder.";
        return Task.FromResult(false);
    }

    /// <summary>Keeps what plugins read about games, profiles and the mount in step with the screen.</summary>
    private void PublishTheLibrary()
    {
        void Publish() => PublishLibraryState();

        GameManager.AvailableGames.CollectionChanged       += (_, _) => Publish();
        ProfileManager.AvailableProfiles.CollectionChanged += (_, _) => Publish();
        GameManager.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GameManagerViewModel.CurrentGame)) Publish();
        };
        ProfileManager.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ProfileManagerViewModel.CurrentProfile)) Publish();
        };
        Vfs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(VfsLifecycleCoordinator.IsVfsMounted)) _sessionState.NotifyMountChanged();
        };
    }

    private void PublishLibraryState() => _sessionState.NotifyLibraryChanged(
        GameManager.AvailableGames
            .Select(g =>
            {
                var support = _gameSupports.GetSupportById(g.GameSupportId);
                return new ManagedGame(g.Id, g.DisplayName, g.Id == GameManager.CurrentGame?.Id,
                    support?.NexusDomain, support?.GameId);
            }).ToList(),
        ProfileManager.AvailableProfiles
            .Select(p => new GameProfile(p.Id, p.Name, p.Id == ProfileManager.CurrentProfile?.Id)).ToList());

    private async Task<bool> SayWhyNot(Task<OperationResult> doing)
    {
        var result = await doing;
        if (!result.IsSuccess) StatusMessage = result.ErrorMessage;
        return result.IsSuccess;
    }

    private CancellationTokenSource? _launchWatch;

    /// <summary>
    /// Runs the game and, if it is seen, takes the mount down when it exits.
    ///
    /// The button stays live while the search for the game is open. A search is a guess with a
    /// deadline — a first Proton start compiles shaders past any window worth waiting — and a button
    /// greyed out for the length of that guess would leave the user with nothing to do but wait on
    /// it. Pressing LAUNCH again abandons the previous search and starts over.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LaunchGame()
    {
        if (GameConfig.ActiveGameSupport == null) { StatusMessage = "Select a game first."; return; }

        var previous = _launchWatch;
        var watch = _launchWatch = new CancellationTokenSource();
        previous?.Cancel();

        var hold = await Vfs.HoldForLaunchAsync();
        if (!hold.IsSuccess) { StatusMessage = $"Mount failed: {hold.ErrorMessage}"; return; }

        string warned = string.Concat((hold.Warnings ?? []).Select(w => " " + w));
        void Say(string status) => StatusMessage = status + warned;

        Say("Launching game...");
        try
        {
            // Built here so the reports land back on this thread: the sighting is made by whichever
            // thread is doing the polling.
            var phase = new Progress<LaunchPhase>(p =>
            {
                if (p == LaunchPhase.LookingForTheGame) Say("Launched \u2014 looking for the game...");
                else if (p == LaunchPhase.Playing) Say("Playing. Mounted until the game closes.");
            });

            var activeMods = Library.AllMods.Where(m => m.IsEnabled && m.IsUsable && !m.IsInstalling).ToList();
            var result = await _gameLauncher.LaunchGameAsync(GameConfig.GameExecutablePath, GameConfig.LaunchArguments, GameConfig.ActiveGameSupport, activeMods, GameConfig.BaseFolderPath, watch.Token, phase);

            if (!result.IsSuccess)
            {
                await Vfs.ReleaseAfterLaunchAsync(hold);
                Say($"Launch failed: {result.ErrorMessage}");
                return;
            }

            if (result.Value)
            {
                Say("Game closed.");
                await UnmountAfterPlaying(hold);
                if (StatusMessage?.EndsWith(warned, StringComparison.Ordinal) == false) Say(StatusMessage);
            }
            else
            {
                Say("Launched, but the game was never seen running \u2014 still mounted. Press LAUNCH to look again.");
                _logService.Log("Launch could not be confirmed; leaving the mount in place.");
            }
        }
        catch (OperationCanceledException)
        {
            // The newer launch owns the mount now, and it took its own hold. Releasing this one
            // leaves that hold standing.
            await Vfs.ReleaseAfterLaunchAsync(hold);
            _logService.Log("Gave up looking for the game; a newer launch took over.");
        }
        catch (Exception ex) { _logService.LogError("Launch failed", ex); Say($"Launch error: {ex.Message}"); }
    }

    /// <summary>
    /// Gives up the hold the launch took. Best effort: the game is already gone, so failing to
    /// unmount is worth reporting but not worth turning the launch into an error. Nothing is said
    /// when something else is still relying on the mount — it is still up on purpose.
    /// </summary>
    private async Task UnmountAfterPlaying(MountHold hold)
    {
        bool wasMounted = Vfs.IsVfsMounted;

        var res = await Vfs.ReleaseAfterLaunchAsync(hold);
        if (!res.IsSuccess)
        {
            StatusMessage = $"Game closed, but unmounting failed: {res.ErrorMessage}";
            return;
        }

        if (wasMounted && !Vfs.IsVfsMounted) StatusMessage = "Game closed — unmounted.";
    }

    [RelayCommand] private async Task AddMod(string? path = null) => await Installer.InstallModAtMountPointAsync(path ?? "", null);

    /// <summary>
    /// Asks whether the named mods should be uninstalled, given the other profiles of the game where
    /// any of them is enabled. Wired by the host, which owns the window a dialog needs. Unset,
    /// nothing is removed.
    /// </summary>
    public Func<IReadOnlyList<Mod>, IReadOnlyList<string>, Task<bool>>? ConfirmModRemoval;

    private readonly List<(string Title, string Detail)> _leftByDeletion = [];

    /// <summary>Shows the user something they have to know. Wired by the host.</summary>
    public Func<string, string, Task>? Tell;

    private async Task<bool> AskAndRemoveAsync(IReadOnlyList<Mod> asked)
    {
        var toRemove = asked.Where(m => !m.IsOverwrite).ToList();
        if (toRemove.Count == 0)
        {
            if (asked.Count > 0) StatusMessage = "A capture folder is only removed with its profile.";
            return false;
        }

        if (ConfirmModRemoval == null
            || !await ConfirmModRemoval(toRemove, await OtherProfilesEnablingAsync(toRemove))) return false;

        return await RemoveModsAsync(toRemove);
    }

    private async Task<IReadOnlyList<string>> OtherProfilesEnablingAsync(IReadOnlyList<Mod> mods)
    {
        if (GameManager.CurrentGame is not { Id: > 0 } game) return [];

        await ProfileManager.FinishSavesAsync();
        var paths = mods.Select(m => ModFolderReconciler.PathKey(m.ModRootPath)).ToHashSet(StringComparer.Ordinal);
        var names = new List<string>();
        foreach (var summary in await _profileService.ListProfilesAsync(game.Id))
        {
            if (summary.Id == ProfileManager.ShownProfileId
                || await _profileService.LoadProfileAsync(summary.Id) is not { } profile) continue;

            if (profile.Mods.Any(m => m.IsEnabled && paths.Contains(ModFolderReconciler.PathKey(m.ModRootPath))))
                names.Add(summary.Name);
        }
        return names;
    }

    private void DeleteModFiles(string path)
    {
        using var writes = Installer.Deployed?.Begin();
        IEnumerable<string> files =
            !_fileService.DirectoryExists(path) ? [path]
            : new DirectoryInfo(path).LinkTarget != null ? []
            : Directory.EnumerateFiles(path, "*", InstalledFiles.EveryFileButLinks);
        var deleting = writes == null ? [] : files.Select(writes.Writing).ToList();
        try
        {
            if (_fileService.DirectoryExists(path)) _fileService.DeleteDirectory(path, true);
            else if (_fileService.FileExists(path)) _fileService.DeleteFile(path);
        }
        finally
        {
            foreach (var deleted in deleting) deleted?.Dispose();
        }
    }

    /// <summary>
    /// Takes mods off the list, off the disk and out of the game's inventory.
    ///
    /// Nothing on screen offers this for a capture folder: what is in it exists nowhere else, and the
    /// way to get rid of one is to delete the profile it belongs to, or to empty it by hand.
    /// </summary>
    /// <returns>False when something went wrong, which is also logged and shown.</returns>
    public async Task<bool> RemoveModsAsync(IReadOnlyList<Mod> toRemove)
    {
        if (toRemove.Count == 0) return true;
        try
        {
            using (ProfileManager.SuppressAutoSave())
            {
                foreach (var mod in toRemove)
                {
                    Library.AllMods.Remove(mod);

                    // Only ever delete inside the mods folder. A mod whose install never finished
                    // still carries the source archive as its ModRootPath, and deleting that wipes
                    // the user's download — the archive they would need to install it again.
                    if (!IsInsideModsFolder(mod.ModRootPath))
                        _logService.Log($"Removed '{mod.Name}' without deleting anything: " +
                                        $"'{mod.ModRootPath}' is outside the mods folder.");
                    else
                        await Task.Run(() => DeleteModFiles(mod.ModRootPath));

                    if (GameManager.CurrentGame is { Id: > 0 } game && !string.IsNullOrEmpty(mod.ModRootPath))
                    {
                        await _profileService.UninstallModAsync(game.Id, mod.ModRootPath);

                        if (_overwrites != null)
                            await _overwrites.ForgetAsync(game.Id, mod.ModRootPath);
                    }
                }
                Library.UpdatePriorities();
            }
            Library.NotifyChanged();
            ProfileManager.AutoSave();
            return true;
        }
        catch (Exception ex)
        {
            _logService.LogError("Remove error", ex);
            StatusMessage = $"ERROR: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Takes off the disk the capture folders that are the open profile's alone: those recorded as
    /// its own, listed or not, and those nobody owns that no other profile lists. One outside the
    /// mods folder is not deleted, and is the user's from then on.
    /// </summary>
    /// <returns>
    /// False at the first folder that cannot be deleted, which stays in the profile's list so that
    /// deleting the profile can be tried again.
    /// </returns>
    private async Task<bool> DiscardOwnCaptureFoldersAsync()
    {
        _leftByDeletion.Clear();
        if (ProfileManager.CurrentProfile?.Id is not { } profileId) return true;

        var recorded = _overwrites == null ? [] : await _overwrites.OwnersAsync();
        var owners = recorded.ToLookup(o => o.Path, o => o.ProfileId, StringComparer.OrdinalIgnoreCase);
        var shown = Library.AllMods.Where(m => m.IsOverwrite && !string.IsNullOrEmpty(m.ModRootPath))
            .ToLookup(m => ModFolderReconciler.PathKey(m.ModRootPath), StringComparer.OrdinalIgnoreCase);

        var folders = shown.Select(g => g.Key)
            .Union(owners.Where(g => g.Contains(profileId)).Select(g => g.Key), StringComparer.OrdinalIgnoreCase)
            .ToList();
        var gameIds = GameManager.AvailableGames.Select(g => g.Id).Append(CurrentGameId).Distinct().ToList();
        HashSet<string>? listedElsewhere = null;
        var outside = new List<string>();

        foreach (var folder in folders)
        {
            if (owners[folder].Any(id => id != profileId)) continue;
            if (!owners[folder].Any()
                && (listedElsewhere ??= await ListedByOtherProfilesAsync(profileId)).Contains(folder)) continue;

            if (_fileService.DirectoryExists(folder))
            {
                if (!IsInsideModsFolder(folder))
                {
                    outside.Add(folder);
                    continue;
                }

                try { await Task.Run(() => _fileService.DeleteDirectory(folder, true)); }
                catch (Exception ex)
                {
                    _logService.LogError($"Could not delete the capture folder '{folder}'", ex);
                    await KeepInTheListAsync(profileId, folder, shown[folder].FirstOrDefault()?.MountPointId);
                    _leftByDeletion.Add(("Profile not deleted",
                        $"The capture folder '{folder}' could not be deleted: {ex.Message}\n\n" +
                        "The profile was kept, so that you can try again."));
                    return false;
                }
            }

            await ForgetCaptureFolderAsync(folder, gameIds);
            foreach (var mod in shown[folder]) Library.AllMods.Remove(mod);
        }

        foreach (var folder in outside)
        {
            if ((listedElsewhere ??= await ListedByOtherProfilesAsync(profileId)).Contains(folder))
            {
                if (_overwrites != null) await _overwrites.DisownAsync(profileId, folder);
            }
            else await ForgetCaptureFolderAsync(folder, gameIds);

            _leftByDeletion.Add(("A capture folder was kept",
                $"'{folder}' is outside the mods folder, so it was not deleted."));
        }

        Library.UpdatePriorities();
        Library.NotifyChanged();
        return true;
    }

    private async Task ForgetCaptureFolderAsync(string folder, IReadOnlyList<long> gameIds)
    {
        foreach (var gameId in gameIds)
        {
            await _profileService.UninstallModAsync(gameId, folder);
            if (_overwrites != null) await _overwrites.ForgetAsync(gameId, folder);
        }
    }

    /// <summary>
    /// Makes sure the profile lists the folder, and is recorded as its owner. One it did not list
    /// enters disabled: it was not being deployed, and a failed deletion must not start deploying it.
    /// </summary>
    private async Task KeepInTheListAsync(long profileId, string folder, string? mountPointId)
    {
        if (_overwrites == null) return;

        mountPointId ??= (await _overwrites.LoadAsync(CurrentGameId)).GetValueOrDefault(folder) ?? "";
        await _overwrites.RegisterAsync(CurrentGameId, folder, mountPointId, profileId);
        await _profileService.AddCaptureFolderAsync(profileId, folder, mountPointId, enabled: false);
    }

    private async Task TellWhatTheDeletionLeftAsync()
    {
        foreach (var (title, detail) in _leftByDeletion)
        {
            _logService.Log(detail);
            StatusMessage = detail;
            if (Tell != null) await Tell(title, detail);
        }

        _leftByDeletion.Clear();
    }

    private async Task<HashSet<string>> ListedByOtherProfilesAsync(long profileId)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var summary in await _profileService.ListAllProfilesAsync())
        {
            if (summary.Id == profileId || await _profileService.LoadProfileAsync(summary.Id) is not { } profile)
                continue;
            paths.UnionWith(profile.Mods.Select(m => ModFolderReconciler.PathKey(m.ModRootPath)));
        }
        return paths;
    }

    /// <summary>
    /// Gives a profile copy its own capture folders, files and all.
    ///
    /// New <see cref="Mod"/> rows rather than edits: the copy is built from the list on screen and
    /// holds the very same objects, so changing one would move the open profile's folder too.
    /// </summary>
    private async Task CopyCaptureFoldersAsync(Profile copy)
    {
        string? modsFolder = GameConfig.ModsFolderPath;
        if (string.IsNullOrWhiteSpace(modsFolder)) return;

        for (int i = 0; i < copy.Mods.Count; i++)
        {
            var source = copy.Mods[i];
            if (!source.IsOverwrite || string.IsNullOrEmpty(source.ModRootPath)) continue;

            string mountPointId = source.MountPointId ?? "";
            string path = await _vfsOrchestrator.CaptureFolderForAsync(
                modsFolder, new MountOwner(copy.GameId ?? 0, copy.Name), mountPointId, unused: true);

            if (_fileService.DirectoryExists(source.ModRootPath))
                await Task.Run(() => _fileService.CopyDirectory(source.ModRootPath, path));

            copy.Mods[i] = new Mod(Path.GetFileName(path), path, source.Priority,
                                   source.Group, source.Version)
            {
                MountPointId = source.MountPointId,
                IsEnabled    = source.IsEnabled,
                IsOverwrite  = true,
                IsPinned     = true,
            };

            if (_overwrites != null && copy.GameId is { } gameId)
                await _overwrites.RegisterAsync(gameId, path, mountPointId);
        }
    }

    private async Task RecordCaptureFoldersOfAsync(Profile copy, long profileId)
    {
        if (_overwrites == null || copy.GameId is not { } gameId) return;

        foreach (var folder in copy.Mods.Where(m => m.IsOverwrite && !string.IsNullOrEmpty(m.ModRootPath)))
            await _overwrites.RegisterAsync(gameId, folder.ModRootPath, folder.MountPointId ?? "", profileId);
    }

    /// <summary>
    /// Whether <paramref name="path"/> lives inside the configured mods folder. Compared on full,
    /// separator-terminated paths so that a sibling folder sharing a name prefix — "…/mods_backup"
    /// next to "…/mods" — is not mistaken for being inside it.
    /// </summary>
    internal bool IsInsideModsFolder(string? path) => IsInside(GameConfig.ModsFolderPath, path);

    private static bool IsInside(string? modsFolder, string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(modsFolder)) return false;

        try
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modsFolder))
                          + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(root, StringComparison.Ordinal);
        }
        catch { return false; }
    }

    /// <summary>
    /// Reads <paramref name="folder"/> and works out what would change, without changing anything.
    /// Returns null when the folder is unusable. The result is for the game and profile open now:
    /// <see cref="ApplyModFolderScan"/> discards it once either has changed.
    /// </summary>
    public async Task<ModReconcileResult?> ScanModsFolderAsync(
        string? folder, IReadOnlyCollection<string>? adopt = null)
    {
        if (string.IsNullOrWhiteSpace(folder) || !_fileService.DirectoryExists(folder))
        {
            // Bailing out rather than reconciling against nothing. An unreadable or unset folder
            // scans as empty, which is indistinguishable from "every mod was deleted" — and acting
            // on that would wipe the list over a typo in a path.
            StatusMessage = "Mods folder is not set or does not exist — nothing to scan.";
            return null;
        }

        var startedFor = OpenNow;
        var scanned = (await _modScanner.ScanDirectoryAsync(folder)).ToList();

        var overwrites = _overwrites != null && startedFor.GameId > 0
            ? await _overwrites.LoadAsync(startedFor.GameId)
            : null;

        var existing = Library.AllMods.ToList();
        string? unproven = existing.Any(m => !m.IsInstalling && IsInside(folder, m.ModRootPath))
            ? WhyNothingIsProvenGone(folder, adopt)
            : null;

        return ModFolderReconciler.Reconcile(existing, scanned, overwrites, adopt, removeMissing: unproven == null)
            with
            {
                StartedFor = startedFor,
                NothingRemovedBecause = unproven == null
                    ? null
                    : $"The mods folder {unproven}, so nothing was removed from the list: {folder}",
            };
    }

    /// <summary>
    /// An empty or unreadable folder is what a drive that did not mount leaves. The capture folders
    /// an unmount has just filled do not count: it creates them in whatever it finds there.
    /// </summary>
    /// <returns>What is wrong with the folder, or null when what it lacks really is gone.</returns>
    private string? WhyNothingIsProvenGone(string folder, IReadOnlyCollection<string>? adopt)
    {
        var justFilled = (adopt ?? []).Select(ModFolderReconciler.PathKey).ToHashSet(StringComparer.Ordinal);
        try
        {
            return _fileService.GetDirectories(folder).Concat(_fileService.GetFiles(folder, "*"))
                               .All(entry => justFilled.Contains(ModFolderReconciler.PathKey(entry)))
                ? "is empty"
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"could not be read ({ex.Message})";
        }
    }

    private (long GameId, long? ProfileId) OpenNow => (CurrentGameId, ProfileManager.ShownProfileId);

    /// <summary>Whether the game or the profile changed since the scan began.</summary>
    public bool IsStale(ModReconcileResult scan) => scan.StartedFor is { } startedFor && startedFor != OpenNow;

    /// <summary>
    /// Called right after the game folders were filled in for this profile — by picking the
    /// executable, or by auto-detect. Until now those two paths only wrote the text boxes, so a game
    /// that already had mods came up with an empty list and looked like the mods had been lost.
    ///
    /// Saving the game first is what makes the folders findable at all; reloading the profile then
    /// brings back everything already installed for that game, and only then is the folder scanned,
    /// so mods dropped in by hand are picked up as well.
    ///
    /// Applied without confirming, unlike choosing the mods folder by hand: nothing is being
    /// replaced here — the list was empty a moment ago.
    /// </summary>
    public async Task AdoptGameFoldersAsync()
    {
        if (GameManager.CurrentGame is { Id: > 0 } game)
        {
            Profiles.ApplyConfigToGame(game);
            await GameManager.SaveCurrentGameAsync();
        }

        if (ProfileManager.CurrentProfile == null) return;

        await ProfileManager.SaveProfile();
        await ProfileManager.ReloadCurrentAsync();

        if (await ScanModsFolderAsync(GameConfig.ModsFolderPath) is { } result)
            ApplyModFolderScan(result);
    }

    /// <summary>Commits the outcome of <see cref="ScanModsFolderAsync"/> to the list and the profile.</summary>
    public void ApplyModFolderScan(ModReconcileResult result)
    {
        if (IsStale(result))
        {
            _logService.Log("Mods folder scan discarded: the game or the profile changed while it was pending.");
            return;
        }

        ApplyChanges(result);
        ForgetGoneMods(result.Removed);

        if (result.NothingRemovedBecause is { } why)
        {
            StatusMessage = why;
            _logService.Log(why);
        }
    }

    /// <summary>
    /// The game forgets the mods a scan found gone, unless another profile has them. Queued behind
    /// the saves, so that none taken before the scan brings them back.
    /// </summary>
    private void ForgetGoneMods(IReadOnlyList<Mod> removed)
    {
        if (removed.Count == 0 || CurrentGameId is not (> 0 and var gameId)) return;
        if (ProfileManager.ShownProfileId is not { } profileId) return;

        var paths = removed.Select(m => m.ModRootPath).ToList();
        _ = ProfileManager.AfterSaves(() => _profileService.ForgetGoneModsAsync(gameId, profileId, paths));
    }

    private void ApplyChanges(ModReconcileResult result)
    {
        if (result.Added.Count == 0 && result.Removed.Count == 0)
        {
            // The scan still learned which rows are capture folders, and that is written onto rows
            // already in the list: nothing was added or removed, and what each row is changed.
            Library.NotifyChanged();
            StatusMessage = $"Up to date, {Library.AllMods.Installed().Count()} mods.";
            return;
        }

        // A save of the list half refilled would lose the order and the state of the missing mods.
        using (Library.HoldSaves())
        using (Library.SuppressUpdates())
        {
            Library.AllMods.Clear();
            foreach (var mod in result.Mods)
                Library.AllMods.Add(mod);
        }

        Library.EnforcePinnedBand();
        Library.UpdatePriorities();
        Library.NotifyChanged();
        RefreshModMountPointDisplayNames();
        ProfileManager.AutoSave();

        StatusMessage = $"{result.Added.Count} added, {result.Removed.Count} removed.";
        _logService.Log($"Mods folder scan: {result.Added.Count} added, {result.Removed.Count} removed.");
    }

    /// <summary>
    /// Re-reads the mods folder and reconciles it with the profile: picks up mods added by hand,
    /// drops rows whose folder is gone, and leaves everything else exactly as the user arranged it.
    ///
    /// Applied without confirming, unlike changing the folder. Here the folder has not moved, so a
    /// removal means that mod really was deleted from under the app — reporting it is the point.
    /// </summary>
    [RelayCommand]
    private Task Refresh() => RefreshAdopting(null);

    /// <summary>
    /// A refresh that is allowed to take the given capture folders into the list. Called by the
    /// mount that just filled them, which is the one moment a capture folder is this profile's.
    /// </summary>
    private async Task RefreshAdopting(IReadOnlyCollection<string>? adopt)
    {
        if (await ScanModsFolderAsync(GameConfig.ModsFolderPath, adopt) is { } result)
            ApplyModFolderScan(result);

        if (adopt == null) return;

        // Whoever unmounted expects the adopted folder to be in the profile. Closing waits for it
        // separately, with a limit: waiting here would hold the window on a save that hangs.
        var saved = ProfileManager.SaveProfile();
        if (!_closing) await saved;
    }
    [RelayCommand] private void ClearFocus() => RequestClearFocus?.Invoke();
    [RelayCommand] private void DeleteMountPoint(MountPointDef? mp) { if (mp != null) GameConfig.UserMountPoints.Remove(mp); }
    [RelayCommand]
    private async Task ExecuteSidebarAction(ISidebarAction? action)
    {
        if (action == null) return;

        try { await action.ExecuteAsync(); }
        catch (Exception ex)
        {
            _logService.LogError($"Sidebar action '{action.Label}' failed", ex);
            StatusMessage = $"ERROR: {ex.Message}";
        }
    }

    public Task OpenFolder(string path) => _processService.OpenFolderAsync(path);

    /// <summary>Every folder worth offering, ours and the plugins', in the order they asked for.</summary>
    public ObservableCollection<IFolderTarget> FolderTargets =>
        _uiExtensionHost?.FolderTargets ?? _noFolderTargets;

    private readonly ObservableCollection<IFolderTarget> _noFolderTargets = new();

    /// <summary>Opens a path a control already has in hand, such as the field it sits beside.</summary>
    [RelayCommand]
    private async Task OpenPath(string? path)
    {
        if (!string.IsNullOrEmpty(path)) await _processService.OpenFolderAsync(path);
    }

    [RelayCommand]
    private async Task OpenFolderTarget(IFolderTarget? target)
    {
        if (target?.Path is not { Length: > 0 } path)
        {
            StatusMessage = $"{target?.Label ?? "That folder"} has no path yet.";
            return;
        }
        await _processService.OpenFolderAsync(path);
    }

    /// <summary>
    /// CMM's own folders, registered through the same registrar a plugin uses. The shell has no
    /// second way in: a folder nobody contributed does not appear, ours included.
    /// </summary>
    private void RegisterOwnFolderTargets()
    {
        if (_uiExtensionHost is not { } host) return;

        host.RegisterFolderTarget(new FolderTarget("Game folder", () => GameConfig.BaseFolderPath, 10));
        host.RegisterFolderTarget(new FolderTarget("Game data",   ResolveGameDataFolder,            20));
        host.RegisterFolderTarget(new FolderTarget("Mods",        () => GameConfig.ModsFolderPath,  30));
        host.RegisterFolderTarget(new FolderTarget("Backup",      () => GameConfig.BackupFolderPath, 40));
        host.RegisterFolderTarget(new FolderTarget("Downloads",   () => GameConfig.DownloadsFolderPath, 50));
        host.RegisterFolderTarget(new FolderTarget("App data",    () => _pathService.BaseDataPath,  60));

        host.RegisterFolderTarget(new FolderTarget("Logs",        () => _logService.LogFilePath,    70));

        GameConfig.UserMountPoints.CollectionChanged += (_, _) => RefreshMountPointFolderTargets();
        GameConfig.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(GameConfigViewModel.ResolvedGameDefinedMountPoints)
                              or nameof(GameConfigViewModel.BaseFolderPath))
                RefreshMountPointFolderTargets();
        };

        RefreshMountPointFolderTargets();
    }

    /// <summary>
    /// The game's mount points as folders to open. A group rather than seven registrations: which
    /// ones exist is the game's answer, and it changes when the game does.
    /// </summary>
    private void RefreshMountPointFolderTargets()
    {
        if (_uiExtensionHost is not { } host) return;

        var points = GameConfig.ResolvedGameDefinedMountPoints.Concat(GameConfig.UserMountPoints);

        host.SetFolderTargetGroup("mount-points", points
            .Select(mp => new FolderTarget(mp.Name, () => mp.ResolveAbsolute(GameConfig.BaseFolderPath), 80))
            .ToList());
    }

    private string? ResolveGameDataFolder()
    {
        var points = GameConfig.EffectiveMountPoints;
        return points.Count == 0
            ? GameConfig.BaseFolderPath
            : points[0].ResolveAbsolute(GameConfig.BaseFolderPath);
    }

    [RelayCommand] private async Task OpenGameExecutableFolder() =>
        await _processService.OpenFolderAsync(!string.IsNullOrEmpty(GameConfig.GameExecutablePath)
            ? Path.GetDirectoryName(GameConfig.GameExecutablePath) ?? "" : "");

    /// <summary>
    /// Turns a captured entry into a mod of its own, named after the entry. The name is the user's
    /// to change from the Info tab, which is why nothing is asked here.
    /// </summary>
    private async Task<bool> PromoteCapturedAsync(Mod overwrite, string relPath)
    {
        if (_capturedFiles == null) return false;

        string? modsFolder = GameConfig.ModsFolderPath;
        if (string.IsNullOrWhiteSpace(modsFolder))
        {
            StatusMessage = "Mods folder is not set.";
            return false;
        }

        var result = await _capturedFiles.PromoteAsync(
            overwrite.ModRootPath, relPath, modsFolder, Path.GetFileNameWithoutExtension(relPath));

        if (!result.IsSuccess) { StatusMessage = result.ErrorMessage ?? "Could not promote."; return false; }

        if (await ScanModsFolderAsync(modsFolder) is { } scan) ApplyModFolderScan(scan);
        CapturesChanged();
        StatusMessage = string.Join(' ', result.Warnings.Prepend($"'{relPath}' is a mod of its own now."));
        return true;
    }

    /// <summary>Puts a captured entry back where it was taken from, and forgets the rule.</summary>
    private async Task<bool> ReturnCapturedAsync(Mod overwrite, string relPath)
    {
        if (_capturedFiles == null) return false;

        if (CurrentGameId == 0) { StatusMessage = "No installation is open."; return false; }

        var mountPoint = ModMountPoint.Find(overwrite.MountPointId, GameConfig.EffectiveMountPoints, mp => mp.Id);
        if (mountPoint == null)
        {
            StatusMessage = $"'{overwrite.Name}' does not say which mount point it captured from.";
            return false;
        }

        var result = await _capturedFiles.ReturnToOriginAsync(
            CurrentGameId, overwrite.ModRootPath, relPath,
            mountPoint.ResolveAbsolute(GameConfig.BaseFolderPath));

        if (!result.IsSuccess) { StatusMessage = result.ErrorMessage ?? "Could not return the file."; return false; }

        CapturesChanged();
        StatusMessage = string.Join(' ', result.Warnings.Prepend($"'{relPath}' is back in the game folder."));
        return true;
    }

    private void CapturesChanged()
    {
        _conflicts?.Invalidate();
        _sessionState.NotifyModsChanged();
    }

    /// <summary>
    /// Settles a mod that was just given another mount point. Naming the first one is stored as
    /// null, the value the mount reads as "the default", so the mod follows whichever is first,
    /// unless the game remembers another for it and null would read as "no choice".
    /// </summary>
    private void OnModMountPointChanged(Mod mod)
    {
        var points = GameConfig.EffectiveMountPoints;
        if (points.Count > 0 && string.Equals(mod.MountPointId, points[0].Id, StringComparison.OrdinalIgnoreCase)
            && !ProfileCoordinator.RemembersAnother(mod, points))
        {
            mod.MountPointId = null;
            return;
        }

        ShowMountPointName(mod, points);
    }

    public void RefreshModMountPointDisplayNames()
    {
        foreach (var mod in Library.AllMods) ShowMountPointName(mod, GameConfig.EffectiveMountPoints);
    }

    private static void ShowMountPointName(Mod mod, IReadOnlyList<MountPointDef> points)
    {
        var id = mod.MountPointId;
        mod.MountPointDisplayName = string.IsNullOrEmpty(id)
            ? null
            : points.FirstOrDefault(mp => string.Equals(mp.Id, id, StringComparison.OrdinalIgnoreCase))?.Name ?? id;
    }

    /// <summary>
    /// Everything that changes which mods reach the game folder, and in what order, comes through
    /// here — reordering, enabling, installing, removing, rescanning. Which is exactly the list of
    /// things that can change who overwrites whom, so the conflict index is dropped here and nowhere
    /// else. Nothing is recomputed until the Files tab asks.
    /// </summary>
    private void SyncActiveModsToState()
    {
        _conflicts?.Invalidate();

        var active = Library.AllMods.Where(m => m.IsEnabled && m.IsUsable && !m.IsInstalling).OrderBy(m => m.Priority).ToList();
        _sessionState.ActiveMods = active;
        _sessionState.AllMods    = Library.AllMods.ToList();
        _sessionState.NexusDomain = GameConfig.ActiveGameSupport?.NexusDomain;
        _sessionState.SteamAppId = GameConfig.ActiveGameSupport?.SteamAppId ?? 0;
        _sessionState.GameId = GameConfig.ActiveGameSupport?.GameId;
        _sessionState.ModsFolderPath = GameConfig.ModsFolderPath;
        _sessionState.DataFolderPath = GameConfig.BaseFolderPath;
        _sessionState.DownloadsFolderPath = GameConfig.DownloadsFolderPath;
        _sessionState.GameExecutablePath = GameConfig.GameExecutablePath;
        _sessionState.WinePrefixPath = GameConfig.WinePrefixPath;
        _sessionState.CurrentProfileName = ProfileManager.CurrentProfileName;
    }

    private void AddLog(LogEntry entry)
    {
        if (!Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => AddLog(entry));
            return;
        }

        _sessionState.NotifyLogged(new LogLine(entry.Text, entry.Level == LogLevel.Error));
    }

    /// <summary>
    /// Records a failure raised by code that only has the view model to hand — the plugin context
    /// menu, which runs third-party actions and can only otherwise report into the status bar, where
    /// the next action erases it.
    /// </summary>
    public void LogError(string message, Exception ex) => _logService.LogError(message, ex);

    /// <summary>
    /// The stored column name, or Priority when it is not one this version knows — a config written
    /// by another version, or by hand, is not a reason to fail to start.
    /// </summary>
    private static ModSortColumn ParseSortColumn(string? stored) =>
        Enum.TryParse<ModSortColumn>(stored, ignoreCase: true, out var column) ? column : ModSortColumn.Priority;

    /// <summary>
    /// What is mounted, named the way the user named it. Falls back to whichever half is known: a
    /// mount adopted from an earlier session can outlive the game that made it being open.
    /// </summary>
    private string WhatIsMounted()
    {
        string? game    = GameManager.CurrentGame?.DisplayName;
        string? profile = ProfileManager.CurrentProfile?.Name;

        if (game != null && profile != null) return $"{game} with the profile {profile}";
        return game ?? profile ?? "A game";
    }

    private bool _closing;

    private async Task WaitForSavesAsync()
    {
        var saves = ProfileManager.FinishSavesAsync();
        if (await Task.WhenAny(saves, Task.Delay(SaveLimitOnClose)) != saves)
            _logService.Log($"Closing without waiting any longer for a save that has not finished " +
                            $"after {SaveLimitOnClose.TotalSeconds:0.##} seconds.");
    }

    /// <summary>How long closing waits for the saves already asked for before it gives up on them.</summary>
    internal TimeSpan SaveLimitOnClose { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Everything that has to happen before the window goes. Never throws: the caller is a window
    /// event handler, which is void, so an exception escaping here ends the process rather than
    /// reaching anyone — the window disappears and the log's last line is whatever came before.
    /// </summary>
    /// <returns>False when the user chose to stay, with nothing shut down yet.</returns>
    public async Task<bool> Shutdown()
    {
        _logService.Log("Shutdown detected...");
        try
        {
            _closing = true;
            if (!await Vfs.CloseOutAsync(WhatIsMounted()))
            {
                _closing = false;
                return false;
            }

            if (_sessionState.StopDownloads is { } stop) await stop();
            await _pluginLoader.ShutdownAllAsync();
            Installer.CancelAll();
            await Installer.WaitForTasks();
            await WaitForSavesAsync();
            Profiles.SaveLastOpened(GameManager.CurrentGame?.Id, ProfileManager.CurrentProfile?.Id);
        }
        catch (Exception ex) { _logService.LogError("Shutdown did not finish", ex); }
        return true;
    }
}

