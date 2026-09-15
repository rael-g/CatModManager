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
using CatModManager.Ui.Views;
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
        world.Answer = _ => new InstallLayoutChoice("WrappedMod", "WrappedMod");

        await world.InstallAsync();

        Assert.True(File.Exists(Path.Combine(world.ModsFolder, "WrappedMod", "Data", "thing.esp")));
        Assert.False(Directory.Exists(Path.Combine(world.ModsFolder, "WrappedMod", "WrappedMod")));
    }

    /// <summary>The mod that came packed correctly: Enter, and nothing moves.</summary>
    [AvaloniaFact]
    public async Task AcceptingTheArchiveAsItCameInstallsItVerbatim()
    {
        await using var world = new InstallWorld();
        world.Answer = _ => new InstallLayoutChoice("", "WrappedMod");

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
        world.Answer = _ => new InstallLayoutChoice("WrappedMod", "WrappedMod", "root");

        await world.InstallAsync();

        Assert.Equal("root", Assert.Single(world.ModList.AllMods).MountPointId);
    }

    /// <summary>The dialog is asked what the game offers, with the caller's pick already in hand.</summary>
    [AvaloniaFact]
    public async Task TheDialogIsAskedAboutTheArchiveItIsInstalling()
    {
        await using var world = new InstallWorld();

        InstallLayoutRequest? seen = null;
        world.Answer = r => { seen = r; return new InstallLayoutChoice("", "WrappedMod"); };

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
        world.Answer = _ => { asked = true; return new InstallLayoutChoice("", "WrappedMod"); };

        await world.InstallAsync();

        Assert.False(asked);
    }

    /// <summary>
    /// The ENB with Main/ and Optional/, and the mod that ships SKSE alongside itself: one archive,
    /// two things, and the user says so by picking two roots.
    /// </summary>
    [AvaloniaFact]
    public async Task TwoRootsBecomeTwoMods()
    {
        await using var world = new InstallWorld(@"Main\enbseries.ini", @"Optional\extra.ini");
        world.Answer = _ => new InstallLayoutChoice(
        [
            new InstallRoot("Main",     "MyENB",            "data"),
            new InstallRoot("Optional", "MyENB — Optional", "root"),
        ]);

        await world.InstallAsync();

        Assert.Equal(2, world.ModList.AllMods.Count);
        Assert.True(File.Exists(Path.Combine(world.ModsFolder, "MyENB", "enbseries.ini")));
        Assert.True(File.Exists(Path.Combine(world.ModsFolder, "MyENB — Optional", "extra.ini")));
    }

    /// <summary>Each half is its own row, so turning the optional one off is a checkbox.</summary>
    [AvaloniaFact]
    public async Task EachRootKeepsItsOwnMountPoint()
    {
        await using var world = new InstallWorld(@"Main\enbseries.ini", @"Optional\extra.ini");
        world.Answer = _ => new InstallLayoutChoice(
        [
            new InstallRoot("Main",     "MyENB",            "data"),
            new InstallRoot("Optional", "MyENB — Optional", "root"),
        ]);

        await world.InstallAsync();

        Assert.Equal("data", world.ModList.AllMods.Single(m => m.Name == "MyENB").MountPointId);
        Assert.Equal("root", world.ModList.AllMods.Single(m => m.Name == "MyENB — Optional").MountPointId);
    }

    /// <summary>
    /// A Nexus file is named for the site's own ids. The dialog offers the mod's real name, and the
    /// user types over it or does not.
    /// </summary>
    [AvaloniaFact]
    public async Task ThePluginsNameIsWhatTheDialogOffers()
    {
        await using var world = new InstallWorld();
        world.Session.SetModNameSuggester(_ => "SkyrimSE Re-Engaged ENB");

        InstallLayoutRequest? seen = null;
        world.Answer = r => { seen = r; return new InstallLayoutChoice("", r.SuggestedName); };

        await world.InstallAsync();

        Assert.Equal("SkyrimSE Re-Engaged ENB", seen!.SuggestedName);
        Assert.Equal("SkyrimSE Re-Engaged ENB", Assert.Single(world.ModList.AllMods).Name);
    }

    /// <summary>Nobody knows better than the file name, so the file name stands.</summary>
    [AvaloniaFact]
    public async Task WithNoPluginTheFileNameIsWhatTheDialogOffers()
    {
        await using var world = new InstallWorld();

        InstallLayoutRequest? seen = null;
        world.Answer = r => { seen = r; return new InstallLayoutChoice("", r.SuggestedName); };

        await world.InstallAsync();

        Assert.Equal("WrappedMod", seen!.SuggestedName);
    }

    /// <summary>
    /// Selecting a folder and a folder inside it would install everything under the inner one twice.
    /// The click wins and the outer selection goes.
    /// </summary>
    [AvaloniaFact]
    public void AFolderInsideAnAlreadyChosenOneReplacesIt()
    {
        var tree = ArchiveNode.Build([@"Mod\Main\a.esp", @"Mod\Optional\b.esp"]);
        var dialog = new InstallLayoutDialog(
            new InstallLayoutRequest("/tmp/Mod.zip", tree, [new MountPointDef("data", "Data", "Data")], "data", "Mod"));

        var view = dialog.FolderTreeView;
        var root = view.Items.OfType<Avalonia.Controls.TreeViewItem>().Single();
        var mod  = root.Items.OfType<Avalonia.Controls.TreeViewItem>().Single();

        view.SelectedItems!.Add(mod);

        Assert.Equal(["Mod"], dialog.SelectedRootPaths);
    }

    /// <summary>
    /// Reading the archive to build the tree is the first thing an install does, and it happens
    /// before any row exists to carry a failure. Thrown from there, the exception reached a void
    /// event handler and ended the process — the window went, and the mod had never been touched.
    /// </summary>
    [AvaloniaFact]
    public async Task AnArchiveThatCannotBeReadIsReportedRatherThanThrown()
    {
        await using var world = new InstallWorld();
        world.DamageTheArchive();
        world.Answer = _ => new InstallLayoutChoice("", "WrappedMod");

        await world.InstallAsync();

        Assert.Empty(world.ModList.AllMods);
        Assert.Contains("WrappedMod.zip", world.Installer.StatusMessage);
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
        public AppSessionState Session { get; } = new();

        /// <summary>Stands in for the dialog. Null is the user cancelling.</summary>
        public Func<InstallLayoutRequest, InstallLayoutChoice?> Answer { get; set; } = _ => null;

        private readonly string _archivePath;
        private readonly ModInstallationCoordinator _installer;

        public ModInstallationCoordinator Installer => _installer;

        /// <param name="entries">
        /// Archive-relative paths to put in the zip. The default is the wrapped mod: an archive whose
        /// single top-level folder repeats the mod's own name.
        /// </param>
        public InstallWorld(params string[] entries)
        {
            ModsFolder = Path.Combine(Path.GetTempPath(), "cmm-layout-" + Path.GetRandomFileName());
            Directory.CreateDirectory(ModsFolder);

            if (entries.Length == 0) entries = [@"WrappedMod\Data\thing.esp"];

            string staging = Path.Combine(ModsFolder, "staging");
            foreach (string entry in entries)
            {
                string full = Path.Combine(staging, entry.Replace('\\', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, "x");
            }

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
                Session,
                Host,
                () => gameConfig,
                () => ModList,
                (_, _) => { })
            {
                AskInstallLayout = request => Task.FromResult(Answer(request))
            };
        }

        /// <summary>Leaves the archive unreadable, the way a bad upload arrives.</summary>
        public void DamageTheArchive() => File.WriteAllText(_archivePath, "not a zip");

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
