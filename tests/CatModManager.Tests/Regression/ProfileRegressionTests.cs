using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.Core.Vfs;
using CatModManager.VirtualFileSystem;
using CatModManager.PluginSdk;
namespace CatModManager.Tests.Regression;

[Integration]
public class ProfileRegressionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly MockModScanner _mockScanner = new();
    private readonly IProfileService _profileService;

    private readonly IGameService _gameService;
    private readonly MockModManagementService _mockModManagementService = new();
    private readonly MockProcessService _mockProcessService = new();
    private readonly MockLogService _mockLog = new();
    private readonly ICatPathService _pathService;
    private readonly IConfigService _configService;
    private readonly IGameSupportService _gameSupportService;

    public ProfileRegressionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "CMM_Regress_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _pathService = new MockCatPathService(Path.Combine(_tempDir, "AppData"));
        
        var db = new AppDatabase(_pathService);
        _profileService = new SqliteProfileService(db);
        _gameService    = new SqliteGameService(db);
        _configService = new ConfigService(db, new MockLogService());
        _gameSupportService = new GameSupportService(_pathService, _mockLog);
    }

    public void Dispose()
    {
        // SQLite holds the file open until its handles are finalized, and Windows will not delete
        // the directory while they are.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }

    private MainWindowViewModel CreateVm()
    {
        return new MainWindowViewModel(
            _mockScanner,
            _profileService,
            _gameService,
            _mockModManagementService,
            new LibArchiveExtractor(),
            _mockProcessService,
            new VfsOrchestrationService(
                new SimpleConflictResolver(_mockLog, new SharpCompressArchiveExtractor()),
                new NullHardlinkStateStore(),
                _mockLog),
            new GameLaunchService(_mockProcessService, _mockLog),
            new MockFileService(),
            _pathService,
            _mockLog,
            _configService,
            _gameSupportService,
            new GameDiscoveryService(_gameSupportService, Enumerable.Empty<IGameScanner>()),
            new FakeGlobalToolService(),
            new CatModManager.Ui.Plugins.AppSessionState(),
            new MockPluginLoader()
        );
    }

    private async Task<string[]> StoredNames()
        => (await _profileService.ListAllProfilesAsync()).Select(p => p.Name).ToArray();

    [Fact]
    public async Task NewProfile_Should_Be_Saved_Immediately()
    {
        var vm = CreateVm();

        await vm.InitialLoadTask;

        await vm.ProfileManager.NewProfileCommand.ExecuteAsync(null);

        Assert.Contains(vm.ProfileManager.CurrentProfileName, await StoredNames());
        Assert.Contains(vm.ProfileManager.AvailableProfiles,
                        p => p.Name == vm.ProfileManager.CurrentProfileName);
    }

    [Fact]
    public async Task Profile_Selection_Should_Load_Data()
    {
        var vm = CreateVm();
        await vm.InitialLoadTask;

        long gameId = await _gameService.SaveGameAsync(new Game
        {
            DisplayName  = "Test game",
            BaseDataPath = "/games/Test",
        });
        await vm.GameManager.RefreshListAsync(gameId);

        await vm.ProfileManager.NewProfileCommand.ExecuteAsync(null);
        long profileA = vm.ProfileManager.CurrentProfile!.Id;
        vm.ModList.AllMods.Add(new Mod("OnlyInA", "/mods/OnlyInA", 0));
        await vm.ProfileManager.SaveProfileCommand.ExecuteAsync(null);

        await vm.ProfileManager.NewProfileCommand.ExecuteAsync(null);
        Assert.False(Assert.Single(vm.ModList.AllMods).IsEnabled);

        await vm.ProfileManager.LoadProfileAsync(profileA);

        var carried = Assert.Single(vm.ModList.AllMods);
        Assert.Equal("OnlyInA", carried.Name);
        Assert.True(carried.IsEnabled, "Profile A's own mod came back unticked.");
    }

    [Fact]
    public async Task RenameProfile_Should_Rename_And_Update_CurrentProfileName()
    {
        var vm = CreateVm();
        await vm.InitialLoadTask;

        await vm.ProfileManager.NewProfileCommand.ExecuteAsync(null);
        string originalName = vm.ProfileManager.CurrentProfileName!;

        string newName = originalName + "_Renamed";
        vm.ProfileManager.ProfileDisplayName = newName;
        await vm.ProfileManager.RenameProfileCommand.ExecuteAsync(null);

        Assert.Equal(newName, vm.ProfileManager.CurrentProfileName);
        Assert.Contains(vm.ProfileManager.AvailableProfiles,     p => p.Name == newName);
        Assert.DoesNotContain(vm.ProfileManager.AvailableProfiles, p => p.Name == originalName);

        var stored = await StoredNames();
        Assert.Contains(newName, stored);
        Assert.DoesNotContain(originalName, stored);
    }

    [Fact]
    public async Task NewProfile_Should_Avoid_Duplicate_Names()
    {
        var vm = CreateVm();
        await vm.InitialLoadTask;

        vm.ProfileManager.AvailableProfiles.Add(new ProfileSummary(999, "NewProfile"));
        await vm.ProfileManager.NewProfileCommand.ExecuteAsync(null);
        Assert.NotEqual("NewProfile", vm.ProfileManager.CurrentProfileName);
        Assert.Contains("NewProfile", vm.ProfileManager.CurrentProfileName);
    }

    [Fact]
    public async Task DeleteProfile_Should_Not_Deadlock_And_Should_Select_Another()
    {
        var vm = CreateVm();
        await vm.InitialLoadTask;

        await vm.ProfileManager.NewProfileCommand.ExecuteAsync(null);
        string survivor = vm.ProfileManager.CurrentProfileName!;
        await vm.ProfileManager.NewProfileCommand.ExecuteAsync(null);
        string doomed = vm.ProfileManager.CurrentProfileName!;

        Assert.Contains(vm.ProfileManager.AvailableProfiles, p => p.Name == doomed);
        Assert.Contains(doomed, await StoredNames());

        vm.ProfileManager.ConfirmDelete = _ => Task.FromResult(true);

        var delete = vm.ProfileManager.DeleteProfileCommand.ExecuteAsync(null);
        var finished = await Task.WhenAny(delete, Task.Delay(5000));
        Assert.True(finished == delete, "DeleteProfile deadlocked.");
        await delete;

        Assert.DoesNotContain(vm.ProfileManager.AvailableProfiles, p => p.Name == doomed);
        Assert.DoesNotContain(doomed, await StoredNames());

        Assert.NotNull(vm.ProfileManager.CurrentProfile);
        Assert.NotEqual(doomed, vm.ProfileManager.CurrentProfileName);
        Assert.Contains(survivor, await StoredNames());
    }

    private class MockCatPathService : ICatPathService {
        public string BaseDataPath { get; }
        public string GameSupportsPath => Path.Combine(BaseDataPath, "game_definitions");
        public string DownloadsPath => Path.Combine(BaseDataPath, "downloads");
        public MockCatPathService(string path) => BaseDataPath = path;
    }




    private class MockFileService : StubFileService {
        public override bool FileExists(string p) => true;
        public override bool DirectoryExists(string p) => true;
    }


}
