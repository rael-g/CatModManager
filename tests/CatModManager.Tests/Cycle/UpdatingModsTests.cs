using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>
/// An update leaves the mod as a clean install of the new version would, plus what the user put
/// there.
/// </summary>
[Integration]
public sealed class UpdatingModsTests : IDisposable
{
    private const long Game = 1;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-update-" + Path.GetRandomFileName());
    private readonly AppSessionState _session = new() { ReadOpenGameId = () => Game };
    private readonly UiExtensionHost _host = new();
    private readonly ModLibrary _library = new();
    private readonly MockLogService _log = new();
    private readonly List<string> _lines = [];
    private readonly ModInstallationCoordinator _installer;
    private readonly SqliteInstallDataStore _store;
    private readonly SqliteGameService _games;
    private readonly SqliteProfileService _profiles;
    private readonly ModManagementService _management;
    private readonly List<SameNameQuestion> _asked = [];

    private string Mods => Path.Combine(_root, "mods");

    public UpdatingModsTests()
    {
        Directory.CreateDirectory(Mods);

        _log.OnLog += entry => _lines.Add(entry.Text);
        var files = new PhysicalFileService();
        var extractor = new LibArchiveExtractor();
        var database = new AppDatabase(new TempPathService(_root));
        _store = new SqliteInstallDataStore(database);
        _games = new SqliteGameService(database);
        _profiles = new SqliteProfileService(database);
        var supports = new GameSupportService(new TempPathService(_root), _log);
        var config = new GameConfigViewModel(supports, new GameDiscoveryService(supports, []), _log)
        {
            ModsFolderPath = Mods,
        };

        _management = new ModManagementService(files, _log, extractor);
        _installer = new ModInstallationCoordinator(_management,
            new LocalModScanner(files), extractor, files, _log, _session, _host, () => config, () => _library,
            (_, _) => { })
        {
            InstallData = new InstallDataRecorder(_store, new PackageHasher(database)),
        };
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaFact]
    public async Task WhatTheNewVersionDroppedRenamedMovedOrRecasedIsDeletedAndTheUsersFilesStay()
    {
        var mod = await InstallVersionAsync(1,
            ("keep.esp", "one"), ("dropped.esp", "d"), ("old-name.dds", "r"), ("textures/moved.dds", "m"),
            ("Meshes/Case.nif", "c"), ("gone/deep/only.txt", "o"), ("edited.ini", "packed"),
            ("replaced.ini", "packed"));
        Write(mod, "mine.txt", "by hand");
        Write(mod, "gone/mine.txt", "by hand");
        Write(mod, "edited.ini", "edited");
        File.SetLastWriteTimeUtc(Full(mod, "edited.ini"), DateTime.UtcNow.AddMinutes(1));
        Write(mod, "replaced.ini", "another file, older");
        File.SetLastWriteTimeUtc(Full(mod, "replaced.ini"), new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        await UpdateAsync(mod, 2,
            ("keep.esp", "two"), ("new-name.dds", "r"), ("elsewhere/moved.dds", "m"), ("meshes/case.nif", "c"));

        Assert.Equal(
            [
                "edited.ini=edited", "elsewhere/", "elsewhere/moved.dds=m", "gone/", "gone/mine.txt=by hand",
                "keep.esp=two", "meshes/", "meshes/case.nif=c", "mine.txt=by hand", "new-name.dds=r",
                "replaced.ini=another file, older",
            ],
            Tree(mod));
        Assert.Contains(_lines, line => line.Contains("edited.ini"));
        Assert.Contains(_lines, line => line.Contains("replaced.ini"));
    }

    [AvaloniaFact]
    public async Task AFailedUpdateDeletesNothing()
    {
        var mod = await InstallVersionAsync(1, ("dropped", "d"));
        _host.RegisterPostInstallStage(new FailsMidway());

        await UpdateAsync(mod, 2, ("added", "a"));

        Assert.NotNull(_library.AllMods.Single().InstallError);
        Assert.Contains("dropped=d", Tree(mod));
    }

    [AvaloniaFact]
    public async Task ACancelledUpdateDeletesNothing()
    {
        var mod = await InstallVersionAsync(1, ("dropped", "d"));
        _host.RegisterPostInstallStage(new Cancels(_library));

        await UpdateAsync(mod, 2, ("added", "a"));

        Assert.Equal(["dropped=d"], Tree(mod));
    }

    [AvaloniaFact]
    public async Task AModWhoseInstallDataHasNoResultLosesNothing()
    {
        var mod = await InstallVersionAsync(1, ("dropped", "d"));
        await _store.SaveAsync(Game, _library.AllMods.Single(), new InstallData());

        await UpdateAsync(mod, 2, ("added", "a"));

        Assert.Equal(["added=a", "dropped=d"], Tree(mod));
        Assert.Contains(_lines, line => line.Contains("may remain"));

        await UpdateAsync(mod, 3, ("other", "o"));

        Assert.Equal(["dropped=d", "other=o"], Tree(mod));
    }

    [AvaloniaFact]
    public async Task NoDeletionFollowsALinkOutOfTheModFolder()
    {
        var mod = await InstallVersionAsync(1, ("textures/a.dds", "a"), ("b.dds", "b"));
        var outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(outside);
        File.Move(Full(mod, "textures/a.dds"), Path.Combine(outside, "a.dds"));
        Directory.Delete(Full(mod, "textures"));
        Directory.CreateSymbolicLink(Full(mod, "textures"), outside);
        File.Move(Full(mod, "b.dds"), Path.Combine(outside, "b.dds"));
        File.CreateSymbolicLink(Full(mod, "b.dds"), Path.Combine(outside, "b.dds"));

        await UpdateAsync(mod, 2, ("c.dds", "c"));

        Assert.True(File.Exists(Path.Combine(outside, "a.dds")));
        Assert.True(File.Exists(Path.Combine(outside, "b.dds")));
        Assert.NotNull(new FileInfo(Full(mod, "b.dds")).LinkTarget);
        Assert.NotNull(new DirectoryInfo(Full(mod, "textures")).LinkTarget);
    }

    [AvaloniaFact]
    public async Task ACaptureFolderIsNeverUpdated()
    {
        var capture = Path.Combine(Mods, "Mod");
        Write(capture, "captured.sav", "c");
        _library.AllMods.Add(new Mod("Mod", capture, 1) { IsOverwrite = true });

        await InstallAsync(new InstallRequest(Package(1, ("a", "1"))) { Name = "Mod" }, named: false);

        Assert.Equal(["captured.sav=c"], Tree(capture));
        Assert.Equal(2, _library.AllMods.Count);
    }

    [AvaloniaFact]
    public async Task CancellingTheQuestionChangesNothing()
    {
        var mod = await InstallVersionAsync(1, ("a", "1"));
        _library.AllMods.Single().Version = "1.5";
        Answer(SameNameAnswer.Cancel);

        await ArriveAsync(2, ("b", "2"));

        Assert.Equal([new SameNameQuestion("Mod", "1.5", "Mod.zip")], _asked);
        Assert.Same(mod, Assert.Single(_library.AllMods).ModRootPath);
        Assert.Equal(["a=1"], Tree(mod));
    }

    [AvaloniaFact]
    public async Task AnsweringUpdateUpdates()
    {
        var mod = await InstallVersionAsync(1, ("a", "1"));
        Answer(SameNameAnswer.Update);

        await ArriveAsync(2, ("b", "2"));

        Assert.Single(_library.AllMods);
        Assert.Equal(["b=2"], Tree(mod));
    }

    [AvaloniaFact]
    public async Task AnsweringInstallBesideMakesASecondMod()
    {
        var mod = await InstallVersionAsync(1, ("a", "1"));
        Answer(SameNameAnswer.Beside);

        await ArriveAsync(2, ("b", "2"));

        Assert.Equal(2, _library.AllMods.Count);
        Assert.Equal(["a=1"], Tree(mod));
    }

    [AvaloniaFact]
    public async Task AnInstallThatNamesItsFolderDoesNotAsk()
    {
        var mod = await InstallVersionAsync(1, ("a", "1"));
        Answer(SameNameAnswer.Cancel);

        await UpdateAsync(mod, 2, ("b", "2"));

        Assert.Empty(_asked);
        Assert.Equal(["b=2"], Tree(mod));
    }

    [AvaloniaFact]
    public async Task InstallsOfTheSameNameAskOneAtATimeAfterTheFirstIsIn()
    {
        var answers = new List<TaskCompletionSource<SameNameAnswer>>();
        _installer.AskSameName = question =>
        {
            answers.Add(new TaskCompletionSource<SameNameAnswer>());
            return answers[^1].Task;
        };

        await _games.SaveGameAsync(new Game { DisplayName = "Game" });

        var first = Install(1, "a");
        var second = Install(2, "b");
        var third = Install(3, "c");
        await UntilAsync(() => answers.Count == 1);
        await first;
        Assert.Single(answers);
        answers[0].SetResult(SameNameAnswer.Join);
        await second;
        await UntilAsync(() => answers.Count == 2);
        answers[1].SetResult(SameNameAnswer.Update);
        await third;

        Assert.Equal(["c=3"], Tree(Assert.Single(_library.AllMods).ModRootPath));

        // Straight to the installer, so that the three reach the question in this order.
        Task Install(int version, string name) =>
            _installer.InstallAsync(new InstallRequest(Package(version, (name, version.ToString()))) { Name = "Mod" });
    }

    [AvaloniaFact]
    public async Task PartsOfOnePackageWithTheSameNameAreNotAskedAbout()
    {
        _host.RegisterModInstaller(new TwoOfTheSameName());
        Answer(SameNameAnswer.Cancel);

        await ArriveAsync(1, ("one/a", "1"), ("two/b", "2"));

        Assert.Empty(_asked);
        Assert.Equal(2, _library.AllMods.Count);
    }

    [AvaloniaFact]
    public async Task AJoinedModKeepsWhatItWasAndIsRepeatedFromItsInstallData()
    {
        var mod = await InstallVersionAsync(1, ("Data/a.esp", "a"), ("Data/shared.esp", "first"));
        var row = _library.AllMods.Single();
        row.Version = "1.5";
        Answer(SameNameAnswer.Join);

        await ArriveAsync(2, ("data/SHARED.esp", "second"), ("data/Extra/b.esp", "b"));

        Assert.Equal(["Data/", "Data/Extra/", "Data/Extra/b.esp=b", "Data/a.esp=a", "Data/shared.esp=second"],
                     Tree(mod));
        Assert.Same(row, Assert.Single(_library.AllMods));
        Assert.Equal(("Mod", "1.5"), (row.Name, row.Version));
        var packages = await _store.LoadAsync(Game, mod);
        Assert.Equal(2, packages.Count);

        var again = await _management.RepeatAsync(
            [(PackagePath(1), packages[0].Result!), (PackagePath(2), packages[1].Result!)],
            "Again", Mods);

        Assert.Equal(Tree(mod), Tree(again));
    }

    [AvaloniaFact]
    public async Task UpdatingAJoinedModNamesWhatLeavesAndAsksEvenWithTheFolderNamed()
    {
        var mod = await InstallVersionAsync(1, ("a", "1"));
        Answer(SameNameAnswer.Join);
        await ArriveAsync(2, ("patch", "p"));
        var questions = new List<JoinedUpdateQuestion>();
        var yes = false;
        _installer.ConfirmJoinedUpdate = question =>
        {
            questions.Add(question);
            return Task.FromResult(yes);
        };

        await UpdateAsync(mod, 3, ("b", "3"));

        var asked = Assert.Single(questions);
        Assert.Equal("Mod", asked.ModName);
        Assert.Equal(["Mod.zip"], asked.Joined);
        Assert.Equal(["a=1", "patch=p"], Tree(mod));

        yes = true;
        await UpdateAsync(mod, 3, ("b", "3"));

        Assert.Equal(["b=3"], Tree(mod));
        Assert.Single(await _store.LoadAsync(Game, mod));
    }

    [AvaloniaFact]
    public async Task JoiningAModThatHasNoInstallDataDoesNotLetAnUpdateDeleteWhatItHad()
    {
        var mod = await InstallVersionAsync(1, ("old", "o"));
        await _profiles.UninstallModAsync(Game, mod);
        Answer(SameNameAnswer.Join);

        await ArriveAsync(2, ("joined", "j"));
        await UpdateAsync(mod, 3, ("new", "n"));

        Assert.Equal(["joined=j", "new=n", "old=o"], Tree(mod));
    }

    [AvaloniaFact]
    public async Task TheLogNamesEachEditedFileTheUpdateOverwrites()
    {
        var mod = await InstallVersionAsync(1, ("data/edited.ini", "packed"), ("plain.ini", "packed"));
        Write(mod, "data/edited.ini", "edited by hand");

        await UpdateAsync(mod, 2, ("data/edited.ini", "new"), ("plain.ini", "new"));

        Assert.Equal(["data/", "data/edited.ini=new", "plain.ini=new"], Tree(mod));
        Assert.Contains(_lines, line => line.Contains(
            @"replaced 'data\edited.ini', which had been changed since it was installed."));
        Assert.DoesNotContain(_lines, line => line.Contains("plain.ini"));
    }

    [AvaloniaFact]
    public async Task AFileThatOnlyChangedCaseKeepsOneSpellingEvenWhenEdited()
    {
        var mod = await InstallVersionAsync(1, ("Meshes/Case.nif", "packed"), ("Meshes/gone.nif", "g"));
        Write(mod, "Meshes/Case.nif", "edited by hand");
        Write(mod, "Meshes/mine.txt", "mine");

        await UpdateAsync(mod, 2, ("meshes/case.nif", "new"));

        Assert.Equal(["meshes/", "meshes/case.nif=new", "meshes/mine.txt=mine"], Tree(mod));
        Assert.Contains(_lines, line => line.Contains("which had been changed since it was installed."));
    }

    [AvaloniaFact]
    public async Task AFileThatBecameAFolderAndAFolderThatBecameAFileAreReplaced()
    {
        var mod = await InstallVersionAsync(1, ("one", "a file"), ("two/deep/inside", "a folder"));

        await UpdateAsync(mod, 2, ("first", "f"), ("one/inside", "now a folder"), ("two", "now a file"));

        Assert.Null(_library.AllMods.Single().InstallError);
        Assert.Equal(["first=f", "one/", "one/inside=now a folder", "two=now a file"], Tree(mod));
    }

    [AvaloniaTheory]
    [InlineData("one", "one")]
    [InlineData("two/mine", "two\\mine")]
    [InlineData("two/deep/inside", "two\\deep\\inside")]
    public async Task WhatStandsInTheWayAndIsTheUsersStopsTheUpdateBeforeItTouchesTheMod(string users, string named)
    {
        var mod = await InstallVersionAsync(1, ("one", "a file"), ("two/deep/inside", "a folder"), ("kept", "k"));
        Write(mod, users, "edited or added by hand");
        var before = Tree(mod);

        await UpdateAsync(mod, 2, ("first", "f"), ("one/inside", "now a folder"), ("two", "now a file"));

        Assert.Null(_library.AllMods.Single().InstallError);
        Assert.Contains($"'{named}'", _installer.StatusMessage);
        Assert.Contains(_lines, line => line.Contains($"'{named}'"));
        Assert.Equal(before, Tree(mod));
    }

    [AvaloniaTheory]
    [InlineData(SameNameAnswer.Update)]
    [InlineData(SameNameAnswer.Join)]
    public async Task AFailureBeforeTheFirstWriteLeavesTheModUsable(SameNameAnswer answer)
    {
        var mod = await InstallVersionAsync(1, ("a", "1"));
        Answer(answer);
        var unreadable = PackagePath(2);
        Directory.CreateDirectory(Path.GetDirectoryName(unreadable)!);
        File.WriteAllText(unreadable, "no archive");

        await ArriveAsync(2);

        var row = _library.AllMods.Single();
        Assert.Null(row.InstallError);
        Assert.False(row.IsInstalling);
        Assert.Contains("Mod", _installer.StatusMessage);
        Assert.Equal(["a=1"], Tree(mod));

        _host.RegisterPostInstallStage(new Throws());
        await ArriveAsync(3, ("b", "3"));

        Assert.Null(row.InstallError);
        Assert.Equal(["a=1"], Tree(mod));
    }

    [AvaloniaFact]
    public async Task AFailureAfterTheFirstWriteKeepsTheError()
    {
        var mod = await InstallVersionAsync(1, ("a", "1"));
        _host.RegisterPostInstallStage(new FailsMidway());

        await UpdateAsync(mod, 2, ("added", "2"));

        Assert.NotNull(_library.AllMods.Single().InstallError);
    }

    [AvaloniaFact]
    public async Task TheLogNamesAFileTheUpdateOverwritesThatNoInstallPutThere()
    {
        var mod = await InstallVersionAsync(1, ("a", "1"));
        Write(mod, "mine.ini", "by hand");
        Write(mod, "Other.ini", "by hand");

        await UpdateAsync(mod, 2, ("a", "2"), ("mine.ini", "packed"), ("other.ini", "packed"), ("new", "n"));

        Assert.Equal(
            [
                "Updating 'Mod': replaced 'mine.ini', which no install had put there.",
                "Updating 'Mod': replaced 'other.ini', which no install had put there.",
            ],
            _lines.Where(line => line.Contains("replaced")).Order(StringComparer.Ordinal));
    }

    [AvaloniaFact]
    public async Task TheLogNamesWhatAJoinOverwrites()
    {
        var mod = await InstallVersionAsync(1, ("edited", "1"), ("plain", "1"));
        Write(mod, "edited", "edited by hand");
        Write(mod, "mine", "by hand");
        Answer(SameNameAnswer.Join);

        await ArriveAsync(2, ("edited", "2"), ("mine", "2"), ("plain", "2"));

        Assert.Equal(
            [
                "Joining 'Mod.zip' to 'Mod': replaced 'edited', which had been changed since it was installed.",
                "Joining 'Mod.zip' to 'Mod': replaced 'mine', which no install had put there.",
            ],
            _lines.Where(line => line.Contains("replaced")).Order(StringComparer.Ordinal));
    }

    [AvaloniaFact]
    public async Task AnInstallThatMatchesNoModDoesNotWaitForAnOpenQuestion()
    {
        var mod = await InstallVersionAsync(1, ("a", "1"));
        var answer = new TaskCompletionSource<SameNameAnswer>();
        _installer.AskSameName = _ => answer.Task;
        var asking = ArriveAsync(2, ("b", "2"));
        var named = UpdateAsync(mod, 3, ("c", "3"));

        await InstallAsync(new InstallRequest(Package(4, ("d", "4"))) { Name = "Other" });

        Assert.Equal(2, _library.AllMods.Count);
        Assert.False(named.IsCompleted);
        answer.SetResult(SameNameAnswer.Cancel);
        await asking;
        await named;
        Assert.Equal(["c=3"], Tree(mod));
    }

    private void Answer(SameNameAnswer answer) =>
        _installer.AskSameName = question =>
        {
            _asked.Add(question);
            return Task.FromResult(answer);
        };

    /// <summary>A package that only has the name of the mod arrives.</summary>
    private Task ArriveAsync(int version, params (string Path, string Content)[] entries) =>
        InstallAsync(new InstallRequest(Package(version, entries)) { Name = "Mod" });

    private static async Task UntilAsync(Func<bool> done)
    {
        while (!done()) await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }

    private async Task<string> InstallVersionAsync(int version, params (string Path, string Content)[] entries)
    {
        await InstallAsync(new InstallRequest(Package(version, entries)) { Name = "Mod" });
        return _library.AllMods.Single().ModRootPath;
    }

    private Task UpdateAsync(string mod, int version, params (string Path, string Content)[] entries) =>
        InstallAsync(new InstallRequest(Package(version, entries)) { Name = "Mod", FolderToUpdate = mod });

    private async Task InstallAsync(InstallRequest request, bool named = true)
    {
        if ((await _games.ListGamesAsync()).Count == 0)
            await _games.SaveGameAsync(new Game { DisplayName = "Game" });
        if (named) await _installer.InstallAsync(request);
        else await _installer.InstallModAtMountPointAsync(request.Path, null);
    }

    private string PackagePath(int version) => Path.Combine(_root, "packages", version.ToString(), "Mod.zip");

    private string Package(int version, params (string Path, string Content)[] entries)
    {
        var path = PackagePath(version);
        if (File.Exists(path)) return path;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, content) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
            writer.Write(content);
        }
        return path;
    }

    private static string Full(string folder, string relative) =>
        Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));

    private static void Write(string folder, string relative, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full(folder, relative))!);
        File.WriteAllText(Full(folder, relative), content);
    }

    /// <summary>Every folder and every file with its content.</summary>
    private static string[] Tree(string folder) =>
        Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(folder, path).Replace(Path.DirectorySeparatorChar, '/') +
                            (Directory.Exists(path) ? "/" : "=" + File.ReadAllText(path)))
            .Order(StringComparer.Ordinal)
            .ToArray();

    private sealed class TwoOfTheSameName : IModInstaller
    {
        public string Name => "two";
        public bool CanInstall(string archivePath) => true;

        public Task<InstallResult> InstallAsync(string archivePath, IInstallContext ctx) =>
            Task.FromResult(InstallResult.Success(
            [
                new InstalledPart("Mod", new FileMapping([new FileMove("one", "")])),
                new InstalledPart("Mod", new FileMapping([new FileMove("two", "")])),
            ]));
    }

    /// <summary>Adds a copy to a name no filesystem takes, after those that work.</summary>
    private sealed class FailsMidway : IPostInstallStage
    {
        public Task<FileMapping> TransformAsync(string archivePath, FileMapping fileMapping, IInstallContext ctx) =>
            Task.FromResult(new FileMapping([new FileMove("added", "added"), new FileMove("added", new string('x', 300))]));
    }

    private sealed class Throws : IPostInstallStage
    {
        public Task<FileMapping> TransformAsync(string archivePath, FileMapping fileMapping, IInstallContext ctx) =>
            throw new InvalidDataException("the stage failed");
    }

    private sealed class Cancels(ModLibrary library) : IPostInstallStage
    {
        public Task<FileMapping> TransformAsync(string archivePath, FileMapping fileMapping, IInstallContext ctx)
        {
            library.AllMods.Single(m => m.IsInstalling).CancelInstall();
            return Task.FromResult(fileMapping);
        }
    }
}
