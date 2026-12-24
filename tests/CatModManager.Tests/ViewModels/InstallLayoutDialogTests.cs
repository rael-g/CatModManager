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
        Assert.Equal([@"WrappedMod\Data\thing.esp"], seen.Entries);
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
    /// The modular mod: a main folder and the addons wanted alongside it, picked in one go and
    /// arriving as one mod.
    /// </summary>
    [AvaloniaFact]
    public async Task SeveralRootsBecomeOneMod()
    {
        await using var world = new InstallWorld(@"Main\enbseries.ini", @"Optional\extra.ini");
        world.Answer = _ => new InstallLayoutChoice(
        [
            new InstallRoot("Main",     "MyENB", "data"),
            new InstallRoot("Optional", "MyENB — Optional", "root"),
        ]);

        await world.InstallAsync();

        var mod = Assert.Single(world.ModList.AllMods);
        Assert.Equal("MyENB", mod.Name);
        Assert.Equal("data", mod.MountPointId);
        Assert.True(File.Exists(Path.Combine(world.ModsFolder, "MyENB", "enbseries.ini")));
        Assert.True(File.Exists(Path.Combine(world.ModsFolder, "MyENB", "extra.ini")));
    }

    /// <summary>The rule the dialog states on screen: the folder picked last is the one that wins.</summary>
    [AvaloniaFact]
    public async Task AFileInTwoPickedFoldersComesFromTheOnePickedLast()
    {
        await using var world = InstallWorld.Holding(
            (@"Main\shared.ini", "from main"), (@"Addon\shared.ini", "from addon"));

        world.Answer = _ => new InstallLayoutChoice(
            [new InstallRoot("Main", "MyENB", "data"), new InstallRoot("Addon", "Addon", "data")]);

        await world.InstallAsync();

        Assert.Equal("from addon", File.ReadAllText(Path.Combine(world.ModsFolder, "MyENB", "shared.ini")));
    }

    /// <summary>Unchecking the merge is what brings back one mod per folder, each mounted its own way.</summary>
    [AvaloniaFact]
    public async Task AskedForSeparateModsEachRootKeepsItsOwnMountPoint()
    {
        await using var world = new InstallWorld(@"Main\enbseries.ini", @"Optional\extra.ini");
        world.Answer = _ => new InstallLayoutChoice(
        [
            new InstallRoot("Main",     "MyENB",            "data"),
            new InstallRoot("Optional", "MyENB — Optional", "root"),
        ], Merge: false);

        await world.InstallAsync();

        Assert.Equal(2, world.ModList.AllMods.Count);
        Assert.Equal("data", world.ModList.AllMods.Single(m => m.Name == "MyENB").MountPointId);
        Assert.Equal("root", world.ModList.AllMods.Single(m => m.Name == "MyENB — Optional").MountPointId);
    }

    /// <summary>An installer that splits an archive gets one row per part, with the part's own name and mount.</summary>
    [AvaloniaFact]
    public async Task AnInstallerCanTurnOneArchiveIntoSeveralMods()
    {
        await using var world = new InstallWorld(@"Main\enbseries.ini", @"Optional\extra.ini");
        world.Host.RegisterModInstaller(new SplitsInTwo());

        await world.InstallAsync("data");

        Assert.Equal(2, world.ModList.AllMods.Count);
        Assert.Equal("data", world.ModList.AllMods.Single(m => m.Name == "WrappedMod").MountPointId);
        Assert.Equal("root", world.ModList.AllMods.Single(m => m.Name == "Optional").MountPointId);
        Assert.True(File.Exists(Path.Combine(world.ModsFolder, "Optional", "extra.ini")));
    }

    /// <summary>
    /// A Nexus file is named for the site's own ids. The dialog offers the mod's real name, and the
    /// user types over it or does not.
    /// </summary>
    [AvaloniaFact]
    public async Task ThePluginsNameIsWhatTheDialogOffers()
    {
        await using var world = new InstallWorld();
        world.Session.DescribeDownload = path => new InstallRequest(path) { Name = "SkyrimSE Re-Engaged ENB" };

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
        var dialog = DialogOver(@"Mod\Main\a.esp", @"Mod\Optional\b.esp");

        dialog.FolderTreeView.SelectedItems!.Add(Folders(dialog)["Mod"]);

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

    /// <summary>
    /// An archive with nothing in it reads as a legitimate archive of zero files, so the dialog used
    /// to offer "the archive as it came — 0 files" and confirming made a row and an empty folder: a
    /// mod that looks installed and is not. The 0-byte file a browser leaves beside a running
    /// download is this case, and installing it again once the download lands would then read as an
    /// update to a mod that never had contents.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnArchiveWithNothingInItIsReportedRatherThanInstalled(bool valid)
    {
        await using var world = new InstallWorld();
        if (valid) world.EmptyButValidArchive(); else world.EmptyTheArchive();

        bool asked = false;
        world.Answer = _ => { asked = true; return new InstallLayoutChoice("", "WrappedMod"); };

        await world.InstallAsync();

        Assert.False(asked, "The dialog was opened over an archive with nothing to choose from.");
        Assert.Empty(world.ModList.AllMods);
        Assert.False(Directory.Exists(Path.Combine(world.ModsFolder, "WrappedMod")));
        Assert.Contains("WrappedMod.zip", world.Installer.StatusMessage);
    }

    /// <summary>
    /// Clicking Main and then Addon is not the same answer as clicking Addon and then Main: the
    /// second click is the one that wins a file both folders carry. The tree reports what is
    /// selected, not when, so the order has to be kept as it happens.
    /// </summary>
    [AvaloniaFact]
    public void TheRootsComeBackInTheOrderTheyWerePicked()
    {
        var dialog = DialogOver(@"Main\a.esp", @"Addon\b.esp");
        var folders = Folders(dialog);

        dialog.FolderTreeView.SelectedItems!.Add(folders["Addon"]);
        dialog.FolderTreeView.SelectedItems!.Add(folders["Main"]);

        Assert.Equal(["Addon", "Main"], dialog.SelectedRootPaths);
    }

    /// <summary>Picking one, then a second, then dropping the first leaves the second where it was.</summary>
    [AvaloniaFact]
    public void UnpickingAFolderDoesNotReorderTheOthers()
    {
        var dialog = DialogOver(@"Main\a.esp", @"Addon\b.esp", @"Extra\c.esp");
        var folders = Folders(dialog);

        dialog.FolderTreeView.SelectedItems!.Add(folders["Main"]);
        dialog.FolderTreeView.SelectedItems!.Add(folders["Addon"]);
        dialog.FolderTreeView.SelectedItems!.Add(folders["Extra"]);
        dialog.FolderTreeView.SelectedItems!.Remove(folders["Addon"]);

        Assert.Equal(["Main", "Extra"], dialog.SelectedRootPaths);
    }

    /// <summary>
    /// The files are on screen because the folder name alone is what is unreliable about a badly
    /// packed archive — "Data" holding three .esp is a mod root, "Data" holding a readme is not.
    /// </summary>
    [AvaloniaFact]
    public void TheFilesInTheArchiveAreShownAlongsideTheFolders()
    {
        var dialog = DialogOver(@"Main\a.esp", "readme.txt");

        var root = dialog.FolderTreeView.Items.OfType<ArchiveTreeNode>().Single();

        Assert.Equal(["Main", "readme.txt"], root.Children.Select(c => c.Name));
    }

    /// <summary>
    /// A mod root is a folder, so clicking a file cannot answer the question the dialog is asking.
    /// The row stays readable and the selection is refused.
    /// </summary>
    [AvaloniaFact]
    public void AFileCannotBeAModRoot()
    {
        var dialog = DialogOver(@"Main\a.esp", "readme.txt");

        var root = dialog.FolderTreeView.Items.OfType<ArchiveTreeNode>().Single();
        var file = root.Children.OfType<ArchiveTreeNode>().Single(c => c.Name == "readme.txt");

        dialog.FolderTreeView.SelectedItems!.Add(file);

        Assert.DoesNotContain(file, dialog.FolderTreeView.SelectedItems!.OfType<ArchiveTreeNode>());
        Assert.Equal([""], dialog.SelectedRootPaths);
    }

    private static InstallLayoutDialog DialogOver(params string[] entries) =>
        new(new InstallLayoutRequest("/tmp/Mod.zip", entries,
            [new MountPointDef("data", "Data", "Data")], "data", "Mod"));

    /// <summary>The rows directly inside the archive, by name. The tree is bound to nodes now.</summary>
    private static Dictionary<string, ArchiveTreeNode> Folders(InstallLayoutDialog dialog) =>
        dialog.FolderTreeView.Items.OfType<ArchiveTreeNode>().Single()
            .Children.OfType<ArchiveTreeNode>()
            .ToDictionary(n => n.Name);

    private sealed class ClaimsEverything : IModInstaller
    {
        public string Name => "claims-everything";
        public int Priority => 0;
        public bool CanInstall(string archivePath) => true;

        public Task<InstallResult> InstallAsync(string archivePath, IInstallContext ctx) =>
            Task.FromResult(InstallResult.Success(new FileMapping([new FileMove("WrappedMod", "")])));
    }

    private sealed class SplitsInTwo : IModInstaller
    {
        public string Name => "splits-in-two";
        public int Priority => 0;
        public bool CanInstall(string archivePath) => true;

        public Task<InstallResult> InstallAsync(string archivePath, IInstallContext ctx) =>
            Task.FromResult(InstallResult.Success(
            [
                new InstalledPart(null,       new FileMapping([new FileMove("Main", "")])),
                new InstalledPart("Optional", new FileMapping([new FileMove("Optional", "")]), "root"),
            ]));
    }

    private sealed class InstallWorld : IAsyncDisposable
    {
        public string ModsFolder { get; }
        public UiExtensionHost Host { get; } = new();
        public ModLibrary ModList { get; } = new();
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
            : this(entries.Select(e => (e, "x")).ToList()) { }

        /// <summary>An archive whose entries carry contents of their own, for testing what overwrites what.</summary>
        public static InstallWorld Holding(params (string Path, string Content)[] entries) =>
            new(entries);

        private InstallWorld(IReadOnlyList<(string Path, string Content)> entries)
        {
            ModsFolder = Path.Combine(Path.GetTempPath(), "cmm-layout-" + Path.GetRandomFileName());
            Directory.CreateDirectory(ModsFolder);

            if (entries.Count == 0) entries = [(@"WrappedMod\Data\thing.esp", "x")];

            string staging = Path.Combine(ModsFolder, "staging");
            foreach (var entry in entries)
            {
                string full = Path.Combine(staging, entry.Path.Replace('\\', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, entry.Content);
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

        /// <summary>
        /// The placeholder a browser leaves beside a running download: the name is there, the bytes
        /// are not yet.
        /// </summary>
        public void EmptyTheArchive() => File.WriteAllBytes(_archivePath, []);

        /// <summary>A zip that is entirely well-formed and carries nothing.</summary>
        public void EmptyButValidArchive()
        {
            File.Delete(_archivePath);
            ZipFile.Open(_archivePath, ZipArchiveMode.Create).Dispose();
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
