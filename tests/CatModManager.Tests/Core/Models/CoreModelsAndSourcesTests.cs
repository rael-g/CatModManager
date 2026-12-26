using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;
using Xunit;
using CatModManager.Tests.Support;
using CatModManager.Core.Models;
using CatModManager.Core.Services;

namespace CatModManager.Tests.Core.Models;

[Integration]
public class CoreModelsAndSourcesTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ICatPathService _pathService;

    public CoreModelsAndSourcesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "CoreTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _pathService = new CatPathService();
    }

    [Fact]
    public void CatPathService_Returns_Valid_Paths()
    {
        Assert.NotNull(_pathService.BaseDataPath);
        Assert.NotNull(_pathService.GameSupportsPath);
        Assert.NotNull(_pathService.DownloadsPath);
    }

    [Fact]
    public void ConfigService_Load_Save_Basic()
    {
        var paths = new Support.MockCatPathService(_tempDir);

        var store = new MemoryPluginSettings();
        var configService = new ConfigService(store, new AppDatabase(paths), new MockLogService());
        configService.Current.LastProfileName = "Test";
        configService.Save();

        var config2 = new ConfigService(store, new AppDatabase(paths), new MockLogService());
        Assert.Equal("Test", config2.Current.LastProfileName);
    }

    /// <summary>
    /// The sort preference survives the process, which is the whole point of storing it. Descending
    /// is asserted rather than ascending because ascending is also the default — a value that was
    /// never written back would pass either way.
    /// </summary>
    [Fact]
    public void ConfigService_RemembersTheModSortPreference()
    {
        var paths = new Support.MockCatPathService(_tempDir);

        var store = new MemoryPluginSettings();
        var configService = new ConfigService(store, new AppDatabase(paths), new MockLogService());
        configService.Current.ModSortColumn    = "Name";
        configService.Current.ModSortAscending = false;
        configService.Save();

        var reopened = new ConfigService(store, new AppDatabase(paths), new MockLogService());
        Assert.Equal("Name", reopened.Current.ModSortColumn);
        Assert.False(reopened.Current.ModSortAscending);
    }

    [Fact]
    public void Mod_Model_Property_Changes()
    {
        var mod = new Mod("Old", "Path", 0);
        bool fired = false;
        mod.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(mod.Name)) fired = true; };
        mod.Name = "New";
        Assert.True(fired);
    }

    [Fact]
    public void PhysicalFileSource_Basic()
    {
        string path = Path.Combine(_tempDir, "file.txt");
        File.WriteAllText(path, "content");
        var source = new PhysicalFileSource(path);
        
        Assert.Equal(7, source.Length);
        using var stream = source.OpenRead();
        Assert.NotNull(stream);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
    }
}
