using System;
using System.Linq;
using CatModManager.Core.Plugins;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using Microsoft.Data.Sqlite;
using NSubstitute;

namespace CatModManager.Tests.Ui.Plugins;

[Integration]
public sealed class PluginStartTests : IDisposable
{
    private static readonly PluginAssemblyMetadata Some = new("Some.Plugin", "Some Plugin", "1.0.0", "", null);

    private readonly TempPathService _paths = new();
    private readonly UiExtensionHost _host = new();
    private readonly PluginLoader _loader;

    public PluginStartTests()
    {
        var log = new MockLogService();
        _loader = new PluginLoader(log, Substitute.For<IPluginLogger>(), Substitute.For<IEventBus>(), _host,
            Substitute.For<IModManagerState>(), Substitute.For<IArchiveExtractor>(), _paths,
            new SettingsStores(_paths, Substitute.For<IPluginLogger>()), Substitute.For<IDownloads>(),
            Substitute.For<IModOrigins>(), new SqlitePluginDataStore(new AppDatabase(_paths), log),
            Substitute.For<IRecipeExport>());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _paths.Dispose();
    }

    private sealed class Plugin(Action<IPluginContext> initialize) : ICmmPlugin
    {
        public void Initialize(IPluginContext context) => initialize(context);
    }

    private static void RegisterSome(IPluginContext context)
    {
        context.Ui.RegisterInspectorTab(Substitute.For<IInspectorTab>());
        context.Ui.RegisterVfsLifecycleHook(Substitute.For<IVfsLifecycleHook>());
        context.Ui.SetFolderTargetGroup("group", [Substitute.For<IFolderTarget>()]);
    }

    [Fact]
    public void NothingAPluginThatFailedToStartRegisteredCounts()
    {
        IPluginRegistrar kept = null!;
        var plugin = new Plugin(context =>
        {
            kept = context.Ui;
            RegisterSome(context);
            throw new InvalidOperationException("broken");
        });

        Assert.Throws<InvalidOperationException>(() => _loader.Start(Some, plugin));
        kept.RegisterInspectorTab(Substitute.For<IInspectorTab>());

        Assert.Empty(_host.InspectorTabs);
        Assert.Empty(_host.VfsHooks);
        Assert.Empty(_host.FolderTargets);
        Assert.Empty(_host.Contributions);
        Assert.Empty(_loader.LoadedPlugins);
    }

    [Fact]
    public void WhatAPluginRegistersCountsOnceItHasStartedAndAfterwards()
    {
        IPluginRegistrar kept = null!;

        _loader.Start(Some, new Plugin(context =>
        {
            kept = context.Ui;
            RegisterSome(context);
        }));
        kept.RegisterInspectorTab(Substitute.For<IInspectorTab>());

        Assert.Equal(2, _host.InspectorTabs.Count);
        Assert.Single(_host.VfsHooks);
        Assert.Single(_host.FolderTargets);
        Assert.Equal(3, _host.Contributions["Some.Plugin"].Count);
        Assert.Equal("Some.Plugin", _loader.LoadedPlugins.Single().Metadata.Id);
    }
}
