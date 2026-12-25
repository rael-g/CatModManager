using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.PluginSdk;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Tests.Cycle;

/// <summary>
/// A fake game, a mod library and the application's own services over them, all under one folder, so
/// that another process given the same folder sees the same session.
/// </summary>
internal sealed class CycleRig
{
    public const long GameId = 1;
    public const string Profile = "Default";
    public const string MountPointId = "data";

    public const string Disputed = "textures/water.dds";
    public const string FolderModName = "Water Overhaul";
    public const string ArchiveModName = "Better Water";

    public string GamePath { get; }
    public string Data { get; }
    public string Mods { get; }
    public string Capture { get; }
    public string AppData => Path.Combine(_root, "app");

    public LogService Log { get; }
    public SqliteFileDecisionMemory Decisions { get; }
    public SqliteProfileService Profiles { get; }
    public SqlitePluginDataStore PluginData { get; }
    public SqliteGameService Games => new(_database);
    public SqliteOverwriteRegistry Overwrites => new(_database);
    public VfsOrchestrationService Vfs { get; }

    private readonly string _root;
    private readonly AppDatabase _database;

    public CycleRig(string root, Func<IHardlinkStateStore, IFileSystemDriver>? driver = null,
                    IReadOnlyList<IVfsLifecycleHook>? hooks = null, FileMover? mover = null)
    {
        _root = root;
        GamePath = Path.Combine(root, "game");
        Data = Path.Combine(GamePath, "Data");
        Mods = Path.Combine(root, "mods");
        Capture = OverwriteFolder.PathFor(Mods, Profile, MountPointId);

        _database = new AppDatabase(new Support.TempPathService(Path.Combine(root, "app")));
        Log = new LogService(Path.Combine(root, "cmm.log"));
        Decisions = new SqliteFileDecisionMemory(_database);
        PluginData = new SqlitePluginDataStore(_database, Log);
        Profiles = new SqliteProfileService(_database, PluginData);
        var store = new SqliteHardlinkStateStore(_database);
        Vfs = new VfsOrchestrationService(
            new SimpleConflictResolver(Log),
            store,
            Log,
            hooks,
            driverFactory: driver == null ? null : (_, _) => driver(store),
            dispositions: new DispositionApplier(Decisions, Log, mover),
            overwrites: new SqliteOverwriteRegistry(_database),
            profiles: Profiles);
    }

    public async Task CreateGameAsync()
    {
        var id = await new SqliteGameService(_database).SaveGameAsync(
            new Game { DisplayName = "Cycle Game", BaseDataPath = GamePath, ModsFolderPath = Mods });
        if (id != GameId) throw new InvalidOperationException($"The only game saved got the id {id}.");
        await Profiles.SaveProfileAsync(new Profile { Name = Profile, GameId = GameId });

        Write(Path.Combine(GamePath, "Game.exe"), "the game");
        Write(Path.Combine(Data, Disputed), "original water");
        Write(Path.Combine(Data, "vanilla.esm"), "original content");
        Write(Path.Combine(Data, "game.ini"), "original settings");
    }

    public Task<long> CreateOtherGameAsync() => new SqliteGameService(_database).SaveGameAsync(
        new Game { DisplayName = "Other Game", BaseDataPath = Path.Combine(_root, "other game") });

    /// <summary>Installs as dropping a folder or an archive on the window does, with no layout asked.</summary>
    public async Task InstallModsAsync()
    {
        var folder = Path.Combine(_root, "sources", FolderModName);
        Write(Path.Combine(folder, Disputed), "water from the folder");
        Write(Path.Combine(folder, "overhaul.esp"), "overhaul");

        var packed = Path.Combine(_root, "sources", "packed");
        Write(Path.Combine(packed, Disputed), "water from the archive");
        Write(Path.Combine(packed, "better/better.esp"), "better");
        var archive = Path.Combine(_root, "sources", ArchiveModName + ".zip");
        ZipFile.CreateFromDirectory(packed, archive);

        var files = new PhysicalFileService();
        var extractor = new LibArchiveExtractor();
        var supports = new GameSupportService(new Support.TempPathService(Path.Combine(_root, "app")), Log);
        var config = new GameConfigViewModel(supports, new GameDiscoveryService(supports, []), Log)
        {
            ModsFolderPath = Mods,
        };
        var library = new ModLibrary();
        var installer = new ModInstallationCoordinator(
            new ModManagementService(files, Log, extractor), new LocalModScanner(files),
            extractor, files, Log, new AppSessionState(), uiExtensionHost: null,
            () => config, () => library, (_, _) => { });

        await installer.InstallModAtMountPointAsync(folder, null);
        await installer.InstallModAtMountPointAsync(archive, null);

        var installed = library.AllMods.Select(m => (m.Name, m.ModRootPath, m.InstallError)).Order().ToList();
        var expected = new[] { ArchiveModName, FolderModName }
            .Select(name => (name, Path.Combine(Mods, name), (string?)null));
        if (!installed.SequenceEqual(expected))
            throw new InvalidOperationException($"Installed: {string.Join("; ", installed)}. {installer.StatusMessage}");
    }

    public async Task MountAsync(string winner)
    {
        var mods = new[] { FolderModName, ArchiveModName }
            .OrderBy(name => name == winner)
            .Select((name, priority) => new Mod(name, Path.Combine(Mods, name), priority) { IsEnabled = true })
            .ToList();

        var result = await Vfs.MountAsync(new MountOptions
        {
            GameFolderPath = GamePath,
            ActiveMods = mods,
            MountPoints = [new MountPointDef { Id = MountPointId, Name = "Data", Path = "Data" }],
            WorkingFolders = [Mods],
            GameId = GameId,
            OverwriteFolderPath = Mods,
            ProfileName = Profile,
        });

        if (!result.IsSuccess) throw new InvalidOperationException(result.ErrorMessage);
    }

    /// <summary>Every file and folder of the game, with what each file holds and when it was written.</summary>
    public SortedDictionary<string, string> Snapshot()
    {
        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFileSystemEntries(GamePath, "*", SearchOption.AllDirectories))
            found[Path.GetRelativePath(GamePath, path).Replace('\\', '/')] = File.Exists(path)
                ? $"{File.ReadAllText(path)} @ {File.GetLastWriteTimeUtc(path):O}"
                : "folder";
        return found;
    }

    /// <summary>Leaves the standing mounts as a version that did not record their files would have.</summary>
    public void ForgetWhatWasThere() => RewriteMounts("existing_files = NULL");

    /// <summary>Leaves the standing mounts as a version that did not record a capture folder would have.</summary>
    public void ForgetWhereCapturesGo() => RewriteMounts("capture_root = ''");

    /// <summary>Leaves the standing mounts as a version that did not record an owner would have.</summary>
    public void ForgetWhoseItIs() => RewriteMounts("game_id = 0, profile_name = ''");

    private void RewriteMounts(string assignment)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE mounts SET " + assignment;
        if (command.ExecuteNonQuery() == 0) throw new InvalidOperationException("Nothing is mounted.");
    }

    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
