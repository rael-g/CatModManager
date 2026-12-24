using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CmmPlugin.NexusMods;
using Microsoft.Data.Sqlite;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Plugins.NexusMods;

[Integration]
public class NexusOldDownloadsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CMM_OldList_" + Guid.NewGuid().ToString("N"));
    private readonly string _database;
    private readonly IDownloads _downloads = Substitute.For<IDownloads>();
    private readonly MemoryPluginSettings _settings = new();
    private readonly List<AdoptedDownload> _adopted = [];

    public NexusOldDownloadsTests()
    {
        Directory.CreateDirectory(_dir);
        _database = Path.Combine(_dir, "nexus.db");
        _downloads.Adopt(Arg.Do<IReadOnlyList<AdoptedDownload>>(_adopted.AddRange)).Returns(Task.CompletedTask);

        Execute("""
            CREATE TABLE downloads (id INTEGER PRIMARY KEY AUTOINCREMENT, profile_name TEXT, mod_name TEXT,
                file_name TEXT, local_path TEXT, mod_id INTEGER, file_id INTEGER, game_domain TEXT,
                version TEXT, category TEXT, has_failed INTEGER);
            INSERT INTO downloads VALUES
                (1, 'a', 'Sword', 'sword.7z', '', 100, 200, 'skyrim', '', 'Weapons', 1),
                (2, 'b', 'Sword', 'sword.7z', '/dl/sword.7z', 100, 200, 'skyrim', '2.0', 'Weapons', 0),
                (3, 'c', 'Sword', 'sword.7z', '/dl/sword.7z', 100, 200, 'skyrim', '2.0', 'Weapons', 0),
                (4, 'a', 'Shield', 'mod_101_file_201', '', 101, 201, 'skyrim', '', 'Uncategorized', 0),
                (5, 'a', 'My Collection', 'abc_rev3.zip', '/dl/abc_rev3.zip', 0, 0, '', 'rev3', 'Collection', 0),
                (6, 'a', 'Collection: abc rev.3', 'abc_r3', '', 0, 0, 'skyrim', '', 'Uncategorized', 0);
            """);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, true);
    }

    private void Execute(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={_database};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private Task Adopt() => NexusOldDownloads.AdoptOnceAsync(_database, _downloads, _settings, new SilentLogger());

    [Fact]
    public async Task TheSameFileInSeveralProfilesIsHandedOverOnceWithWhatIsKnownOfIt()
    {
        await Adopt();

        Assert.Equal(
            [
                ("skyrim/mods/100/files/200", "Sword", "2.0", "Weapons", "/dl/sword.7z"),
                ("skyrim/mods/101/files/201", "Shield", null, "Uncategorized", null),
                ("archive/abc_rev3.zip", "My Collection", "rev3", "Collection", "/dl/abc_rev3.zip"),
            ],
            _adopted.Select(a => (a.Request.Reference, a.Request.Name, a.Request.Version, a.Request.Group, a.FilePath)));
    }

    [Fact]
    public async Task TheListIsHandedOverOnlyOnceAndTheDatabaseStaysAsItWas()
    {
        var before = SHA256.HashData(File.ReadAllBytes(_database));

        await Adopt();
        await Adopt();

        await _downloads.Received(1).Adopt(Arg.Any<IReadOnlyList<AdoptedDownload>>());
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(_database)));
    }

    [Fact]
    public async Task AHandOverThatDidNotFinishIsTriedAgain()
    {
        _downloads.Adopt(Arg.Any<IReadOnlyList<AdoptedDownload>>())
            .Returns(Task.FromException(new IOException("disk")), Task.CompletedTask);

        await Adopt();
        await Adopt();

        await _downloads.Received(2).Adopt(Arg.Any<IReadOnlyList<AdoptedDownload>>());
    }
}
