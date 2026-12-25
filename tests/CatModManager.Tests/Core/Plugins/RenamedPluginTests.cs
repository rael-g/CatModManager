using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Core.Plugins;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Lilmihe;
using Microsoft.Data.Sqlite;

namespace CatModManager.Tests.Core.Plugins;

[Integration]
public sealed class RenamedPluginTests : IDisposable
{
    private const string Migration = "031_plugin_package_ids.sql";

    private readonly TempPathService _paths = new();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _paths.Dispose();
    }

    private string Settings(string id) => Path.Combine(_paths.BaseDataPath, "settings", id + ".json");

    private static void Write(string path, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
    }

    [Fact]
    public void SettingsAreRenamedOnce()
    {
        Write(Settings("nexus-mods"), "old");

        RenamedPluginFiles.Move(_paths.BaseDataPath, new MockLogService());
        RenamedPluginFiles.Move(_paths.BaseDataPath, new MockLogService());

        Assert.Equal("old", File.ReadAllText(Settings("CmmPlugin.NexusMods")));
        Assert.False(File.Exists(Settings("nexus-mods")));
    }

    [Fact]
    public void SettingsAlreadyUnderTheNewIdAreNotReplaced()
    {
        Write(Settings("save-manager"), "old");
        Write(Settings("CmmPlugin.SaveManager"), "new");

        RenamedPluginFiles.Move(_paths.BaseDataPath, new MockLogService());

        Assert.Equal("new", File.ReadAllText(Settings("CmmPlugin.SaveManager")));
        Assert.Equal("old", File.ReadAllText(Settings("save-manager")));
    }

    private string InData(params string[] path) => Path.Combine([_paths.BaseDataPath, .. path]);

    [Fact]
    public void DataFoldersAreRenamedWithWhatTheyHold()
    {
        Write(InData("plugins", "nexusmods", "nexus.db"), "db");
        Write(InData("save_backups", "re2", "slot.zip"), "slot");

        RenamedPluginFiles.Move(_paths.BaseDataPath, new MockLogService());

        Assert.Equal("db", File.ReadAllText(InData("plugins", "CmmPlugin.NexusMods", "nexus.db")));
        Assert.Equal("slot",
            File.ReadAllText(InData("plugins", "CmmPlugin.SaveManager", "save_backups", "re2", "slot.zip")));
        Assert.False(Directory.Exists(InData("plugins", "nexusmods")));
        Assert.False(Directory.Exists(InData("save_backups")));
    }

    [Fact]
    public void ADatabaseUnderTheNewIdKeepsItsOwnFilesAndTheOldOneStaysWhole()
    {
        Write(InData("plugins", "nexusmods", "nexus.db"), "old");
        Write(InData("plugins", "nexusmods", "nexus.db-journal"), "old journal");
        Write(InData("plugins", "CmmPlugin.NexusMods", "nexus.db"), "new");

        RenamedPluginFiles.Move(_paths.BaseDataPath, new MockLogService());

        Assert.Equal("new", File.ReadAllText(InData("plugins", "CmmPlugin.NexusMods", "nexus.db")));
        Assert.False(File.Exists(InData("plugins", "CmmPlugin.NexusMods", "nexus.db-journal")));
        Assert.Equal("old", File.ReadAllText(InData("plugins", "nexusmods", "nexus.db")));
        Assert.Equal("old journal", File.ReadAllText(InData("plugins", "nexusmods", "nexus.db-journal")));
    }

    [Fact]
    public void ARenameCutShortIsFinishedByTheNextOne()
    {
        var target = InData("plugins", "CmmPlugin.SaveManager", "save_backups");
        Write(Path.Combine(target, "re2", "first.zip"), "moved already");
        Write(InData("save_backups", "re2", "second.zip"), "still to move");
        Write(InData("save_backups", "settings.json"), "settings");

        RenamedPluginFiles.Move(_paths.BaseDataPath, new MockLogService());

        Assert.Equal("moved already", File.ReadAllText(Path.Combine(target, "re2", "first.zip")));
        Assert.Equal("still to move", File.ReadAllText(Path.Combine(target, "re2", "second.zip")));
        Assert.Equal("settings", File.ReadAllText(Path.Combine(target, "settings.json")));
        Assert.False(Directory.Exists(InData("save_backups")));
    }

    [Fact]
    public void DataPerProfileMovesToTheNewIdAndKeepsBothWhenBothHaveAValue()
    {
        ApplyMigrationsBefore(Migration);
        Execute("""
            INSERT INTO games (id, display_name) VALUES (1, 'g');
            INSERT INTO profiles (id, game_id, name) VALUES (1, 1, 'p');
            INSERT INTO plugin_profile_data VALUES
                (1, 'bethesda-tools', 'order', 'old order'),
                (1, 'bethesda-tools', 'other', 'only old'),
                (1, 'CmmPlugin.BethesdaTools', 'order', 'new order'),
                (1, 'absent-plugin', 'a', 'kept');
            """);

        var store = new SqlitePluginDataStore(new AppDatabase(_paths), new MockLogService());

        var all = store.AllOf(1);
        Assert.Equal("new order", all["cmmplugin.bethesdatools"]["order"]);
        Assert.Equal("only old", all["CmmPlugin.BethesdaTools"]["other"]);
        Assert.Equal("old order", all["bethesda-tools"]["order"]);
        Assert.Equal("kept", all["absent-plugin"]["a"]);
    }

    [Fact]
    public void EveryRenamedIdIsInTheMigration()
    {
        var sql = AppDatabase.LoadMigrations().Single(m => m.Name == Migration).Content;

        Assert.All(RenamedPlugins.Ids, id =>
        {
            Assert.Contains($"'{id.Key}'", sql);
            Assert.Contains($"THEN '{id.Value}'", sql);
        });
    }

    private void ApplyMigrationsBefore(string name)
    {
        var earlier = AppDatabase.LoadMigrations()
            .Where(m => string.CompareOrdinal(m.Name, name) < 0).ToList();
        using var connection = new SqliteConnection(
            $"Data Source={Path.Combine(_paths.BaseDataPath, "cmm.db")};Foreign Keys=False");
        var result = new MigrationHelper(earlier, connection).Migrate().GetAwaiter().GetResult();
        Assert.True(result.Success, result.Message);
    }

    private void Execute(string sql)
    {
        using var connection = new SqliteConnection(
            $"Data Source={Path.Combine(_paths.BaseDataPath, "cmm.db")};Foreign Keys=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
