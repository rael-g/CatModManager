using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using NSubstitute;
using CatModManager.Tests.Support;
using CatModManager.Core.Services;
using CatModManager.Core.Models;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// Combination of Unit and light Integration tests for Core services.
/// Uses NSubstitute for aggressive isolation where possible.
/// </summary>
[Integration]
public class CoreServicesTests : IDisposable
{
    private readonly string _tempDir;

    public CoreServicesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "CoreTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void CatPathService_ShouldResolveCorrectPaths()
    {
        var pathService = new CatPathService(_tempDir);
        
        Assert.Equal(_tempDir, pathService.BaseDataPath);
        Assert.Equal(Path.Combine(_tempDir, "game_definitions"), pathService.GameSupportsPath);
        Assert.Equal(Path.Combine(_tempDir, "downloads"), pathService.DownloadsPath);
    }

    [Fact]
    public void ConfigService_Persistence_Integration()
    {
        var mockPaths = Substitute.For<ICatPathService>();
        mockPaths.BaseDataPath.Returns(_tempDir);
        
        var db = new AppDatabase(mockPaths);
        var store = new MemoryPluginSettings();
        var service = new ConfigService(store, db, new MockLogService());

        service.Current.LastProfileName = "PersistedProfile";
        service.Save();

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var newService = new ConfigService(store, db, new MockLogService());
        Assert.Equal("PersistedProfile", newService.Current.LastProfileName);
    }

    [Fact]
    public void SettingsOlderVersionsKeptInTheDatabaseAreBroughtOver()
    {
        var paths = Substitute.For<ICatPathService>();
        paths.BaseDataPath.Returns(_tempDir);
        var db = new AppDatabase(paths);
        using (var conn = db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO app_config (key, value) VALUES ('Theme', 'Light'), ('ModSortAscending', '0')";
            cmd.ExecuteNonQuery();
        }

        var store  = new MemoryPluginSettings();
        new ConfigService(store, db, new MockLogService());
        var reopened = new ConfigService(store, db, new MockLogService());

        Assert.Equal("Light", reopened.Current.Theme);
        Assert.False(reopened.Current.ModSortAscending);
    }

    [Fact]
    public void WhatIsStoredWinsOverTheDatabase()
    {
        var paths = Substitute.For<ICatPathService>();
        paths.BaseDataPath.Returns(_tempDir);
        var db = new AppDatabase(paths);
        using (var conn = db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO app_config (key, value) VALUES ('Theme', 'Light')";
            cmd.ExecuteNonQuery();
        }
        var store = new MemoryPluginSettings();
        var first = new ConfigService(store, db, new MockLogService());
        first.Current.Theme = "Dark";
        first.Save();

        Assert.Equal("Dark", new ConfigService(store, db, new MockLogService()).Current.Theme);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, true); } catch { }
        }
    }
}
