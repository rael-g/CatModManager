using CatModManager.Tests.Support;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using CatModManager.Ui.ViewModels;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.Core.Vfs;
using CatModManager.VirtualFileSystem;
using CatModManager.PluginSdk;
namespace CatModManager.Tests.Ui.ViewModels;

[Integration]
public class MainWindowViewModelTests : IDisposable
{
    private readonly string _tempDir;
    private readonly MockModScanner _mockScanner;
    private readonly Support.FakeProfileService _mockProfileService;
    private readonly MockFileService _mockFileService;
    private readonly MockProcessService _mockProcessService;
    private readonly MockModManagementService _mockModManagementService;
    private readonly ICatPathService _pathService;
    private readonly ILogService _logService;
    private readonly MockConfigService _mockConfigService;
    private readonly MockGameSupportService _mockGameSupportService;
    private readonly MockVfsOrchestrationService _mockVfsService;
    private readonly FakeOverwriteRegistry _overwrites = new();

    public MainWindowViewModelTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "CMM_VmFinal_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        
        _logService = new LogService("");
        
        string appData = Path.Combine(_tempDir, "AppData");
        Directory.CreateDirectory(appData);
        _pathService = new MockPathService { BaseDataPath = appData };

        _mockConfigService = new MockConfigService();
        _mockGameSupportService = new MockGameSupportService();

        _mockScanner = new MockModScanner();
        _mockProfileService = new Support.FakeProfileService();
        _mockFileService = new MockFileService();
        _mockProcessService = new MockProcessService();
        _mockModManagementService = new MockModManagementService();
        _mockVfsService = new MockVfsOrchestrationService();
    }

    private MainWindowViewModel CreateViewModel()
    {
        return new MainWindowViewModel(
            _mockScanner, 
            _mockProfileService, 
            new Support.FakeGameService(),
            _mockModManagementService, 
            new LibArchiveExtractor(),
            _mockProcessService,
            _mockVfsService,
            new GameLaunchService(_mockProcessService, _logService),
            _mockFileService,
            _pathService,
            _logService,
            _mockConfigService,
            _mockGameSupportService,
            new GameDiscoveryService(_mockGameSupportService, Enumerable.Empty<IGameScanner>()),
            new FakeGlobalToolService(),
            new CatModManager.Ui.Plugins.AppSessionState(),
            new MockPluginLoader(),
            overwrites: _overwrites);
    }

    /// <summary>
    /// An unreachable mods folder scans as empty, and an empty scan is indistinguishable from "the
    /// user deleted every mod". Acting on it removes every mod from the list, and saving the profile
    /// then drops their inventory rows for good — a library on an external drive that did not come
    /// up would be enough.
    /// </summary>
    [Fact]
    public async Task AnUnreachableModsFolderIsNotScannedAsAnEmptyOne()
    {
        var vm = CreateViewModel();
        await vm.InitialLoadTask;

        vm.ModList.AllMods.Add(new Mod { Name = "KeepMe", ModRootPath = Path.Combine(_tempDir, "mods", "KeepMe") });

        _mockFileService.ForceExists = false;
        Assert.Null(await vm.ScanModsFolderAsync(Path.Combine(_tempDir, "mods")));
        Assert.Single(vm.ModList.AllMods);

        _mockFileService.ForceExists = true;
        var scan = await vm.ScanModsFolderAsync(Path.Combine(_tempDir, "mods"));
        Assert.Equal("KeepMe", Assert.Single(scan!.Value.Removed).Name);
    }

    /// <summary>
    /// Which rows are capture folders is not in the profile — it comes from the overwrite registry,
    /// which the scan reads, and it is written onto rows the list already has. A scan that adds and
    /// removes nothing still changes what those rows are, and returning early from it left them
    /// among the mods and the overrides screen empty.
    /// </summary>
    [Fact]
    public async Task AScanThatChangedNothingStillMovesACaptureFolderToItsScreen()
    {
        var vm = CreateViewModel();
        await vm.InitialLoadTask;

        var folder = new Mod { Name = "kept files", ModRootPath = Path.Combine(_tempDir, "mods", "ovr") };
        vm.ModList.AllMods.Add(folder);
        vm.ModList.RebuildDisplayedMods();
        Assert.Single(vm.ModList.DisplayedMods);

        folder.IsOverwrite = true;
        vm.ApplyModFolderScan(new ModReconcileResult([folder], [], []));

        Assert.Equal([folder], vm.Overrides.Folders);
        Assert.Empty(vm.ModList.DisplayedMods);
    }

    /// <summary>
    /// A capture folder that left its profile was on disk and in the registry, and so was recognised
    /// by every scan and adopted by none — the screen that exists to show it never saw it, and there
    /// was no way back through the UI. One save of a list that did not have it is enough to get
    /// there, and it is where his RE requiem profile already was.
    /// </summary>
    [Fact]
    public async Task ACaptureFolderNoProfileClaimsIsTakenBackByTheOneThatFindsIt()
    {
        var vm = CreateViewModel();
        await vm.InitialLoadTask;

        _mockFileService.ForceExists = true;
        vm.GameManager.CurrentGame = new Game { Id = 7, DisplayName = "RE" };

        string mods = Path.Combine(_tempDir, "mods");
        string ovr  = ModFolderReconciler.PathKey(Path.Combine(mods, "[overwrite] Default — data"));

        _mockScanner.ModsToReturn = [new Mod { Name = "[overwrite] Default — data", ModRootPath = ovr }];
        _overwrites.RegisterUnowned(vm.CurrentGameId, ovr, "data");

        var scan = await vm.ScanModsFolderAsync(mods);
        vm.ApplyModFolderScan(scan!.Value);

        Assert.Equal([ovr], vm.Overrides.Folders.Select(m => m.ModRootPath));
        Assert.Empty(vm.ModList.DisplayedMods);
    }

    /// <summary>
    /// And one another profile lists stays there. The library is shared, so every profile's scan
    /// finds every capture folder; taking them all would show one profile's captures in whichever
    /// profile happens to be open.
    /// </summary>
    [Fact]
    public async Task ACaptureFolderAnotherProfileClaimsIsLeftAlone()
    {
        var vm = CreateViewModel();
        await vm.InitialLoadTask;

        _mockFileService.ForceExists = true;
        vm.GameManager.CurrentGame = new Game { Id = 7, DisplayName = "RE" };

        string mods = Path.Combine(_tempDir, "mods");
        string ovr  = ModFolderReconciler.PathKey(Path.Combine(mods, "[overwrite] Other — data"));

        await _mockProfileService.SaveProfileAsync(new Profile
        {
            Name = "Other", GameId = 7,
            Mods = [new Mod { Name = "[overwrite] Other — data", ModRootPath = ovr }]
        });

        _mockScanner.ModsToReturn = [new Mod { Name = "[overwrite] Other — data", ModRootPath = ovr }];
        _overwrites.RegisterUnowned(vm.CurrentGameId, ovr, "data");

        var scan = await vm.ScanModsFolderAsync(mods);
        vm.ApplyModFolderScan(scan!.Value);

        Assert.Empty(vm.Overrides.Folders);
        Assert.Empty(vm.ModList.DisplayedMods);
    }

    /// <summary>
    /// And opening the profile is enough. Nothing scanned the library on the way in, so the list was
    /// whatever had been saved: a capture folder stayed a mod, on a screen that says these are the
    /// mods you installed, until the user happened to press Refresh.
    /// </summary>
    [Fact]
    public async Task OpeningAProfileIsWhatFindsThem()
    {
        var vm = CreateViewModel();
        await vm.InitialLoadTask;

        _mockFileService.ForceExists = true;
        vm.GameManager.CurrentGame = new Game { Id = 7, DisplayName = "RE" };

        string mods = Path.Combine(_tempDir, "mods");
        vm.GameConfig.ModsFolderPath = mods;

        string ovr = ModFolderReconciler.PathKey(Path.Combine(mods, "[overwrite] Default — data"));
        _mockScanner.ModsToReturn = [new Mod { Name = "[overwrite] Default — data", ModRootPath = ovr }];
        _overwrites.RegisterUnowned(vm.CurrentGameId, ovr, "data");

        await vm.ProfileManager.NewProfileCommand.ExecuteAsync(null);
        await vm.ProfileManager.LoadProfileAsync(vm.ProfileManager.CurrentProfile!.Id);

        Assert.Equal([ovr], vm.Overrides.Folders.Select(m => m.ModRootPath));
    }

    /// <summary>
    /// Two profiles of one game each fill a capture folder of their own, and the library holds both.
    /// Neither takes the other's: adopting it puts another profile's captured files in this one's
    /// mount, over the game, which is the REFramework settings of profile 1 turning up in profile 2.
    /// </summary>
    [Fact]
    public async Task TwoProfilesDoNotTakeEachOthersCaptureFolders()
    {
        var vm = CreateViewModel();
        await vm.InitialLoadTask;

        _mockFileService.ForceExists = true;
        vm.GameManager.CurrentGame = new Game { Id = 7, DisplayName = "RE" };

        string mods = Path.Combine(_tempDir, "mods");
        vm.GameConfig.ModsFolderPath = mods;

        string first  = ModFolderReconciler.PathKey(Path.Combine(mods, "[overwrite] One — data"));
        string second = ModFolderReconciler.PathKey(Path.Combine(mods, "[overwrite] Two — data"));

        _mockScanner.ModsToReturn =
        [
            new Mod { Name = "[overwrite] One — data", ModRootPath = first },
            new Mod { Name = "[overwrite] Two — data", ModRootPath = second },
        ];

        await vm.ProfileManager.NewProfileCommand.ExecuteAsync(null);
        long one = vm.ProfileManager.CurrentProfile!.Id;
        await _overwrites.RegisterAsync(7, one, first, "data");

        await vm.ProfileManager.NewProfileCommand.ExecuteAsync(null);
        long two = vm.ProfileManager.CurrentProfile!.Id;
        await _overwrites.RegisterAsync(7, two, second, "data");

        await vm.ProfileManager.LoadProfileAsync(one);
        Assert.Equal([first], vm.Overrides.Folders.Select(m => m.ModRootPath));

        await vm.ProfileManager.LoadProfileAsync(two);
        Assert.Equal([second], vm.Overrides.Folders.Select(m => m.ModRootPath));
    }

    [Fact]
    public async Task RemoveMod_RefusesToDeleteOutsideTheModsFolder()
    {
        var vm = CreateViewModel();
        await vm.InitialLoadTask;

        string mods = Path.Combine(Path.GetTempPath(), "CMM_RemoveGuard", "mods");
        vm.GameConfig.ModsFolderPath = mods;

        Assert.False(vm.IsInsideModsFolder(
            Path.Combine(Path.GetTempPath(), "CMM_RemoveGuard", "downloads", "SomeMod.7z")));

        Assert.False(vm.IsInsideModsFolder(
            Path.Combine(Path.GetTempPath(), "CMM_RemoveGuard", "mods_backup", "SomeMod")));

        Assert.True(vm.IsInsideModsFolder(Path.Combine(mods, "SomeMod")));
    }

    /// <summary>
    /// A profile store that fails is reported, not swallowed.
    ///
    /// Asserted on the log service rather than on <c>vm.Logs</c>: the LOG tab is fed through
    /// <c>Dispatcher.UIThread.Post</c>, which nothing pumps outside an Avalonia test, so reading the
    /// collection tests the delivery instead of the error handling.
    /// </summary>
    [Fact]
    public async Task Profile_Error_Handling_Coverage()
    {
        var vm = CreateViewModel();
        await vm.InitialLoadTask;

        await vm.ProfileManager.NewProfileCommand.ExecuteAsync(null);

        var logged = new List<string>();
        _logService.OnLog += entry => { lock (logged) logged.Add(entry.Text); };

        _mockFileService.ForceExists = true;
        _mockProfileService.ShouldFail = true;

        await vm.ProfileManager.SaveProfileCommand.ExecuteAsync(null);
        Assert.Contains(Logged(), l => Failure(l, "save"));

        await vm.ProfileManager.LoadProfileAsync(vm.ProfileManager.CurrentProfile!.Id);
        Assert.Contains(Logged(), l => Failure(l, "load"));

        string[] Logged() { lock (logged) return logged.ToArray(); }

        static bool Failure(string line, string what) =>
            line.Contains("ERROR", StringComparison.Ordinal) &&
            line.Contains(what, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Shutdown_Cleanup_Logic()
    {
        var vm = CreateViewModel();
        vm.GameConfig.BaseFolderPath = _tempDir;

        await vm.Shutdown();
        Assert.False(vm.Vfs.IsVfsMounted, "VFS should be marked as unmounted after shutdown.");
    }

    [Fact]
    public void MountButton_State_WhenUnmounted()
    {
        var vm = CreateViewModel();
        Assert.False(vm.Vfs.IsVfsMounted);
        Assert.Equal("Mount", vm.Vfs.MountButtonText);
    }

    /// <summary>
    /// The button offers to undo what is mounted for what is on screen. Mounted is read from the
    /// orchestrator rather than remembered here, so the double has to name a game and profile.
    /// </summary>
    [Fact]
    public void MountButton_State_WhenMounted()
    {
        var vm = CreateViewModel();
        vm.GameConfig.BaseFolderPath = _tempDir;

        _mockVfsService.SetMounted(true, profileName: "Default");

        Assert.True(vm.Vfs.IsVfsMounted);
        Assert.Equal("Unmount", vm.Vfs.MountButtonText);
    }

    [Fact]
    public void DisplayedMods_AreSortedByPriority_WithTheConflictWinnerFirst()
    {
        var vm = CreateViewModel();
        var mod1 = new Mod("Mod1", "Path1", 0);
        var mod2 = new Mod("Mod2", "Path2", 0);

        vm.ModList.AllMods.Add(mod1);
        vm.ModList.AllMods.Add(mod2);

        var displayed = vm.ModList.DisplayedMods.ToList();
        Assert.Equal(displayed.OrderBy(m => m.Priority), displayed);
        Assert.Equal(displayed.Min(m => m.Priority), displayed.First().Priority);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, true); } catch { }
        }
    }
}
