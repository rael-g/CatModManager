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
        var supports = new GameSupportService(new TempPathService(_root), _log);
        var config = new GameConfigViewModel(supports, new GameDiscoveryService(supports, []), _log)
        {
            ModsFolderPath = Mods,
        };

        _installer = new ModInstallationCoordinator(new ModManagementService(files, _log, extractor),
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
        var mod = await InstallVersionAsync(1, ("dropped", "d"), ("name", "a file"));

        await UpdateAsync(mod, 2, ("added", "a"), ("name/inside", "a folder"));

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

    private string Package(int version, params (string Path, string Content)[] entries)
    {
        var folder = Path.Combine(_root, "packages", version.ToString());
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "Mod.zip");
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

    private sealed class Cancels(ModLibrary library) : IPostInstallStage
    {
        public Task<FileMapping> TransformAsync(string archivePath, FileMapping fileMapping, IInstallContext ctx)
        {
            library.AllMods.Single(m => m.IsInstalling).CancelInstall();
            return Task.FromResult(fileMapping);
        }
    }
}
