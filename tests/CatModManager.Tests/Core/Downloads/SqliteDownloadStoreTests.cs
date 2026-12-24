using System;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.Downloads;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CatModManager.Tests.Core.Downloads;

[Integration]
public sealed class SqliteDownloadStoreTests : IDisposable
{
    private readonly TempPathService _paths = new();
    private readonly AppDatabase _db;
    private readonly SqliteDownloadStore _store;
    private readonly SqliteGameService _games;

    public SqliteDownloadStoreTests()
    {
        _db = new AppDatabase(_paths);
        _store = new SqliteDownloadStore(_db);
        _games = new SqliteGameService(_db);
    }

    [Fact]
    public async Task AnItemComesBackWhole()
    {
        var record = await NewRecordAsync();
        record.Version = "1.2";
        record.Choices = new InstallerChoices("fake", "what was chosen");
        record.Wants = [new ImportWant(1, 2, 3, "https://example.test")];
        _store.Save(record);
        record.State = DownloadState.Completed;
        _store.Save(record);

        var loaded = Assert.Single(_store.Load());

        Assert.Equal((record.Id, "1.2", DownloadState.Completed, record.AddedAt),
                     (loaded.Id, loaded.Version, loaded.State, loaded.AddedAt));
        Assert.Equal(record.Choices, loaded.Choices);
        Assert.Equal(record.Wants, loaded.Wants);
    }

    [Fact]
    public async Task RemovingTheGameRemovesItsItems()
    {
        var record = await NewRecordAsync();
        _store.Save(record);

        await _games.DeleteGameAsync(record.GameId);

        Assert.Empty(_store.Load());
    }

    private async Task<DownloadRecord> NewRecordAsync() => new()
    {
        GameId    = await _games.SaveGameAsync(new Game { DisplayName = "Game" }),
        Source    = "fake",
        Reference = "1",
        AddedAt   = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
    };

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _paths.Dispose();
    }
}
