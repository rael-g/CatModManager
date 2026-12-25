using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using CatModManager.Core.Plugins;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using Microsoft.Data.Sqlite;
using NSubstitute;

namespace CatModManager.Tests.Ui.Plugins;

/// <summary>The plugins of tests/Plugins, as their builds pack them, through the store and the loader.</summary>
[Integration]
public sealed class PackedPluginTests : IDisposable
{
    private static readonly string Fixtures = Path.Combine(RepositoryRoot(), "tests", "Plugins");

    /// <summary>Debug or Release, whichever these tests and so the fixtures were built as.</summary>
    private static readonly string Configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;

    private readonly TempPathService _paths = new();
    private readonly List<string> _said = [];
    private readonly PluginStore _store;
    private readonly PluginLoader _loader;

    public PackedPluginTests()
    {
        var log = new MockLogService();
        var database = new AppDatabase(_paths);
        var said = Substitute.For<IPluginLogger>();
        said.When(l => l.Log(Arg.Any<string>())).Do(call => _said.Add(call.Arg<string>()));
        _store = new PluginStore(_paths, database, log);
        _loader = new PluginLoader(log, said, Substitute.For<IEventBus>(), new UiExtensionHost(),
            Substitute.For<IModManagerState>(), Substitute.For<IArchiveExtractor>(), _paths,
            new SettingsStores(_paths, said), Substitute.For<IDownloads>(), Substitute.For<IModOrigins>(),
            new SqlitePluginDataStore(database, log), Substitute.For<IRecipeExport>());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _paths.Dispose();
    }

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "CatModManager.slnx"))) folder = folder.Parent!;
        return folder.FullName;
    }

    private void Install(string id) => _store.Install(Path.Combine(Fixtures, "feed", id + ".1.0.0.nupkg"));

    private PluginSession Start(params DevelopmentPlugin[] development)
    {
        var session = new PluginSession(_store, new MockLogService());
        session.Start(new PluginStartOptions(development), _loader.Load);
        return session;
    }

    private static string LoadedFrom(string assembly, string plugin) => AssemblyLoadContext.All
        .Where(c => c.Name == plugin).SelectMany(c => c.Assemblies)
        .Single(a => a.GetName().Name == assembly).Location;

    [Fact]
    public void APluginKeepsTheIdItWasRecordedWithHoweverItsDllSpellsIt()
    {
        Install("OlderPlugin");
        var dll = Path.Combine(_store.FolderOf("OlderPlugin", "1.0.0"), "OlderPlugin.dll");

        _loader.Load(new PluginCandidate("olderplugin", "1.0.0", dll, Development: false));

        Assert.Equal("olderplugin", Assert.Single(_loader.LoadedPlugins).Metadata.Id);
    }

    [Fact]
    public void TwoPluginsEachRunWithTheirOwnVersionOfALibraryAndOneWithANativeOne()
    {
        Install("OlderPlugin");
        Install("NewerPlugin");
        Install("NativePlugin");

        var session = Start();

        Assert.Empty(session.Skipped);
        Assert.Equal(["Native runs SQLite 3", "Newer says greeting 2", "Older says greeting 1"],
            _said.Order().ToList());
        Assert.StartsWith(Path.GetFullPath(_paths.BaseDataPath),
            Path.GetFullPath(LoadedFrom("Microsoft.Data.Sqlite", "NativePlugin")), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheOutputFolderOfAProjectLoadsInDevelopmentWithTheSharedLibrariesOfTheApplication()
    {
        var output = Path.Combine(_paths.BaseDataPath, "output");
        Folders.Copy(Path.Combine(Fixtures, "OlderPlugin", "bin", Configuration, "net10.0"), output);
        File.Copy(typeof(ICmmPlugin).Assembly.Location, Path.Combine(output, "CatModManager.PluginSdk.dll"));

        var found = DevelopmentPlugins.In([output], new MockLogService());
        var session = Start([.. found]);

        Assert.Equal("OlderPlugin", Assert.Single(found).Id);
        Assert.True(Assert.Single(session.Loaded).Development);
        Assert.Contains("Older says greeting 1", _said);
    }

    [Fact]
    public void TheVariableNamesTheFoldersAndWithoutItTheFileOfTheBuildDoes()
    {
        File.WriteAllLines(Path.Combine(_paths.BaseDataPath, DevelopmentPlugins.BuildFile), ["/built"]);
        var two = "/one" + Path.PathSeparator + "/two";

        Assert.Equal(["/one", "/two"], DevelopmentPlugins.Folders(two, _paths.BaseDataPath));
        Assert.Empty(DevelopmentPlugins.Folders("", _paths.BaseDataPath));
        Assert.Equal(["/built"], DevelopmentPlugins.Folders(null, _paths.BaseDataPath));
    }
}
