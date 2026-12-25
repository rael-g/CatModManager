using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Plugins;
using CatModManager.Core.Plugins.Feed;
using CatModManager.Core.Services;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using Microsoft.Data.Sqlite;

namespace CatModManager.Tests.Support;

/// <summary>A data folder, a fake nuget.org and everything the windows of plugins are made of.</summary>
public sealed class PluginWorld : IDisposable
{
    public PluginWorld()
    {
        Database = new AppDatabase(Paths);
        Start();
    }

    public TempPathService Paths { get; } = new();
    public AppDatabase Database { get; }
    public FakeNuGet NuGet { get; } = new();
    public FakeDialogs Dialogs { get; } = new();
    public MockLogService Log { get; } = new();

    public PluginStore Store { get; private set; } = null!;
    public PluginSession Session { get; private set; } = null!;
    public PluginCatalog Catalog { get; private set; } = null!;
    public PluginInstalls Installs { get; private set; } = null!;

    /// <summary>What a new start of CMM does: nothing of a plugin is run.</summary>
    public void Start(HostVersions? host = null)
    {
        Store = new PluginStore(Paths, Database, Log, host);
        Session = new PluginSession(Store, Log);
        Session.Start(new PluginStartOptions([]), _ => { });
        Catalog = new PluginCatalog(NuGet.Feed(), Store);
        Installs = new PluginInstalls(Catalog, Store, Log);
    }

    public string Pack(TestPackage package) => package.Write(Path.Combine(Paths.BaseDataPath, "made"));

    public FakeNuGet.Published Publish(TestPackage package, params string[] owners) =>
        NuGet.PublishFile(Pack(package), owners);

    public PluginsViewModel Window() => new(Session, Store, Catalog, Installs, Log) { Dialogs = Dialogs };

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Paths.Dispose();
    }
}

/// <summary>Answers the questions about plugins and keeps what was asked.</summary>
public sealed class FakeDialogs : IPluginDialogs
{
    public List<PluginQuestion> Asked { get; } = [];
    public bool Accepts { get; set; } = true;
    public bool DeletesData { get; set; }
    public string? Package { get; set; }

    public Task<bool> ConfirmInstallAsync(PluginQuestion question)
    {
        Asked.Add(question);
        return Task.FromResult(Accepts);
    }

    public Task<(bool Confirmed, bool DeleteData)> ConfirmUninstallAsync(string name) =>
        Task.FromResult((Accepts, DeletesData));

    public Task<string?> PickPackageAsync() => Task.FromResult(Package);
}
