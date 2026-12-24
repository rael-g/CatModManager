using CatModManager.Tests.Support;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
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

        vm.Library.AllMods.Add(new Mod { Name = "KeepMe", ModRootPath = Path.Combine(_tempDir, "mods", "KeepMe") });

        _mockFileService.ForceExists = false;
        Assert.Null(await vm.ScanModsFolderAsync(Path.Combine(_tempDir, "mods")));
        Assert.Single(vm.Library.AllMods);

        _mockFileService.ForceExists = true;
        _mockFileService.Folders = [Path.Combine(_tempDir, "mods", "Another")];
        var scan = await vm.ScanModsFolderAsync(Path.Combine(_tempDir, "mods"));
        Assert.Equal("KeepMe", Assert.Single(scan!.Value.Removed).Name);
    }

    /// <summary>
    /// Which rows are capture folders is not in the profile — it comes from the overwrite registry,
    /// which the scan reads, and it is written onto rows the list already has. A scan that adds and
    /// removes nothing still changes what those rows are, and returning early from it left them
    /// among the mods and the overrides screen empty.
    /// </summary>
    [AvaloniaFact]
    public async Task AScanThatChangedNothingStillMovesACaptureFolderToItsScreen()
    {
        var vm = CreateViewModel();
        await vm.InitialLoadTask;

        var folder = new Mod { Name = "kept files", ModRootPath = Path.Combine(_tempDir, "mods", "ovr") };
        vm.Library.AllMods.Add(folder);
        vm.ModList.RebuildDisplayedMods();
        Assert.Single(vm.ModList.DisplayedMods);

        folder.IsOverwrite = true;
        vm.ApplyModFolderScan(new ModReconcileResult([folder], [], []));

        Assert.Equal([folder], CaptureFolders(vm));
        Assert.Empty(vm.ModList.DisplayedMods);
    }

    /// <summary>
    /// A capture folder enters the list where it is made — the mount that filled it names it — and a
    /// later scan finding it in the library does not put it back. The library is shared between
    /// profiles, and a scan that adopted what it found would show every profile's captures in
    /// whichever one happens to be open.
    /// </summary>
    [AvaloniaFact]
    public async Task AScanDoesNotAdoptACaptureFolderItDidNotFill()
    {
        var vm = await WithACaptureFolder();
        string mods = vm.GameConfig.ModsFolderPath!;
        string ovr  = CaptureFolders(vm)[0].ModRootPath;

        vm.Library.AllMods.Clear();
        vm.ModList.RebuildDisplayedMods();

        vm.ApplyModFolderScan((await vm.ScanModsFolderAsync(mods))!.Value);

        Assert.Empty(CaptureFolders(vm));
        Assert.Empty(vm.ModList.DisplayedMods);

        vm.ApplyModFolderScan((await vm.ScanModsFolderAsync(mods, [ovr]))!.Value);
        Assert.Equal([ovr], CaptureFolders(vm).Select(m => m.ModRootPath));
    }

    /// <summary>
    /// The folder belongs to the profile that filled it, so it goes when the profile goes. Left
    /// behind it is a folder no profile lists, holding files the game will never see again.
    /// </summary>
    [Fact]
    public async Task DeletingAProfileTakesItsCaptureFoldersWithIt()
    {
        var vm = await WithACaptureFolder();
        string ovr = CaptureFolders(vm)[0].ModRootPath;

        vm.ProfileManager.ConfirmDelete = _ => Task.FromResult(true);
        await vm.ProfileManager.DeleteProfileCommand.ExecuteAsync(null);

        Assert.Contains(ovr, _mockFileService.DeletedDirectories);
        Assert.Empty(await _overwrites.LoadAsync(7));
    }

    /// <summary>
    /// Duplicating copies the folder rather than pointing at it. Two profiles on one capture folder
    /// means each one's next session writes over what the other kept.
    /// </summary>
    [Fact]
    public async Task DuplicatingAProfileGivesTheCopyItsOwnCaptureFolder()
    {
        var vm = await WithACaptureFolder();
        string source = CaptureFolders(vm)[0].ModRootPath;
        string name   = vm.ProfileManager.CurrentProfileName!;

        string copied = ModFolderReconciler.PathKey(
            OverwriteFolder.PathFor(vm.GameConfig.ModsFolderPath!, $"{name} copy", "data"));

        // The scan that follows the duplicate reads a disk where the copy is already there.
        _mockScanner.ModsToReturn =
        [
            new Mod { Name = Path.GetFileName(source), ModRootPath = source },
            new Mod { Name = Path.GetFileName(copied), ModRootPath = copied },
        ];

        await vm.ProfileManager.DuplicateProfileCommand.ExecuteAsync(null);

        Assert.Contains((source, copied), _mockFileService.CopiedDirectories);
        Assert.Equal([source, copied], (await _overwrites.LoadAsync(7)).Keys.Order());

        var copy = _mockProfileService.ByName($"{name} copy")!;
        Assert.Equal([copied], copy.Mods.Where(m => m.IsOverwrite).Select(m => m.ModRootPath));
    }

    /// <summary>A game, a profile, and one capture folder in the list that the mount just filled.</summary>
    private async Task<MainWindowViewModel> WithACaptureFolder()
    {
        var vm = CreateViewModel();
        await vm.InitialLoadTask;

        _mockFileService.ForceExists = true;
        vm.GameManager.CurrentGame = new Game { Id = 7, DisplayName = "RE" };

        string mods = Path.Combine(_tempDir, "mods");
        vm.GameConfig.ModsFolderPath = mods;

        await vm.ProfileManager.NewProfileCommand.ExecuteAsync(null);

        string ovr = ModFolderReconciler.PathKey(
            OverwriteFolder.PathFor(mods, vm.ProfileManager.CurrentProfileName!, "data"));
        _mockScanner.ModsToReturn = [new Mod { Name = Path.GetFileName(ovr), ModRootPath = ovr }];
        await _overwrites.RegisterAsync(7, ovr, "data");

        vm.ApplyModFolderScan((await vm.ScanModsFolderAsync(mods, [ovr]))!.Value);
        Assert.Equal([ovr], CaptureFolders(vm).Select(m => m.ModRootPath));

        return vm;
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
    }

    [AvaloniaFact]
    public async Task DisplayedMods_AreSortedByPriority_WithTheConflictWinnerFirst()
    {
        var vm = CreateViewModel();
        await vm.InitialLoadTask;
        var mod1 = new Mod("Mod1", "Path1", 0);
        var mod2 = new Mod("Mod2", "Path2", 0);

        vm.Library.AllMods.Add(mod1);
        vm.Library.AllMods.Add(mod2);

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

    private static List<Mod> CaptureFolders(MainWindowViewModel vm) =>
        vm.Library.AllMods.Where(m => m.IsOverwrite).ToList();
}
