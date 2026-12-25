using System;
using System.IO;
using System.Linq;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using CatModManager.VirtualFileSystem;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// A mount left standing on Windows recorded creation times, which would all read as edits when
/// compared with change times.
/// </summary>
[Integration]
public sealed class WindowsChangeTimeMigrationTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "CMM_ChangeTime_" + Guid.NewGuid().ToString("N"));

    public WindowsChangeTimeMigrationTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void ACreationTimeRecordedOnWindowsIsForgottenAndAChangeTimeElsewhereKept()
    {
        var database = Path.Combine(_dir, "cmm.db");
        using (var connection = new SqliteConnection($"Data Source={database};Foreign Keys=False"))
        {
            var before = AppDatabase.LoadMigrations()
                .Where(s => string.CompareOrdinal(s.Name, "034") < 0)
                .ToList();
            var result = new Lilmihe.MigrationHelper(before, connection).Migrate().GetAwaiter().GetResult();
            Assert.True(result.Success, result.Message);
        }

        using (var connection = new SqliteConnection($"Data Source={database}"))
        {
            connection.Open();
            using var seed = connection.CreateCommand();
            seed.CommandText = """
                INSERT INTO hardlink_entries (mount_point, rel_path, dest_path, identity, changed_at)
                VALUES ('/game', 'win', '/game/win', 'win:1:2', '2026-01-01T00:00:00Z'),
                       ('/game', 'unix', '/game/unix', 'unix:1:2:3', '2026-01-01T00:00:00Z')
                """;
            seed.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        var entries = new SqliteHardlinkStateStore(new AppDatabase(new TempPathService(_dir))).Load("/game");

        Assert.Null(entries.Single(e => e.RelPath == "win").ChangedAt);
        Assert.NotNull(entries.Single(e => e.RelPath == "unix").ChangedAt);
    }
}
