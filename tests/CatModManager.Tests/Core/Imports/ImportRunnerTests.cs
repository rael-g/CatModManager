using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using CatModManager.Core.Imports;
using CatModManager.Core.Models;
using CatModManager.Core.Recipes;
using CatModManager.Core.Services;
using CatModManager.Core.Services.Downloads;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CatModManager.Tests.Core.Imports;

[Integration]
public sealed class ImportRunnerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-import-" + Path.GetRandomFileName());
    private readonly AppDatabase _database;
    private readonly SqliteGameService _games;
    private readonly SqliteProfileService _profiles;
    private readonly SqliteInstallDataStore _installData;
    private readonly SqlitePluginDataStore _pluginData;
    private readonly FakeSource _source = new();
    private readonly CountedReads _reads;
    private readonly Host _host;
    private readonly Game _game;
    private DownloadService _downloads = null!;
    private ImportRunner _runner = null!;
    private Importer _importer = null!;

    public ImportRunnerTests()
    {
        Directory.CreateDirectory(_root);
        _database = new AppDatabase(new TempPathService(_root));
        _games = new SqliteGameService(_database);
        _profiles = new SqliteProfileService(_database);
        _installData = new SqliteInstallDataStore(_database);
        _pluginData = new SqlitePluginDataStore(_database, new MockLogService());
        _reads = new CountedReads(_installData);
        _host = new Host(_profiles);
        _game = new Game
        {
            DisplayName = "game", GameSupportId = "game", BaseDataPath = _root,
            ModsFolderPath = Path.Combine(_root, "mods"), DownloadsFolderPath = Path.Combine(_root, "downloads"),
            GameExecutablePath = Path.Combine(_root, "Game.exe"),
        };
        _game.Id = _games.SaveGameAsync(_game).Result;
        Directory.CreateDirectory(_game.DownloadsFolderPath);
        Start();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch { }
    }

    /// <summary>The application, started again over what it had stored.</summary>
    private void Start() =>
        StartWith(_games, _profiles, _pluginData, new SqliteOverwriteRegistry(_database));

    private void StartWith(IGameService games, IProfileService profiles, IPluginDataStore pluginData,
        IOverwriteRegistry overwrites)
    {
        var log = new MockLogService();
        _downloads = new DownloadService(new SqliteDownloadStore(_database), new UncontestedLock(), _games,
            DownloadFakes.Supports(), [_source], new FakeDownloadHost(), log, new SystemClock(),
            new FileTransfer(new HttpClient()));
        _downloads.GamesLoaded();

        var extractor = new LibArchiveExtractor();
        var store = new ImportStore(_database);
        _runner = new ImportRunner(store, _downloads, _games,
            new ModManagementService(new PhysicalFileService(), log, extractor),
            new InstallDataRecorder(_reads, new PackageHasher(_database)), profiles, overwrites, extractor, _host, log);
        _host.Games = games;
        _importer = new Importer(games, profiles, pluginData, overwrites, store, _runner, _downloads, _host, log);
    }

    /// <summary>A zip of one file named after it, and the package of a recipe that installs it.</summary>
    private (string Path, RecipePackageEntry Entry) Package(string name, string? folder = null)
    {
        var zip = Path.Combine(folder ?? _root, name + ".zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry(name + ".txt").Open()))
            writer.Write(name);

        var sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(zip)));
        return (zip, new RecipePackageEntry
        {
            File = new RecipePackageFile(name + ".zip", Sha256: sha256),
            Result = [new FileMove(name + ".txt", name + ".txt")],
        });
    }

    private static RecipeMod Mod(string name, params RecipePackageEntry[] packages) =>
        new() { Name = name, Version = "1", Packages = packages };

    private async Task<long> Import(string profile, params RecipeMod[] mods) =>
        await Import(new Recipe { Game = new RecipeGame(null, "Game.exe"), Mods = mods }, profile);

    private Task<long> Import(Recipe recipe, string profile, params RecipeAttachment[] files) =>
        Import(recipe, profile, null, files);

    private async Task<long> Import(Recipe recipe, string profile, IReadOnlyDictionary<int, string>? folders,
        params RecipeAttachment[] files)
    {
        var target = await new ImportTargets(_installData, new PackageHasher(_database), DownloadFakes.Supports())
            .ReadAsync((await _games.LoadGameAsync(_game.Id))!, recipe, [_source], []);
        var id = await _importer.ImportAsync(new ConfirmedImport(_game.Id, recipe, ImportPlan.For(recipe, target), profile)
        {
            Files = files,
            Folders = folders ?? new Dictionary<int, string>(),
        });
        await Settled();
        return id;
    }

    private async Task Settled()
    {
        for (var i = 0; i < 3; i++)
        {
            await _downloads.WhenIdle();
            await _runner.Last;
        }
    }

    /// <summary>The user points at the file of the item of a mod.</summary>
    private async Task<bool> Give(string mod, string file)
    {
        var waiting = _downloads.Items.Where(i => i.Name == mod && i.ForImport).ToList();
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));
        var item = waiting.FirstOrDefault(i => i.Reference.Contains(sha256)) ?? waiting[0];
        var taken = await _runner.SupplyAsync(item.Id, file);
        await Settled();
        return taken;
    }

    /// <summary>The mods the profile has on, the top first.</summary>
    private async Task<string> Enabled(long profile) => string.Join(" ",
        (await _profiles.LoadProfileAsync(profile))!.Mods.Where(m => m.IsEnabled).Select(m => m.Name));

    private string Installed(string mod) => string.Join(" ",
        Directory.GetFiles(Path.Combine(_game.ModsFolderPath, mod)).Select(Path.GetFileName).Order());

    [Fact]
    public async Task WhatIsHereIsInstalledAndTheRestArrivesInAnyOrder()
    {
        var here = Package("here", _game.DownloadsFolderPath);
        var (one, two) = (Package("one"), Package("two"));

        var profile = await Import("new", Mod("first", one.Entry), Mod("here", here.Entry), Mod("last", two.Entry));

        Assert.Equal("here", await Enabled(profile));
        Assert.Equal(2, _downloads.Items.Count(i => i.ForImport));

        await Give("last", two.Path);
        await Give("first", one.Path);

        Assert.Equal("first here last", await Enabled(profile));
        Assert.Equal("one.txt", Installed("first"));
        Assert.DoesNotContain(_downloads.Items, i => i.ForImport);
        Assert.Empty(new ImportStore(_database).LoadAll());
    }

    [Fact]
    public async Task OnlyTheExpectedFileIsTakenForAnItemAndItIsKeptWithTheDownloads()
    {
        var (missing, other) = (Package("m"), Package("other"));
        var profile = await Import("p", Mod("m", missing.Entry));

        Assert.False(await Give("m", other.Path));
        Assert.Contains("not the file", Assert.Single(_downloads.Items).Message);
        Assert.True(await Give("m", missing.Path));

        Assert.Equal("m", await Enabled(profile));
        Assert.True(File.Exists(Path.Combine(_game.DownloadsFolderPath, "m.zip")));
    }

    [Fact]
    public async Task AnImportAfterAnotherEnablesWhatTheGameHasAndChangesNoOtherProfile()
    {
        var a = Package("a", _game.DownloadsFolderPath);
        var first = await Import("first", Mod("a", a.Entry));
        var before = await Enabled(first);

        var second = await Import("first", Mod("a", a.Entry));

        Assert.Equal("a", await Enabled(second));
        Assert.Equal(before, await Enabled(first));
        Assert.Equal(["first", "first (2)"], (await _profiles.ListProfilesAsync(_game.Id)).Select(p => p.Name));
        Assert.Single(Directory.GetDirectories(_game.ModsFolderPath));
    }

    [Fact]
    public async Task AModArrivesAfterTheNearestEarlierOneEvenWhenTheProfileWasReordered()
    {
        var (b, c) = (Package("b", _game.DownloadsFolderPath), Package("c", _game.DownloadsFolderPath));
        var missing = Package("m");
        var profile = await Import("p", Mod("a", b.Entry), Mod("b", c.Entry), Mod("m", missing.Entry));
        await StoredProfiles.EditAsync(_profiles, profile, mods => mods.Reverse(0, 2));

        await Give("m", missing.Path);

        Assert.Equal("b m a", await Enabled(profile));
    }

    [Fact]
    public async Task WithTheEarlierModRemovedItGoesAfterTheOneBeforeThat()
    {
        var (a, b) = (Package("a", _game.DownloadsFolderPath), Package("b", _game.DownloadsFolderPath));
        var x = Package("x", _game.DownloadsFolderPath);
        var missing = Package("m");
        await Import("other", Mod("x", x.Entry));
        var profile = await Import("p", Mod("a", a.Entry), Mod("x", x.Entry), Mod("b", b.Entry), Mod("m", missing.Entry));
        await _profiles.UninstallModAsync(_game.Id, Path.Combine(_game.ModsFolderPath, "b"));

        await Give("m", missing.Path);

        Assert.Equal("a x m", await Enabled(profile));
    }

    [Fact]
    public async Task TwoProfilesWaitingForOnePackageShareItsItem()
    {
        var missing = Package("m");
        var first = await Import("first", Mod("m", missing.Entry));
        var second = await Import("second", Mod("m", missing.Entry));
        Assert.Single(_downloads.Items);

        await Give("m", missing.Path);

        Assert.Equal(("m", "m"), (await Enabled(first), await Enabled(second)));
        Assert.Single(Directory.GetDirectories(_game.ModsFolderPath));
    }

    [Fact]
    public async Task DeletingTheProfileCancelsItsItemsButNotAPackageAnotherWaitsFor()
    {
        var (shared, alone) = (Package("shared"), Package("alone"));
        var gone = await Import("gone", Mod("shared", shared.Entry), Mod("alone", alone.Entry));
        await Import("kept", Mod("shared", shared.Entry));

        await _profiles.DeleteProfileAsync(gone);
        await _runner.AdvanceAsync();

        Assert.Equal("shared", Assert.Single(_downloads.Items).Name);
    }

    [Fact]
    public async Task AModOfSeveralPackagesIsEnabledWhenAllAreIn()
    {
        var (main, patch) = (Package("main"), Package("patch"));
        var profile = await Import("p", Mod("joined", main.Entry, patch.Entry));
        Assert.Equal(2, _downloads.Items.Count);

        await Give("joined", main.Path);
        Assert.Equal("", await Enabled(profile));

        await Give("joined", patch.Path);

        Assert.Equal("joined", await Enabled(profile));
        Assert.Equal("main.txt patch.txt", Installed("joined"));
        Assert.Equal(2, (await _installData.LoadAsync(_game.Id, Path.Combine(_game.ModsFolderPath, "joined"))).Count);
    }

    [Fact]
    public async Task NothingOfAModIsInTheGameUntilAllItsPackagesAreIn()
    {
        var (main, patch) = (Package("main"), Package("patch"));
        var profile = await Import("p", Mod("joined", main.Entry, patch.Entry));
        await Give("joined", main.Path);

        Assert.False(Directory.Exists(Path.Combine(_game.ModsFolderPath, "joined")));
        Assert.Contains(_downloads.Items,
            i => i is { Message: "Waits for the other packages of the mod.", Hold: ImportHold.OtherPackages });

        _downloads.Remove(_downloads.Items.First(i => i.State == DownloadState.WaitingForUser).Id);
        await Settled();

        Assert.False(Directory.Exists(Path.Combine(_game.ModsFolderPath, "joined")));
        Assert.Empty(new ImportStore(_database).LoadAll());
        Assert.DoesNotContain(_downloads.Items, i => i.ForImport);
        Assert.Equal("", await Enabled(profile));
    }

    [Fact]
    public async Task GivingUpNeverDeletesAModTheGameHas()
    {
        var missing = Package("m");
        await Import("first", Mod("m", missing.Entry));
        await Import("second", Mod("m", missing.Entry));
        var second = new ImportStore(_database).LoadAll().Last().Id;
        _host.DiesAfter = 1;
        await Give("m", missing.Path);
        _host.DiesAfter = null;

        await _runner.GiveUpAsync([new ImportWant(second, 0, 0)]);

        Assert.Equal("m.txt", Installed("m"));
        Assert.Single(await _installData.LoadAsync(_game.Id, Path.Combine(_game.ModsFolderPath, "m")));
    }

    [Fact]
    public async Task AnAnswerAlreadyGivenIsNotAskedAgain()
    {
        var (main, patch) = (Package("main", _game.DownloadsFolderPath), Package("patch", _game.DownloadsFolderPath));
        _host.Answers = [new FileMove("main.txt", "a")];
        _host.Refuses.Add("patch");
        var profile = await Import("p", Mod("joined", main.Entry with { Result = null }, patch.Entry with { Result = null }));

        await _downloads.Install(_downloads.Items.First(i => i.Reference.Contains(main.Entry.File!.Sha256!)).Id);
        await Settled();
        await _downloads.Install(_downloads.Items.First(i => i.Reference.Contains(patch.Entry.File!.Sha256!)).Id);
        await Settled();
        _host.Refuses.Clear();
        _host.Answers = [new FileMove("patch.txt", "b")];
        await _downloads.Install(_downloads.Items.First(i => i.Reference.Contains(patch.Entry.File!.Sha256!)).Id);
        await Settled();

        Assert.Equal(["main", "patch", "patch"], _host.Asked);
        Assert.Equal("a b", Installed("joined"));
        Assert.Equal("joined", await Enabled(profile));
    }

    [Fact]
    public async Task AnInstallerThatHasToAskWaitsForTheUser()
    {
        var asked = Package("asked", _game.DownloadsFolderPath);
        _host.Answers = [new FileMove("asked.txt", "chosen.txt")];

        var profile = await Import("p", Mod("asked", asked.Entry with { Result = null }));

        var item = Assert.Single(_downloads.Items);
        Assert.Equal(("", "Needs your answer to install.", ImportHold.Answer),
                     (await Enabled(profile), item.Message, item.Hold));

        await _downloads.Install(item.Id);
        await Settled();

        Assert.Equal("chosen.txt", Installed("asked"));
        Assert.Equal("asked", await Enabled(profile));
    }

    [Fact]
    public async Task AResultKnownByContentIsFoundInThePackage()
    {
        var package = Package("c", _game.DownloadsFolderPath);
        var md5 = Convert.ToHexStringLower(MD5.HashData("c"u8));

        await Import("p", Mod("c", package.Entry with { Result = null, Contents = [new("renamed.txt", md5)] }));

        Assert.Equal("renamed.txt", Installed("c"));
    }

    [Fact]
    public async Task APackageThatDoesNotHoldItsResultLeavesNoMod()
    {
        var package = Package("broken", _game.DownloadsFolderPath);

        var profile = await Import("p", Mod("broken", package.Entry with { Result = [new("absent", "a")] }));

        Assert.Contains("does not hold", Assert.Single(_downloads.Items).Message);
        Assert.False(Directory.Exists(Path.Combine(_game.ModsFolderPath, "broken")));
        Assert.Equal("", await Enabled(profile));
    }

    [Fact]
    public async Task KilledBeforeTheModWasPutInTheProfileItIsFinishedAtTheNextStart()
    {
        var (main, patch) = (Package("main", _game.DownloadsFolderPath), Package("patch", _game.DownloadsFolderPath));
        _host.Dies = true;
        var profile = await Import("p", Mod("joined", main.Entry, patch.Entry));
        Assert.Equal("", await Enabled(profile));

        _host.Dies = false;
        Start();
        await _runner.AdvanceAsync();

        Assert.Equal("joined", await Enabled(profile));
        Assert.Single(Directory.GetDirectories(_game.ModsFolderPath));
        Assert.Equal(2, (await _installData.LoadAsync(_game.Id, Path.Combine(_game.ModsFolderPath, "joined"))).Count);
    }

    [Fact]
    public async Task KilledAfterTheModWasPutInTheProfileItIsThereOnceAtTheNextStart()
    {
        var package = Package("m", _game.DownloadsFolderPath);
        _host.DiesOnceStored = true;
        var profile = await Import("p", Mod("m", package.Entry));

        _host.DiesOnceStored = false;
        Start();
        await _runner.AdvanceAsync();

        Assert.Equal("m", await Enabled(profile));
        Assert.Single(Directory.GetDirectories(_game.ModsFolderPath));
    }

    [Fact]
    public async Task KilledBeforeAnyItemWasListedTheItemsComeAtTheNextStart()
    {
        var missing = Package("m");
        var profile = await Import("p", Mod("m", missing.Entry));
        foreach (var record in new SqliteDownloadStore(_database).Load())
            new SqliteDownloadStore(_database).Delete(record.Id);

        Start();
        await _runner.AdvanceAsync();
        await Give("m", missing.Path);

        Assert.Equal("m", await Enabled(profile));
    }

    [Fact]
    public async Task WhatTheRecipeBringsGoesToTheNewProfile()
    {
        var bundled = Package("bundled");
        var loose = Path.Combine(_root, "loose.ini");
        File.WriteAllText(loose, "x");
        var recipe = new Recipe
        {
            Game = new RecipeGame(null, "Game.exe"),
            Mods = [Mod("bundled", bundled.Entry with { LocalFile = "local/0.zip" })],
            MountPoints = [new RecipeMountPoint("Ini", "ini")],
            PluginData = new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                ["absent-plugin"] = new Dictionary<string, string> { ["k"] = "{\"a\":1}", ["bad"] = "{" },
            },
        };

        var profile = await Import(recipe, "p",
            new RecipeAttachment("local/0.zip", bundled.Path), new RecipeAttachment("files/0/sub/loose.ini", loose));

        Assert.Equal("p overrides bundled", await Enabled(profile));
        Assert.Equal("x", File.ReadAllText(Path.Combine(_game.ModsFolderPath, "p overrides", "sub", "loose.ini")));
        Assert.True(File.Exists(Path.Combine(_game.DownloadsFolderPath, "bundled.zip")));
        Assert.Equal("{\"a\":1}", Assert.Single(_pluginData.AllOf(profile)["absent-plugin"]).Value);
        var exported = _pluginData.ForRecipe(profile, []);
        Assert.Equal((0, "absent-plugin"), (exported.Values.Count, Assert.Single(exported.NotLoaded)));
        Assert.Equal("ini", Assert.Single((await _games.LoadGameAsync(_game.Id))!.UserMountPoints).Path);
    }

    [Fact]
    public async Task AnotherFolderForAMountPointTheGameHasIsAnotherMountPoint()
    {
        var had = Path.Combine(Path.GetDirectoryName(_root)!, "had");
        var other = Path.Combine(Path.GetDirectoryName(_root)!, "other");
        _game.UserMountPoints.Add(new MountPointDef("mine", "Ini", had));
        await _games.SaveGameAsync(_game);
        var mod = Package("m", _game.DownloadsFolderPath);
        var recipe = new Recipe
        {
            Game = new RecipeGame(null, "Game.exe"),
            Mods = [Mod("m", mod.Entry) with { MountPoint = 0 }],
            MountPoints = [new RecipeMountPoint("Ini", null)],
        };

        var profile = await Import(recipe, "p", new Dictionary<int, string> { [0] = other });

        var points = (await _games.LoadGameAsync(_game.Id))!.UserMountPoints;
        var added = Assert.Single(points, p => p.Id != "mine");
        Assert.Equal((had, other), (points.Single(p => p.Id == "mine").Path, added.Path));
        Assert.Equal(added.Id, (await _profiles.LoadProfileAsync(profile))!.Mods.Single().MountPointId);
    }

    [Fact]
    public async Task AModTheGameHasKeepsItsGroups()
    {
        var a = Package("a", _game.DownloadsFolderPath);
        var first = await Import("first", Mod("a", a.Entry) with { Groups = ["Mine"] });

        var second = await Import("second", Mod("a", a.Entry) with { Groups = ["Theirs"] });

        Assert.Equal("Mine", (await _profiles.LoadProfileAsync(second))!.Mods.Single().Group);
        Assert.Equal("Mine", (await _profiles.LoadProfileAsync(first))!.Mods.Single().Group);
    }

    [Fact]
    public async Task AModAnotherImportInstalledKeepsItsGroups()
    {
        var missing = Package("m");
        await Import("first", Mod("m", missing.Entry) with { Groups = ["Mine"] });
        var second = await Import("second", Mod("m", missing.Entry) with { Groups = ["Theirs"] });

        await Give("m", missing.Path);

        Assert.Equal("Mine", (await _profiles.LoadProfileAsync(second))!.Mods.Single().Group);
    }

    [Fact]
    public async Task AFolderAnotherModTookSinceAKillIsNotTakenForTheImports()
    {
        var (other, missing) = (Package("other", _game.DownloadsFolderPath), Package("m"));
        await Import("first", Mod("other", other.Entry));
        var profile = await Import("second", Mod("m", missing.Entry));
        var store = new ImportStore(_database);
        var import = store.LoadAll().Single();
        store.Save(import.Id, import.Mods[0] with { Folder = Path.Combine(_game.ModsFolderPath, "other") });

        await Give("m", missing.Path);

        Assert.Equal("m", await Enabled(profile));
        Assert.Equal(("other.txt", "m.txt"), (Installed("other"), Installed("m")));
    }

    [Fact]
    public async Task APassReadsTheInstallDataOfTheGameOnce()
    {
        var here = Package("here", _game.DownloadsFolderPath);
        await Import("first", Mod("here", here.Entry));
        await Import("second", Mod("a", Package("a").Entry), Mod("b", Package("b").Entry), Mod("c", Package("c").Entry));
        (_reads.OfOne, _reads.OfAll) = (0, 0);

        await _runner.AdvanceAsync();

        Assert.Equal((0, 1), (_reads.OfOne, _reads.OfAll));
    }

    [Theory]
    [InlineData(nameof(IGameService.SaveGameAsync))]
    [InlineData(nameof(IPluginDataStore.Store))]
    [InlineData(nameof(IOverwriteRegistry.RegisterAsync))]
    [InlineData(nameof(IProfileService.AddCaptureFolderAsync))]
    public async Task KilledWhileBeingPreparedItIsUndoneAtTheNextStart(string at)
    {
        var loose = Path.Combine(_root, "loose.ini");
        File.WriteAllText(loose, "x");
        var had = Package("had", _game.DownloadsFolderPath);
        await Import("first", Mod("had", had.Entry));
        var recipe = new Recipe
        {
            Game = new RecipeGame(null, "Game.exe"),
            Mods = [Mod("had", had.Entry), Mod("m", Package("m").Entry)],
            MountPoints = [new RecipeMountPoint("Ini", "ini")],
            PluginData = new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                ["plugin"] = new Dictionary<string, string> { ["k"] = "1" },
            },
        };
        var app = new Kill(at);
        StartWith(app.Of<IGameService>(_games), app.Of<IProfileService>(_profiles),
            app.Of<IPluginDataStore>(_pluginData), app.Of<IOverwriteRegistry>(new SqliteOverwriteRegistry(_database)));

        await Assert.ThrowsAnyAsync<Exception>(() =>
            Import(recipe, "second", new RecipeAttachment("files/0/loose.ini", loose)));
        Start();
        await _runner.AdvanceAsync();

        Assert.Equal(["first"], (await _profiles.ListProfilesAsync(_game.Id)).Select(p => p.Name));
        Assert.Equal(["had"], Directory.GetDirectories(_game.ModsFolderPath).Select(Path.GetFileName));
        Assert.Equal(["had"], _installData.ModsOf(_game.Id).Select(m => m.Name));
        Assert.Empty(new ImportStore(_database).LoadAll());
        Assert.Empty(_downloads.Items);
    }

    private static Recipe WithAMountPoint(params RecipeMod[] mods) => new()
    {
        Game = new RecipeGame(null, "Game.exe"),
        Mods = mods,
        MountPoints = [new RecipeMountPoint("Ini", "ini")],
    };

    private async Task<IEnumerable<string>> MountPoints() =>
        (await _games.LoadGameAsync(_game.Id))!.UserMountPoints.Select(mp => mp.Name);

    [Fact]
    public async Task AnImportThatFailsAfterAddingMountPointsLeavesNone()
    {
        var gone = new RecipeAttachment("files/0/loose.ini", Path.Combine(_root, "not there"));

        await Assert.ThrowsAnyAsync<IOException>(
            () => Import(WithAMountPoint(Mod("m", Package("m").Entry)), "p", gone));

        Assert.Empty(await MountPoints());
        Assert.Empty(await _profiles.ListProfilesAsync(_game.Id));
    }

    [Theory]
    [InlineData("before")]
    [InlineData("after")]
    public async Task KilledAroundTheAddingOfMountPointsNoneIsLeftAtTheNextStart(string moment)
    {
        var recipe = WithAMountPoint(Mod("m", Package("m").Entry));
        _host.DiesAdding = moment;
        await Assert.ThrowsAnyAsync<IOException>(() => Import(recipe, "p"));

        _host.DiesAdding = null;
        Start();
        await _runner.AdvanceAsync();

        Assert.Empty(await MountPoints());
        Assert.Empty(await _profiles.ListProfilesAsync(_game.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMountPointSomethingElseCameToUseStaysWhenTheImportIsUndone(bool anotherProfile)
    {
        _host.DiesAdding = "after";
        await Assert.ThrowsAnyAsync<IOException>(
            () => Import(WithAMountPoint(Mod("m", Package("m").Entry)), "p"));
        var added = (await _games.LoadGameAsync(_game.Id))!.UserMountPoints.Single().Id;
        var folder = Directory.CreateDirectory(Path.Combine(_game.ModsFolderPath, "theirs")).FullName;
        var mod = new Mod("theirs", folder, 0) { MountPointId = added, GameMountPointId = added };
        var theirs = new Profile { Name = "theirs", GameId = _game.Id, Mods = [mod] };
        await _profiles.SaveProfileAsync(theirs);
        // A mod of the game keeps its mount point when no profile lists it any more.
        if (!anotherProfile) await _profiles.DeleteProfileAsync(theirs.Id);

        _host.DiesAdding = null;
        Start();
        await _runner.AdvanceAsync();

        Assert.Equal(["Ini"], await MountPoints());
    }

    /// <summary>The application dying at a call: that one and every later one fail.</summary>
    private sealed class Kill(string at)
    {
        private bool _dead;

        public T Of<T>(T inner) where T : class
        {
            var proxy = DispatchProxy.Create<T, Proxy>();
            var dying = (Proxy)(object)proxy;
            (dying.Inner, dying.Kill) = (inner, this);
            return proxy;
        }

        public class Proxy : DispatchProxy
        {
            public object Inner = null!;
            public object Kill = null!;

            protected override object? Invoke(MethodInfo? method, object?[]? args)
            {
                var kill = (Kill)Kill;
                if (kill._dead |= method!.Name == kill.At) throw new IOException("killed");
                return method.Invoke(Inner, args);
            }
        }

        private string At => at;
    }

    private sealed class CountedReads(IInstallDataStore store) : IInstallDataStore
    {
        public int OfOne { get; set; }
        public int OfAll { get; set; }

        public Task<IReadOnlyList<InstallData>> LoadAsync(long gameId, string modRootPath)
        {
            OfOne++;
            return store.LoadAsync(gameId, modRootPath);
        }

        public Task<IReadOnlyDictionary<string, IReadOnlyList<InstallData>>> LoadAllAsync(long gameId)
        {
            OfAll++;
            return store.LoadAllAsync(gameId);
        }

        public Task SaveAsync(long gameId, Mod mod, InstallData data) => store.SaveAsync(gameId, mod, data);
        public Task AppendAsync(long gameId, Mod mod, InstallData data) => store.AppendAsync(gameId, mod, data);
        public IReadOnlyList<StoredMod> ModsOf(long gameId) => store.ModsOf(gameId);
        public IReadOnlyList<InstalledOrigin> OriginsOf(string source) => store.OriginsOf(source);
        public Task SetOriginAsync(long gameId, string modRootPath, string md5, ModOrigin origin) =>
            store.SetOriginAsync(gameId, modRootPath, md5, origin);
        public Task AdoptAsync(IReadOnlyList<AdoptedOrigin> origins) => store.AdoptAsync(origins);
        public IReadOnlyList<OwedPackage> PackagesWithoutHashes() => store.PackagesWithoutHashes();
        public Task SetPackageAsync(long modId, int position, InstallPackage package) =>
            store.SetPackageAsync(modId, position, package);
    }

    [Fact]
    public async Task APackageJoinedByItsInstallerKeepsTheSpellingThatIsThere()
    {
        var (main, patch) = (Package("main", _game.DownloadsFolderPath), Package("patch", _game.DownloadsFolderPath));
        _host.Silent["patch"] = new FileMove("patch.txt", "data/patch.txt");

        await Import("p", Mod("joined",
            main.Entry with { Result = [new("main.txt", "Data/main.txt")] }, patch.Entry with { Result = null }));

        var folder = Path.Combine(_game.ModsFolderPath, "joined");
        Assert.Equal(["Data"], Directory.GetDirectories(folder).Select(Path.GetFileName));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(folder, "Data")).Length);
    }

    [Fact]
    public async Task WithoutTheSpaceToUnpackItSaysSoAndTriesAgainLater()
    {
        var here = Package("here", _game.DownloadsFolderPath);
        _runner.FreeSpace = _ => 3;

        var profile = await Import("p", Mod("here", here.Entry));

        Assert.Contains("free space", Assert.Single(_downloads.Items).Message);
        Assert.Equal("", await Enabled(profile));

        _runner.FreeSpace = _ => long.MaxValue;
        await _runner.AdvanceAsync();

        Assert.Equal("here", await Enabled(profile));
    }

    private sealed class Host(IProfileService profiles) : IImportHost
    {
        public bool Dies { get; set; }

        /// <summary>How many changes of a profile are still made before it dies.</summary>
        public int? DiesAfter { get; set; }

        /// <summary>Whether it dies with the next change already stored.</summary>
        public bool DiesOnceStored { get; set; }
        public IReadOnlyList<FileMove> Answers { get; set; } = [];

        public IGameService Games { get; set; } = null!;

        /// <summary>Dies when the mount points are added: "before" or "after" they are.</summary>
        public string? DiesAdding { get; set; }

        public async Task AddMountPointsAsync(long gameId, IReadOnlyList<MountPointDef> mountPoints)
        {
            if (DiesAdding == "before") throw new IOException("killed");

            var game = (await Games.LoadGameAsync(gameId))!;
            game.UserMountPoints.AddRange(mountPoints);
            await Games.SaveGameAsync(game);
            if (DiesAdding == "after") throw new IOException("killed");
        }

        public async Task RemoveMountPointsAsync(long gameId, IReadOnlyList<string> ids)
        {
            if (DiesAdding != null) throw new IOException("killed");

            var game = (await Games.LoadGameAsync(gameId))!;
            game.UserMountPoints.RemoveAll(mp => ids.Contains(mp.Id));
            await Games.SaveGameAsync(game);
        }

        public async Task EditProfileAsync(long gameId, long profileId, Func<List<Mod>, Mod> edit)
        {
            if (Dies || DiesAfter-- <= 0) throw new IOException("killed");

            await StoredProfiles.EditAsync(profiles, profileId, mods => edit(mods));
            if (DiesOnceStored) throw new IOException("killed");
        }

        /// <summary>What each package installs as; one not here has to ask.</summary>
        public Dictionary<string, FileMove> Silent { get; } = [];
        public List<string> Asked { get; } = [];

        public Task<PlannedInstall?> PlanAsync(PlanRequest request)
        {
            var name = Path.GetFileNameWithoutExtension(request.Package);
            if (Silent.TryGetValue(name, out var move))
                return Task.FromResult<PlannedInstall?>(new([move], request.Choices));
            if (!request.MayAsk) return Task.FromResult<PlannedInstall?>(null);

            Asked.Add(name);
            return Task.FromResult(Refuses.Contains(name) ? null : new PlannedInstall(Answers, request.Choices));
        }

        public HashSet<string> Refuses { get; } = [];
    }
}
