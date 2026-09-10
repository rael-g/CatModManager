using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using CatModManager.Tests.Support;
using Avalonia.Headless.XUnit;
using Xunit;

namespace CatModManager.Tests.ViewModels;

/// <summary>
/// Every install that no installer claimed asks the user two things: which folder in the archive is
/// the mod root, and where it mounts. These cover the answer reaching the disk — the dialog itself
/// is a window, and what matters is what it decides, not how it looks.
/// </summary>
public class InstallLayoutDialogTests
{
    /// <summary>The common wrapped mod: the user clicks the wrapper, and it stops being a folder.</summary>
    [AvaloniaFact]
    public async Task PointingAtTheWrapperInstallsWhatIsInsideIt()
    {
        await using var world = new InstallWorld();
        world.Answer = _ => new InstallLayoutChoice("WrappedMod", null);

        await world.InstallAsync();

        Assert.True(File.Exists(Path.Combine(world.ModsFolder, "WrappedMod", "Data", "thing.esp")));
        Assert.False(Directory.Exists(Path.Combine(world.ModsFolder, "WrappedMod", "WrappedMod")));
    }

    /// <summary>The mod that came packed correctly: Enter, and nothing moves.</summary>
    [AvaloniaFact]
    public async Task AcceptingTheArchiveAsItCameInstallsItVerbatim()
    {
        await using var world = new InstallWorld();
        world.Answer = _ => new InstallLayoutChoice("", null);

        await world.InstallAsync();

        Assert.True(File.Exists(Path.Combine(world.ModsFolder, "WrappedMod", "WrappedMod", "Data", "thing.esp")));
    }

    [AvaloniaFact]
    public async Task CancellingInstallsNothingAndLeavesNoRowBehind()
    {
        await using var world = new InstallWorld();
        world.Answer = _ => null;

        await world.InstallAsync();

        Assert.Empty(world.ModList.AllMods);
        Assert.False(Directory.Exists(Path.Combine(world.ModsFolder, "WrappedMod")));
    }

    /// <summary>SKSE: wrapped in a folder <em>and</em> belonging somewhere other than the default.</summary>
    [AvaloniaFact]
    public async Task TheMountPointChosenInTheDialogIsTheOneTheModGets()
    {
        await using var world = new InstallWorld();
        world.Answer = _ => new InstallLayoutChoice("WrappedMod", "root");

        await world.InstallAsync();

        Assert.Equal("root", Assert.Single(world.ModList.AllMods).MountPointId);
    }

    /// <summary>The dialog is asked what the game offers, with the caller's pick already in hand.</summary>
    [AvaloniaFact]
    public async Task TheDialogIsAskedAboutTheArchiveItIsInstalling()
    {
        await using var world = new InstallWorld();

        InstallLayoutRequest? seen = null;
        world.Answer = r => { seen = r; return new InstallLayoutChoice("", null); };

        await world.InstallAsync("root");

        Assert.NotNull(seen);
        Assert.Equal("root", seen!.DefaultMountPointId);
        Assert.Equal("WrappedMod", Assert.Single(seen.Tree.Children).Name);
    }

    /// <summary>
    /// A FOMOD answers both questions in its own wizard. Asking again would be the user answering
    /// twice, so an archive an installer claimed never reaches the dialog.
    /// </summary>
    [AvaloniaFact]
    public async Task AnArchiveAnInstallerClaimedIsNeverAsked()
    {
        await using var world = new InstallWorld();
        world.Host.RegisterModInstaller(new ClaimsEverything());

        bool asked = false;
        world.Answer = _ => { asked = true; return new InstallLayoutChoice("", null); };

        await world.InstallAsync();

        Assert.False(asked);
    }

    private sealed class ClaimsEverything : IModInstaller
    {
        public string Name => "claims-everything";
        public int Priority => 0;
        public bool CanInstall(string archivePath) => true;

        public Task<InstallResult> InstallAsync(string archivePath, IInstallContext ctx) =>
            Task.FromResult(InstallResult.Success(new Dictionary<string, string> { ["WrappedMod"] = "" }));
    }

    private sealed class InstallWorld : IAsyncDisposable
    {
        public string ModsFolder { get; }
        public UiExtensionHost Host { get; } = new();
        public ModListViewModel ModList { get; } = new();

        /// <summary>Stands in for the dialog. Null is the user cancelling.</summary>
        public Func<InstallLayoutRequest, InstallLayoutChoice?> Answer { get; set; } = _ => null;

        private readonly string _archivePath;
        private readonly ModInstallationCoordinator _installer;

        public InstallWorld()
        {
            ModsFolder = Path.Combine(Path.GetTempPath(), "cmm-layout-" + Path.GetRandomFileName());
            Directory.CreateDirectory(ModsFolder);

            string staging = Path.Combine(ModsFolder, "staging", "WrappedMod", "Data");
            Directory.CreateDirectory(staging);
            File.WriteAllText(Path.Combine(staging, "thing.esp"), "esp");

            _archivePath = Path.Combine(ModsFolder, "WrappedMod.zip");
            ZipFile.CreateFromDirectory(Path.Combine(ModsFolder, "staging"), _archivePath);
            Directory.Delete(Path.Combine(ModsFolder, "staging"), true);

            var log = new MockLogService();
            var files = new PhysicalFileService();
            var extractor = new LibArchiveExtractor();

            var gameConfig = new GameConfigViewModel(new StubSupports(), new StubDiscovery(), log)
            {
                ModsFolderPath = ModsFolder
            };
            gameConfig.UserMountPoints.Add(new MountPointDef("data", "Data", "Data"));
            gameConfig.UserMountPoints.Add(new MountPointDef("root", "Game Root", ""));

            _installer = new ModInstallationCoordinator(
                new ModManagementService(files, log, extractor),
                new StubScanner(),
                extractor,
                files,
                log,
                new AppSessionState(),
                Host,
                () => gameConfig,
                () => ModList,
                (_, _) => { })
            {
                AskInstallLayout = request => Task.FromResult(Answer(request))
            };
        }

        public Task InstallAsync(string? mountPointId = null) =>
            _installer.InstallModAtMountPointAsync(_archivePath, mountPointId);

        public ValueTask DisposeAsync()
        {
            try { Directory.Delete(ModsFolder, true); } catch { }
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubScanner : IModScanner
    {
        public Task<IEnumerable<Mod>> ScanDirectoryAsync(string p) => Task.FromResult<IEnumerable<Mod>>([]);
    }

    private sealed class StubSupports : IGameSupportService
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
