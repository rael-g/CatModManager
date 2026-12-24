using System;
using System.IO;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CmmPlugin.NexusMods;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CatModManager.Tests.Plugins.NexusMods;

[Integration]
public sealed class NexusOldTracksTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CMM_NexusTracks_" + Guid.NewGuid().ToString("N"));
    private readonly FakeModOrigins _origins = new();
    private readonly MemoryPluginSettings _settings = new();
    private readonly string _database;

    public NexusOldTracksTests()
    {
        _database = new NexusDatabase(_dir).Path;
        Insert("/mods/Sword", 100, 200, "SkyrimSpecialEdition", "/downloads/sword.7z");
        Insert("/mods/Unknown", 0, 0, "", null);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, true);
    }

    private void Insert(string folder, int modId, int fileId, string domain, string? archive)
    {
        using var connection = new SqliteConnection($"Data Source={_database}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO tracks (mod_folder_path, mod_id, file_id, version, game_domain, source_archive_path)
            VALUES (@folder, @mod, @file, '1.0', @domain, @archive)
            """;
        command.Parameters.AddWithValue("@folder", folder);
        command.Parameters.AddWithValue("@mod", modId);
        command.Parameters.AddWithValue("@file", fileId);
        command.Parameters.AddWithValue("@domain", domain);
        command.Parameters.AddWithValue("@archive", (object?)archive ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    private Task Adopt() => NexusOldTracks.AdoptOnceAsync(_database, _origins, _settings, new SilentLogger());

    [Fact]
    public async Task WhatThePluginKnewIsHandedOverOnceAndTheDatabaseIsOnlyRead()
    {
        SqliteConnection.ClearAllPools();
        var before = File.ReadAllBytes(_database);

        await Adopt();
        await Adopt();

        var adopted = Assert.Single(_origins.Adopted);
        Assert.Equal(new AdoptedOrigin("/mods/Sword",
            new ModOrigin("nexus", "skyrimspecialedition/mods/100/files/200"), "/downloads/sword.7z"), adopted);
        SqliteConnection.ClearAllPools();
        Assert.Equal(before, File.ReadAllBytes(_database));
    }
}
