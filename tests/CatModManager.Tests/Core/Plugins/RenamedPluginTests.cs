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
