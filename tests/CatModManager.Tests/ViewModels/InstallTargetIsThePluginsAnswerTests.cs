using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using CatModManager.Tests.Support;
using CatModManager.PluginSdk;
using Avalonia.Headless.XUnit;
using Xunit;

namespace CatModManager.Tests.ViewModels;

/// <summary>
/// Which installed mod an archive replaces. Deciding it by name alone silently overwrote a mod: one
/// Nexus page names its main file and its optional files the same, so installing the optional one
/// landed on top of the main one and called it an update.
/// </summary>
public class InstallTargetIsThePluginsAnswerTests
{
    [AvaloniaFact]
    public async Task ARequestWithNoFolderMakesANewModEvenWhenTheNameAlreadyExists()
    {
        await using var fixture = new Fixture();
        fixture.ModList.InsertNewMod(new Mod("Shared Name", "/old.zip", 1));

        await fixture.RequestAsync("Shared Name", folderToUpdate: null);

        Assert.Equal(2, fixture.ModList.AllMods.Count);
        Assert.Single(fixture.Notified);
    }

    /// <summary>
    /// Whoever recognises the file points at the folder it
    /// belongs in, and the install must land there rather than beside it.
    /// </summary>
    [AvaloniaFact]
    public async Task ARequestWithAFolderUpdatesThatModWhateverItIsCalled()
    {
        await using var fixture = new Fixture();
        var existing = new Mod("Named One Thing", "/old.zip", 1) { ModRootPath = fixture.Installed };
        fixture.ModList.InsertNewMod(existing);

        await fixture.RequestAsync("Named Another", fixture.Installed);

        Assert.Same(existing, Assert.Single(fixture.ModList.AllMods));
    }

    /// <summary>Installed by hand, the name is all there is to go on.</summary>
    [AvaloniaFact]
    public async Task ByHandTheNameStillDecides()
    {
        await using var fixture = new Fixture();
        fixture.ModList.InsertNewMod(new Mod("Shared Name", "/old.zip", 1));

        await fixture.InstallAsync("Shared Name");

        Assert.Single(fixture.ModList.AllMods);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _modsFolder = Path.Combine(Path.GetTempPath(), "cmm-target-" + Path.GetRandomFileName());
        private readonly ModInstallationCoordinator _installer;

        public string Installed { get; }
        public AppSessionState Session { get; } = new();
        public ModLibrary ModList { get; } = new();
        public List<Mod> Notified { get; } = [];

        public Fixture()
        {
            Installed = Path.Combine(_modsFolder, "Installed");
            Directory.CreateDirectory(Installed);

            var gameConfig = new GameConfigViewModel(new StubGameSupports(), new StubDiscovery(), new MockLogService())
            {
                ModsFolderPath = _modsFolder
            };

            _installer = new ModInstallationCoordinator(
                new StubModManagement(Installed),
                new StubScanner(),
                new LibArchiveExtractor(),
                new PhysicalFileService(),
                new MockLogService(),
                Session,
                uiExtensionHost: null,
                () => gameConfig,
                () => ModList,
                (mod, _) => Notified.Add(mod));
        }

        public Task InstallAsync(string archiveName) =>
            _installer.InstallModAtMountPointAsync(TestArchive.At(Path.Combine(_modsFolder, archiveName + ".zip")), null);

        public Task RequestAsync(string archiveName, string? folderToUpdate) =>
            _installer.InstallAsync(new InstallRequest(TestArchive.At(Path.Combine(_modsFolder, archiveName + ".zip")))
            {
                FolderToUpdate = folderToUpdate
            });

        public ValueTask DisposeAsync()
        {
            if (Directory.Exists(_modsFolder)) Directory.Delete(_modsFolder, recursive: true);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubModManagement : IModManagementService
    {
        private readonly string _installed;
        public StubModManagement(string installed) => _installed = installed;

        public Task<string> InstallModFromMappingAsync(string a, string n, string t, FileMapping m, string? o = null, IProgress<double>? p = null, CancellationToken ct = default, ICollection<FileMove>? copied = null, bool keepSpelling = false)
            => Task.FromResult(_installed);
    }

    private sealed class StubScanner : IModScanner
    {
        public Task<IEnumerable<Mod>> ScanDirectoryAsync(string p) => Task.FromResult<IEnumerable<Mod>>([]);
    }

    private sealed class StubGameSupports : IGameSupportService
    {
        public IGameSupport Default => new GenericGameSupport();
        public void RefreshSupports() { }
        public IEnumerable<IGameSupport> GetAllSupports() => [Default];
        public IGameSupport GetSupportById(string? id) => Default;
        public IGameSupport DetectSupport(string? path) => Default;
    }

    private sealed class StubDiscovery : CatModManager.Core.Services.GameDiscovery.IGameDiscoveryService
    {
        public Task<IReadOnlyList<CatModManager.Core.Services.GameDiscovery.GameInstallation>> ScanAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<CatModManager.Core.Services.GameDiscovery.GameInstallation>>([]);
    }
}
