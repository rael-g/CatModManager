using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using CatModManager.VirtualFileSystem;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>Who owns a capture folder, from a database that did not record it and from then on.</summary>
[Integration]
public sealed class OwnerUpgradeTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Upgrade_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public async Task AFolderGoesToItsOnlyListerAndOtherwiseToTheFirstWhoNeedsIt()
    {
        var mods = Path.Combine(_root, "mods");
        var one = AFolder(mods, "One");
        var shared = AFolder(mods, "Shared");
        var unlisted = AFolder(mods, "Three");
        APreviousDatabase($"""
            INSERT INTO games (id) VALUES (1);
            INSERT INTO profiles (id, game_id, name) VALUES (1, 1, 'One'), (2, 1, 'Two'), (3, 1, 'Three');
            INSERT INTO game_mods (id, game_id, mod_root_path) VALUES (1, 1, '{one}'), (2, 1, '{shared}');
            INSERT INTO profile_entries (profile_id, position, game_mod_id)
                VALUES (1, 0, 1), (2, 0, 2), (3, 0, 2);
            INSERT INTO overwrite_folders (game_id, folder_path, mount_point_id)
                VALUES (1, '{one}', 'data'), (1, '{shared}', 'data'), (1, '{unlisted}', 'data');
            INSERT INTO mounts (mount_point, started_at, game_id, profile_name)
                VALUES ('/game', '2026-01-01T00:00:00Z', 1, 'One');
            """);

        var rig = new CycleRig(_root);

        Assert.Equal([(one, 1L)], await rig.Overwrites.OwnersAsync());
        rig.Vfs.AdoptExistingMounts();
        var standing = Assert.Single(rig.Vfs.MountedOwners)!.Value;
        Assert.Equal(0, standing.ProfileId);
        Assert.True(standing.Matches(new MountOwner(1, "One", 1)));
        Assert.False(standing.Matches(new MountOwner(1, "Two", 2)));

        Assert.Equal(shared, await FolderOfAsync(rig, "Two", 2));
        Assert.NotEqual(shared, await FolderOfAsync(rig, "Three", 3));
        Assert.Equal(unlisted, await FolderOfAsync(rig, "Three", 3));
        Assert.Equal(
            [(one, 1L), (shared, 2L), (unlisted, 3L)],
            (await rig.Overwrites.OwnersAsync()).OrderBy(o => o.ProfileId));
    }

    [Fact]
    public async Task AFolderThatHasAnOwnerKeepsIt()
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();

        await rig.Overwrites.RegisterAsync(CycleRig.GameId, rig.Capture, CycleRig.MountPointId, 1);
        await rig.Overwrites.RegisterAsync(CycleRig.GameId, rig.Capture, CycleRig.MountPointId, 2);
        await rig.Overwrites.RegisterAsync(CycleRig.GameId, rig.Capture, CycleRig.MountPointId);

        Assert.Equal([(rig.Capture, 1L)], await rig.Overwrites.OwnersAsync());
    }

    [AvaloniaFact]
    public async Task ACopyIsRecordedAsTheOwnerOfItsFolderAndDeletingItForgetsThat()
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        var mod = Path.Combine(rig.Mods, CycleRig.FolderModName);
        CycleRig.Write(Path.Combine(mod, "overhaul.esp"), "overhaul");
        var profile = Assert.Single(await rig.Profiles.ListProfilesAsync(CycleRig.GameId));
        await rig.Profiles.SaveProfileAsync(new Profile
        {
            Id = profile.Id,
            Name = profile.Name,
            GameId = CycleRig.GameId,
            Mods = [new Mod(CycleRig.FolderModName, mod, 0) { IsEnabled = true }],
        });
        await rig.Decisions.RememberAsync(CycleRig.GameId, "added.log", FileDisposition.Capture);
        var app = await App.StartAsync(rig);
        Assert.True((await app.Vfs.MountAsync()).IsSuccess);
        CycleRig.Write(Path.Combine(rig.Data, "added.log"), "added");
        Assert.True((await app.Vfs.UnmountAsync()).IsSuccess);
        Assert.Equal([(rig.Capture, profile.Id)], await rig.Overwrites.OwnersAsync());

        await app.ProfileManager.DuplicateProfile();

        var copy = app.ProfileManager.CurrentProfile!.Id;
        var owned = Assert.Single(await rig.Overwrites.OwnersAsync(), o => o.ProfileId == copy);
        Assert.NotEqual(rig.Capture, owned.Path);

        await app.ProfileManager.DeleteProfile();

        Assert.False(Directory.Exists(owned.Path));
        Assert.Equal([(rig.Capture, profile.Id)], await rig.Overwrites.OwnersAsync());
    }

    private static Task<string> FolderOfAsync(CycleRig rig, string name, long id) =>
        rig.Vfs.CaptureFolderForAsync(rig.Mods, new MountOwner(1, name, id), CycleRig.MountPointId);

    private static string AFolder(string mods, string profile)
    {
        var path = Path.Combine(mods, $"[overwrite] {profile} \u2014 data");
        CycleRig.Write(Path.Combine(path, "old.log"), "old");
        return path;
    }

    private void APreviousDatabase(string seed)
    {
        var app = Path.Combine(_root, "app");
        Directory.CreateDirectory(app);
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(app, "cmm.db")};Foreign Keys=False"))
        {
            var before = AppDatabase.LoadMigrations()
                .Where(s => string.CompareOrdinal(s.Name, "024") < 0)
                .ToList();
            var result = new Lilmihe.MigrationHelper(before, connection).Migrate().GetAwaiter().GetResult();
            Assert.True(result.Success, result.Message);

            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = seed;
            command.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
    }
}
