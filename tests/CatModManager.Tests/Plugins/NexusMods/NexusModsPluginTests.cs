using System;
using System.IO;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CmmPlugin.NexusMods;
using Microsoft.Data.Sqlite;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Plugins.NexusMods;

[Integration]
public class NexusModsPluginTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CMM_NexusPlugin_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, true);
    }

    [Fact]
    public void ItIsADownloadSourceAndAddsNoInspectorTab()
    {
        var context = Substitute.For<IPluginContext>();
        context.AppDataPath.Returns(_dir);
        context.Settings.Returns(new MemoryPluginSettings());
        context.Origins.Returns(new FakeModOrigins());

        new NexusModsPlugin().Initialize(context);

        context.Ui.Received(1).RegisterDownloadSource(Arg.Any<IDownloadSource>());
        context.Ui.DidNotReceive().RegisterInspectorTab(Arg.Any<IInspectorTab>());
    }
}
