using System;
using System.IO;
using System.Linq;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using CatModManager.VirtualFileSystem;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>What a mount point held before the mount: what is listed, kept and lost.</summary>
[Integration]
public sealed class ExistingFilesRecordTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "CMM_Existing_" + Guid.NewGuid().ToString("N"));

    public ExistingFilesRecordTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string Game => Path.Combine(_dir, "game");

    private SqliteHardlinkStateStore Store() => new(new AppDatabase(new TempPathService(_dir)));

    private void AFile(string relative)
    {
        var path = Path.Combine(Game, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
    }

    [Fact]
    public void WhatCmmDeployedAndItsOwnFoldersAreNotTheGames()
    {
        AFile("Game.exe");
        AFile("deployed.esp");
        AFile(Path.Combine("cmm", "mods", "a.esp"));

        var names = MountScan.Names(
            Game, [Path.Combine(Game, "deployed.esp")], [Path.Combine(Game, "cmm")]);

        Assert.Equal(["Game.exe"], names);
    }

    [Fact]
    public void AMountPointThatIsNotThereYetHoldsNothing() => Assert.Empty(MountScan.Names(Game, []));

    [Fact]
    public void TheNamesLastAsLongAsTheMount()
    {
        var store = Store();
        string[] names = ["a;b,c.esp", "quote\".ini", "line\nbreak", "ação.txt"];

        store.BeginMount(Game, DateTime.UtcNow);
        Assert.Null(store.ExistingFiles(Game));

        store.RecordExistingFiles(Game, names);
        Assert.Equal(names, Store().ExistingFiles(Game));

        store.BeginMount(Game, DateTime.UtcNow);
        Assert.Null(store.ExistingFiles(Game));

        store.RecordExistingFiles(Game, names);
        store.Clear(Game);
        Assert.Null(store.ExistingFiles(Game));
    }

    [Fact]
    public void AnExistingDatabaseKeepsItsMounts()
    {
        var database = Path.Combine(_dir, "cmm.db");
        using (var connection = new SqliteConnection($"Data Source={database};Foreign Keys=False"))
        {
            var before = AppDatabase.LoadMigrations()
                .Where(s => string.CompareOrdinal(s.Name, "023") < 0)
                .ToList();
            var result = new Lilmihe.MigrationHelper(before, connection).Migrate().GetAwaiter().GetResult();
            Assert.True(result.Success, result.Message);

        }

        using (var connection = new SqliteConnection($"Data Source={database}"))
        {
            connection.Open();
            using var seed = connection.CreateCommand();
            seed.CommandText =
                "INSERT INTO mounts (mount_point, started_at, game_id, profile_name) VALUES ('/game', '2026-01-01T00:00:00Z', 1, 'Default')";
            seed.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        var store = Store();

        Assert.Equal(["/game"], store.StartedMounts());
        Assert.Equal("Default", store.OwnerOf("/game")?.ProfileName);
        Assert.Null(store.ExistingFiles("/game"));
    }

    [Fact]
    public void RecordingFiftyThousandNamesCostsUnderASecondOfProcessorTime()
    {
        const int files = 50_000;
        const int filesPerFolder = 500;
        for (var i = 0; i < files; i++)
            AFile(Path.Combine($"folder{i / filesPerFolder}", $"texture{i}.dds"));
        var store = Store();
        store.BeginMount(Game, DateTime.UtcNow);

        var before = ThreadCpuTime.Now;
        store.RecordExistingFiles(Game, MountScan.Names(Game, []));
        var used = ThreadCpuTime.Now - before;

        TestContext.Current.TestOutputHelper?.WriteLine($"50.000 names: {used.TotalMilliseconds:F0} ms of processor time");
        Assert.Equal(files, store.ExistingFiles(Game)!.Count);
        Assert.True(used < TimeSpan.FromSeconds(1), $"Used {used.TotalMilliseconds:F0} ms of processor time.");
    }
}
