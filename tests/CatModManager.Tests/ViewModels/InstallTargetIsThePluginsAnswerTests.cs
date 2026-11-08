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
    public async Task ANullAnswerInstallsANewModEvenWhenTheNameAlreadyExists()
    {
        await using var fixture = new Fixture();
        fixture.ModList.InsertNewMod(new Mod("Shared Name", "/old.zip", 1));

        fixture.Session.SetInstallFolderHint(null);
        await fixture.InstallAsync("Shared Name");

        Assert.Equal(2, fixture.ModList.AllMods.Count);
        Assert.Single(fixture.Notified);
    }

    /// <summary>
    /// The other half of the same answer: a plugin that recognises the file points at the folder it
    /// belongs in, and the install must land there rather than beside it.
    /// </summary>
    [AvaloniaFact]
    public async Task AFolderAnswerUpdatesThatModWhateverItIsCalled()
    {
        await using var fixture = new Fixture();
        var existing = new Mod("Named One Thing", "/old.zip", 1) { ModRootPath = fixture.Installed };
        fixture.ModList.InsertNewMod(existing);

        fixture.Session.SetInstallFolderHint(fixture.Installed);
        await fixture.InstallAsync("Named Another");

        Assert.Same(existing, Assert.Single(fixture.ModList.AllMods));
    }

    /// <summary>With no plugin answering, the name is all there is to go on.</summary>
    [AvaloniaFact]
    public async Task WithoutAnAnswerTheNameStillDecides()
    {
        await using var fixture = new Fixture();
        fixture.ModList.InsertNewMod(new Mod("Shared Name", "/old.zip", 1));

        await fixture.InstallAsync("Shared Name");

        Assert.Single(fixture.ModList.AllMods);
    }

    /// <summary>An answer is for the install that follows it, and is spent by it.</summary>
    [AvaloniaFact]
    public async Task AnAnswerDoesNotCarryIntoTheNextInstall()
    {
        await using var fixture = new Fixture();
        fixture.ModList.InsertNewMod(new Mod("Shared Name", "/old.zip", 1));

        fixture.Session.SetInstallFolderHint(null);
        await fixture.InstallAsync("Shared Name");
        await fixture.InstallAsync("Shared Name");

        Assert.Equal(2, fixture.ModList.AllMods.Count);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _modsFolder = Path.Combine(Path.GetTempPath(), "cmm-target-" + Path.GetRandomFileName());
        private readonly ModInstallationCoordinator _installer;

        public string Installed { get; }
        public AppSessionState Session { get; } = new();
        public ModListViewModel ModList { get; } = new();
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

        public Task<string> InstallModAsync(string s, string t, string? o = null, IProgress<double>? p = null, CancellationToken ct = default)
            => Task.FromResult(_installed);
        public Task<string> InstallModFromMappingAsync(string a, string n, string t, FileMapping m, string? o = null, IProgress<double>? p = null, CancellationToken ct = default)
            => Task.FromResult(_installed);
        public Task<string> InstallModToRootAsync(string a, string n, string t, IProgress<double>? p = null, CancellationToken ct = default)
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
