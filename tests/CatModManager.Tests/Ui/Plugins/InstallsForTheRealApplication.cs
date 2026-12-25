using System;
using System.IO;
using CatModManager.Core.Plugins;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using Microsoft.Data.Sqlite;

namespace CatModManager.Tests.Ui.Plugins;

/// <summary>What eng/app.sh runs to install packages into the data folder of the application it starts.</summary>
[Integration]
public class InstallsForTheRealApplication
{
    private const string Packages = "CMM_PACKAGES";
    private const string DataFolder = "CMM_INSTALL_DATA";

    [Fact(Explicit = true)]
    public void TheNamedPackagesAreInstalled()
    {
        var data = Environment.GetEnvironmentVariable(DataFolder);
        Assert.False(string.IsNullOrWhiteSpace(data), $"{DataFolder} names the data folder to install into.");
        var paths = new CatPathService(data);
        var store = new PluginStore(paths, new AppDatabase(paths), new MockLogService());

        foreach (var package in Environment.GetEnvironmentVariable(Packages)!.Split(Path.PathSeparator))
            store.Install(package);

        SqliteConnection.ClearAllPools();
    }
}
