using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>The mount point a mod was installed to belongs to the game; a profile may choose another.</summary>
[Integration]
public sealed class GameMountPointTests : IDisposable
{
    private const string Root = "root";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-mountpoint-" + Path.GetRandomFileName());
    private CycleRig _rig = null!;
    private MainWindowViewModel _app = null!;
    private Action _whileCopying = () => { };
    private long _first;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch { }
    }

    private async Task StartAsync()
    {
        _rig = new CycleRig(_root);
        await _rig.CreateGameAsync();
        var management = new SlowCopy(
            new ModManagementService(new PhysicalFileService(), _rig.Log, new LibArchiveExtractor()),
            async () =>
            {
                await _app.ProfileManager.FinishSavesAsync();
                _whileCopying();
            });
        _app = await App.StartAsync(_rig, management: management);
        var database = new AppDatabase(new TempPathService(_rig.AppData));
        _app.Installer.InstallData = new InstallDataRecorder(new SqliteInstallDataStore(database), new PackageHasher(database));
        _app.GameConfig.UserMountPoints.Add(new MountPointDef { Id = Root, Name = "Game Root", Path = "" });
        _first = _app.ProfileManager.CurrentProfile!.Id;
    }

    private string Source(string name)
    {
        var folder = Path.Combine(_root, "sources", name);
        CycleRig.Write(Path.Combine(folder, name + ".dll"), name);
        return folder;
    }

    private async Task InstallAsync(string name, string? mountPoint)
    {
        await _app.Installer.InstallModAtMountPointAsync(Source(name), mountPoint);
        await _app.ProfileManager.FinishSavesAsync();
    }

    private Mod Mod(string name) => _app.Library.AllMods.Single(m => m.Name == name);

    private async Task<long> NewProfileAsync()
    {
        await _app.ProfileManager.NewProfileCommand.ExecuteAsync(null);
        await _app.ProfileManager.FinishSavesAsync();
        return _app.ProfileManager.CurrentProfile!.Id;
    }

    private async Task SwitchAsync(long profile)
    {
        Assert.True(await _app.ProfileManager.SwitchToAsync(profile));
        await _app.ProfileManager.FinishSavesAsync();
    }

    private async Task ChangeAsync(Action change)
    {
        change();
        await _app.ProfileManager.FinishSavesAsync();
    }

    [AvaloniaFact]
    public async Task AModInstalledToTheRootGoesToTheRootInEveryProfile()
    {
        await StartAsync();
        await InstallAsync("loader", Root);
        await NewProfileAsync();

        Assert.Equal(Root, Mod("loader").MountPointId);
        Assert.False(Mod("loader").IsEnabled);
        await ChangeAsync(() => Mod("loader").IsEnabled = true);
        Assert.True((await _app.Vfs.MountAsync()).IsSuccess);

        Assert.True(File.Exists(Path.Combine(_rig.GamePath, "loader.dll")));
        Assert.False(File.Exists(Path.Combine(_rig.Data, "loader.dll")));
        Assert.True((await _app.Vfs.UnmountAsync()).IsSuccess);
    }

    [AvaloniaFact]
    public async Task ChoosingTheDefaultInOneProfileStaysThereAndChangesNoOther()
    {
        await StartAsync();
        await InstallAsync("loader", Root);
        long second = await NewProfileAsync();

        await ChangeAsync(() => Mod("loader").MountPointId = CycleRig.MountPointId);
        await SwitchAsync(_first);
        Assert.Equal(Root, Mod("loader").MountPointId);
        await SwitchAsync(second);

        Assert.False(Mod("loader").IsEnabled);
        Assert.NotEqual(Root, Mod("loader").MountPointId);
        await NewProfileAsync();
        Assert.Equal(Root, Mod("loader").MountPointId);
    }

    [AvaloniaFact]
    public async Task UpdatingAModDoesNotChangeTheMountPointTheGameRemembers()
    {
        await StartAsync();
        await InstallAsync("loader", Root);
        await NewProfileAsync();
        await ChangeAsync(() => Mod("loader").MountPointId = CycleRig.MountPointId);

        await InstallAsync("loader", null);
        await NewProfileAsync();

        Assert.Equal(Root, Mod("loader").MountPointId);
    }

    [AvaloniaFact]
    public async Task AMountPointTheGameNoLongerHasShowsAsTheDefault()
    {
        await StartAsync();
        await InstallAsync("loader", Root);
        _app.GameConfig.UserMountPoints.Remove(_app.GameConfig.UserMountPoints.Single(mp => mp.Id == Root));

        await NewProfileAsync();

        Assert.Null(Mod("loader").MountPointId);
    }

    [AvaloniaFact]
    public async Task AModEnabledAtTheDefaultBeforeTheUpgradeStaysThereOnceUnticked()
    {
        await StartAsync();
        await InstallAsync("loader", Root);
        long second = await NewProfileAsync();
        await ChangeAsync(() => Mod("loader").IsEnabled = true);
        await SwitchAsync(_first);
        Run($"UPDATE profile_entries SET is_enabled = 1, mount_point_id = NULL WHERE profile_id = {second}");

        await SwitchAsync(second);
        Assert.True(Mod("loader").IsEnabled);
        Assert.Equal(CycleRig.MountPointId, Mod("loader").MountPointId);
        await ChangeAsync(() => Mod("loader").IsEnabled = false);
        await SwitchAsync(_first);
        await SwitchAsync(second);

        Assert.Equal(CycleRig.MountPointId, Mod("loader").MountPointId);
    }

    [AvaloniaFact]
    public async Task AFirstInstallWritesItsMountPointOverARowLeftFromBefore()
    {
        await StartAsync();
        var folder = Path.Combine(_rig.Mods, "loader");
        _whileCopying = () => Run($"INSERT INTO game_mods (game_id, mod_root_path, mount_point_id) " +
                                  $"VALUES ({CycleRig.GameId}, '{folder}', '{CycleRig.MountPointId}')");

        await InstallAsync("loader", Root);
        Assert.Equal(folder, Mod("loader").ModRootPath);
        await NewProfileAsync();

        Assert.Equal(Root, Mod("loader").MountPointId);
    }

    [Fact]
    public async Task TheUpgradeTakesTheMountPointFromTheOldestProfileThatNamesOne()
    {
        var overwrite = Path.Combine(_root, "mods", "capture");
        APreviousDatabase($"""
            INSERT INTO games (id) VALUES (1);
            INSERT INTO profiles (id, game_id, name) VALUES (1, 1, 'One'), (2, 1, 'Two'), (3, 1, 'Three');
            INSERT INTO game_mods (id, game_id, mod_root_path)
                VALUES (1, 1, 'shown'), (2, 1, 'deployed'), (3, 1, '{overwrite}');
            INSERT INTO profile_entries (profile_id, position, game_mod_id, is_enabled, mount_point_id)
                VALUES (1, 0, 1, 0, NULL), (2, 0, 1, 1, 'root'), (3, 0, 1, 0, 'bin'),
                       (1, 1, 2, 1, NULL), (2, 1, 2, 1, 'root'),
                       (1, 2, 3, 1, 'root');
            INSERT INTO overwrite_folders (game_id, folder_path, mount_point_id)
                VALUES (1, '{overwrite}', 'root');
            """);
        var rig = new CycleRig(_root);

        var one = (await rig.Profiles.LoadProfileAsync(1))!;
        var three = (await rig.Profiles.LoadProfileAsync(3))!;

        Assert.Equal(["root", null, "root"], one.Mods.Select(m => m.MountPointId));
        Assert.Equal(["root", "root", null], one.Mods.Select(m => m.GameMountPointId));
        Assert.Equal(["bin", "root"], three.Mods.Select(m => m.MountPointId));
    }

    private void Run(string sql)
    {
        using var connection = new SqliteConnection(
            $"Data Source={Path.Combine(_root, "app", "cmm.db")};Foreign Keys=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private void APreviousDatabase(string seed)
    {
        Directory.CreateDirectory(Path.Combine(_root, "app"));
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(_root, "app", "cmm.db")};Foreign Keys=False"))
        {
            var before = AppDatabase.LoadMigrations()
                .Where(s => string.CompareOrdinal(s.Name, "029") < 0)
                .ToList();
            var result = new Lilmihe.MigrationHelper(before, connection).Migrate().GetAwaiter().GetResult();
            Assert.True(result.Success, result.Message);
        }
        Run(seed);
    }

    /// <summary>A copy that outlasts the save asked for when the install began, as a real one does.</summary>
    private sealed class SlowCopy(IModManagementService inner, Func<Task> meanwhile) : IModManagementService
    {
        public async Task<string> InstallModFromMappingAsync(
            string archivePath, string modName, string targetBaseDir, FileMapping fileMapping,
            string? overrideTargetPath = null, IProgress<double>? progress = null, CancellationToken ct = default,
            ICollection<FileMove>? copied = null, bool keepSpelling = false)
        {
            await meanwhile();
            return await inner.InstallModFromMappingAsync(
                archivePath, modName, targetBaseDir, fileMapping, overrideTargetPath, progress, ct, copied, keepSpelling);
        }
    }
}
