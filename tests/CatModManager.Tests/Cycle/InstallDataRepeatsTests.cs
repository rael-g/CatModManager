using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using CmmPlugin.FomodInstaller;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>
/// What an install records rebuilds the same mod from the same package, without the installer, the
/// wizard or the plugin that made it.
/// </summary>
[Integration]
public sealed class InstallDataRepeatsTests : IDisposable
{
    private const long Game = 1;

    private const string ModuleConfig = """
        <config>
          <moduleName>Armour</moduleName>
          <requiredInstallFiles><folder source="core" destination="" /></requiredInstallFiles>
          <installSteps><installStep name="Body"><optionalFileGroups><group name="Shape" type="SelectExactlyOne"><plugins>
            <plugin name="Slim"><files><folder source="slim" destination="meshes" /></files><typeDescriptor><type name="Recommended" /></typeDescriptor></plugin>
            <plugin name="Curvy"><files><folder source="curvy" destination="meshes" /></files><typeDescriptor><type name="Optional" /></typeDescriptor></plugin>
          </plugins></group></optionalFileGroups></installStep></installSteps>
        </config>
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-repeat-" + Path.GetRandomFileName());
    private readonly AppSessionState _session = new() { ReadOpenGameId = () => Game };
    private readonly UiExtensionHost _host = new();
    private readonly ModLibrary _library = new();
    private readonly ModManagementService _management;
    private readonly ModInstallationCoordinator _installer;
    private readonly SqliteInstallDataStore _store;
    private readonly SqliteGameService _games;

    private string Mods => Path.Combine(_root, "mods");

    public InstallDataRepeatsTests()
    {
        Directory.CreateDirectory(Mods);

        var log = new MockLogService();
        var files = new PhysicalFileService();
        var extractor = new LibArchiveExtractor();
        var database = new AppDatabase(new TempPathService(_root));
        _store = new SqliteInstallDataStore(database);
        _games = new SqliteGameService(database);
        _management = new ModManagementService(files, log, extractor);
        var supports = new GameSupportService(new TempPathService(_root), log);
        var config = new GameConfigViewModel(supports, new GameDiscoveryService(supports, []), log)
        {
            ModsFolderPath = Mods,
        };

        _installer = new ModInstallationCoordinator(_management, new LocalModScanner(files), extractor, files, log,
            _session, _host, () => config, () => _library, (_, _) => { })
        {
            InstallData = new InstallDataRecorder(_store, new PackageHasher(database)),
        };
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private string Package(string name, params (string Path, string Content)[] entries)
    {
        var path = Path.Combine(_root, name + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, content) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
            writer.Write(content);
        }
        return path;
    }

    private async Task InstallAsync(InstallRequest request)
    {
        if ((await _games.ListGamesAsync()).Count == 0)
            await _games.SaveGameAsync(new Game { DisplayName = "Game" });
        await _installer.InstallAsync(request);
    }

    private static string[] Tree(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => $"{Path.GetRelativePath(folder, f)} = {Convert.ToHexString(File.ReadAllBytes(f))}")
            .Order(StringComparer.Ordinal)
            .ToArray();

    /// <summary>Repeats every installed mod from its install data and compares the two folders.</summary>
    private async Task<List<InstallData>> EveryModRepeatsAsync(string package)
    {
        var records = new List<InstallData>();
        foreach (var mod in _library.AllMods.OrderBy(m => m.Name, StringComparer.Ordinal))
        {
            var data = Assert.Single(await _store.LoadAsync(Game, mod.ModRootPath));
            var again = await _management.RepeatAsync(package, mod.Name, Path.Combine(_root, "again"), data.Result!);

            Assert.Equal(Tree(mod.ModRootPath), Tree(again));
            records.Add(data);
        }
        return records;
    }

    [AvaloniaFact]
    public async Task AFomodWithAChoiceThatIsNotTheDefault()
    {
        var package = Package("armour",
            ("fomod/ModuleConfig.xml", ModuleConfig),
            ("core/armour.esp", "esp"), ("slim/body.nif", "slim"), ("curvy/body.nif", "curvy"));
        _host.RegisterModInstaller(new FomodModInstaller(new SilentLogger(), new LibArchiveExtractor()));
        var curvy = new FomodPreset
        {
            Steps = [new() { Name = "Body", Groups = [new() { Name = "Shape", Options = [new(1, "Curvy")] }] }],
        };

        await InstallAsync(new InstallRequest(package) { Choices = curvy.ToChoices() });

        var data = Assert.Single(await EveryModRepeatsAsync(package));
        Assert.Equal("curvy", File.ReadAllText(Path.Combine(_library.AllMods[0].ModRootPath, "meshes", "body.nif")));
        Assert.Equal(FomodPreset.Installer, data.Choices!.Installer);
        Assert.Equal("Curvy", FomodPreset.Parse(data.Choices.Data)!.Steps[0].Groups[0].Options.Single().Name);
    }

    [AvaloniaFact]
    public async Task AFomodThatPutsOneFileInTwoPlaces()
    {
        var package = Package("twice",
            ("fomod/ModuleConfig.xml", """
                <config>
                  <moduleName>Twice</moduleName>
                  <requiredInstallFiles>
                    <file source="shared.dds" destination="textures/shared.dds" />
                    <file source="shared.dds" destination="meshes/shared.dds" />
                  </requiredInstallFiles>
                </config>
                """),
            ("shared.dds", "dds"));
        _host.RegisterModInstaller(new FomodModInstaller(new SilentLogger(), new LibArchiveExtractor()));

        await InstallAsync(new InstallRequest(package) { Choices = new FomodPreset().ToChoices() });

        var data = Assert.Single(await EveryModRepeatsAsync(package));
        Assert.Equal(2, data.Result!.Count);
        var mod = _library.AllMods.Single().ModRootPath;
        Assert.Equal("dds", File.ReadAllText(Path.Combine(mod, "textures", "shared.dds")));
        Assert.Equal("dds", File.ReadAllText(Path.Combine(mod, "meshes", "shared.dds")));
    }

    [AvaloniaFact]
    public async Task APackageThatBecomesTwoModsWithChosenRoots()
    {
        var package = Package("pack", ("Wrapper/Main/a.esp", "a"), ("Wrapper/Extra/b.esp", "b"));
        _installer.AskInstallLayout = _ => Task.FromResult<InstallLayoutChoice?>(new InstallLayoutChoice(
            [new InstallRoot(@"Wrapper\Main", "Main", null), new InstallRoot(@"Wrapper\Extra", "Extra", null)],
            Merge: false));

        await InstallAsync(new InstallRequest(package));

        var records = await EveryModRepeatsAsync(package);
        Assert.Equal(2, records.Count);
        Assert.Equal(records[0].Package, records[1].Package);
        Assert.NotEqual(records[0].Result, records[1].Result);
    }

    [AvaloniaFact]
    public async Task TheResultIsTheMappingAfterEveryStageInOrder()
    {
        var package = Package("wrapped", ("Wrapper/a.esp", "first"), ("Patch/a.esp", "second"));
        _host.RegisterPostInstallStage(new Then(_ => new FileMapping(
            [new FileMove("Wrapper", ""), new FileMove("missing", "")])));
        _host.RegisterPostInstallStage(new Then(before => new FileMapping(
            before.Append(new FileMove(@"Patch\a.esp", "a.esp")))));

        await InstallAsync(new InstallRequest(package));

        var data = Assert.Single(await EveryModRepeatsAsync(package));
        Assert.Equal([new FileMove(@"Wrapper\a.esp", "a.esp"), new FileMove(@"Patch\a.esp", "a.esp")], data.Result);
        Assert.Equal("second", File.ReadAllText(Path.Combine(_library.AllMods[0].ModRootPath, "a.esp")));
    }

    [AvaloniaFact]
    public async Task AMovedFolderIsRecordedAsTheFilesItHeldAsTheyWereLeft()
    {
        var package = Package("folders", ("Data/textures/a.dds", "a"), ("Data/b.esp", "bb"));
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);
        _host.RegisterPostInstallStage(new Then(_ => new FileMapping([new FileMove("Data", "data")])));

        await InstallAsync(new InstallRequest(package));

        var data = Assert.Single(await EveryModRepeatsAsync(package));
        Assert.Equal([@"Data\b.esp>data\b.esp", @"Data\textures\a.dds>data\textures\a.dds"],
                     data.Result!.Select(m => $"{m.Source}>{m.Destination}").Order(StringComparer.Ordinal));
        Assert.InRange(data.InstalledAt!.Value, before, DateTimeOffset.UtcNow.AddSeconds(1));
        var mod = _library.AllMods.Single().ModRootPath;
        Assert.All(data.Files!, file =>
        {
            var onDisk = new FileInfo(Path.Combine(mod, file.Path.Replace('\\', Path.DirectorySeparatorChar)));
            Assert.Equal((onDisk.Length, onDisk.LastWriteTimeUtc.Ticks), (file.Size, file.Modified));
        });
        Assert.Equal(2, data.Files!.Count);
    }

    [AvaloniaFact]
    public async Task APluginInstallerWithChoicesOfItsOwnForEachPart()
    {
        var package = Package("plugin", ("one/a", "1"), ("two/b", "2"));
        _host.RegisterModInstaller(new Splits());

        await InstallAsync(new InstallRequest(package) { Origin = new ModOrigin("fake", "plugin/1") });

        var records = await EveryModRepeatsAsync(package);
        Assert.Equal([new InstallerChoices("splits", "shared"), new InstallerChoices("splits", "own")],
                     records.Select(r => r.Choices));
        Assert.All(records, r => Assert.Equal(new ModOrigin("fake", "plugin/1"), r.Origin));
    }

    [AvaloniaFact]
    public async Task AFileTheDownloadListKnowsGivesItsOriginWhenInstalledByHand()
    {
        var package = Package("listed", ("a", "1"));
        _session.DescribeDownload = path => new InstallRequest(path) { Origin = new ModOrigin("fake", "listed/1") };

        await InstallAsync(new InstallRequest(package));

        Assert.Equal(new ModOrigin("fake", "listed/1"), Assert.Single(await EveryModRepeatsAsync(package)).Origin);
    }

    [AvaloniaFact]
    public async Task AModFromAFolderHasNoPackage()
    {
        var folder = Path.Combine(_root, "loose");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "a.esp"), "a");

        await InstallAsync(new InstallRequest(folder));

        var data = Assert.Single(await _store.LoadAsync(Game, _library.AllMods.Single().ModRootPath));
        Assert.Null(data.Package);
        Assert.NotEmpty(data.Result!);
    }

    [AvaloniaFact]
    public async Task AFailedUpdateKeepsThePreviousInstallDataAndAFailedInstallRecordsNone()
    {
        var first = Package("first", ("a", "1"));
        await InstallAsync(new InstallRequest(first) { Name = "Mod" });
        var mod = _library.AllMods.Single();
        var recorded = Assert.Single(await _store.LoadAsync(Game, mod.ModRootPath));
        _host.RegisterPostInstallStage(new Then(_ => new FileMapping([new FileMove("a", "../../out")])));

        await InstallAsync(new InstallRequest(first) { FolderToUpdate = mod.ModRootPath });
        await InstallAsync(new InstallRequest(Package("second", ("a", "2"))) { Name = "Other" });

        Assert.Equal(recorded.Result, Assert.Single(await _store.LoadAsync(Game, mod.ModRootPath)).Result);
        var failed = _library.AllMods.Single(m => m.Name == "Other");
        Assert.Empty(await _store.LoadAsync(Game, failed.ModRootPath));
    }

    [AvaloniaFact]
    public async Task ACancelledInstallRecordsNothingAndACancelledUpdateKeepsTheInstallData()
    {
        await InstallAsync(new InstallRequest(Package("kept", ("a", "1"))) { Name = "Kept" });
        var mod = _library.AllMods.Single();
        var recorded = Assert.Single(await _store.LoadAsync(Game, mod.ModRootPath));
        _host.RegisterPostInstallStage(new Then(mapping =>
        {
            _library.AllMods.Single(m => m.IsInstalling).CancelInstall();
            return mapping;
        }));

        await InstallAsync(new InstallRequest(Package("update", ("a", "2"))) { FolderToUpdate = mod.ModRootPath });
        await InstallAsync(new InstallRequest(Package("new", ("a", "3"))) { Name = "New" });

        Assert.Same(mod, Assert.Single(_library.AllMods));
        Assert.Equal(recorded.Package, Assert.Single(await _store.LoadAsync(Game, mod.ModRootPath)).Package);
    }

    [AvaloniaFact]
    public async Task RepeatingWithAPackageThatLacksASourceLeavesNoMod()
    {
        var package = Package("short", ("a", "1"));

        await Assert.ThrowsAsync<InvalidDataException>(() => _management.RepeatAsync(
            package, "Mod", Mods, [new FileMove("a", "a"), new FileMove("b", "b")]));

        Assert.Empty(Directory.GetDirectories(Mods, "Mod*"));
    }

    private sealed class Then(Func<FileMapping, FileMapping> change) : IPostInstallStage
    {
        public Task<FileMapping> TransformAsync(string archivePath, FileMapping fileMapping, IInstallContext ctx) =>
            Task.FromResult(change(fileMapping));
    }

    private sealed class Splits : IModInstaller
    {
        public string Name => "splits";
        public bool CanInstall(string archivePath) => true;

        public Task<InstallResult> InstallAsync(string archivePath, IInstallContext ctx) =>
            Task.FromResult(InstallResult.Success(
            [
                new InstalledPart("One", new FileMapping([new FileMove("one", "")])),
                new InstalledPart("Two", new FileMapping([new FileMove("two", "")]), null, "own"),
            ], "shared"));
    }
}
