using System;
using System.IO;
using CatModManager.Core.Imports;
using CatModManager.Core.Models;
using CatModManager.Core.Recipes;
using CatModManager.Core.Services;
using CatModManager.Core.Services.Downloads;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Recipes;

[Integration]
public sealed class WaitingDownloadsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("cmm-waiting-").FullName;

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Fact]
    public void OnlyWhatTheImportsOfTheProfileWaitForIsNamed()
    {
        var database = new AppDatabase(new TempPathService(_root));
        Execute(database, """
            INSERT INTO games (id, display_name) VALUES (1, 'Game');
            INSERT INTO profiles (id, game_id, name) VALUES (1, 1, 'One'), (2, 1, 'Two');
            """);
        var imports = new ImportStore(database);
        var mine = imports.Create(1, 1, [new StoredImportMod(0, new ImportMod())]);
        var theirs = imports.Create(1, 2, [new StoredImportMod(0, new ImportMod())]);
        var waiting = new WaitingDownloads(imports,
            () =>
            [
                new WantedItem(100, 1, DownloadState.Queued, null, [new ImportWant(mine, 0, 0)]),
                new WantedItem(200, 1, DownloadState.Queued, null, [new ImportWant(theirs, 0, 0)]),
            ],
            () => [Item(100, "Mine"), Item(200, "Theirs"), Item(300, "Asked for by hand")]);

        Assert.Equal(["Mine"], waiting.Of(1));
        Assert.Empty(waiting.Of(3));
    }

    private static DownloadItem Item(long id, string name) => new(id, 1, "fake", name) { Name = name };

    private static void Execute(AppDatabase database, string sql)
    {
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
