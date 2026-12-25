using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Plugins;
using CatModManager.Core.Plugins.Feed;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using Microsoft.Data.Sqlite;

namespace CatModManager.Tests.Core.Plugins.Feed;

[Integration]
public sealed class PluginCatalogTests : IDisposable
{
    private readonly TempPathService _paths = new();
    private readonly FakeNuGet _nuget = new();
    private readonly PluginStore _store;

    private static CancellationToken Now => TestContext.Current.CancellationToken;

    public PluginCatalogTests() => _store = new PluginStore(_paths, new AppDatabase(_paths), new MockLogService());

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _paths.Dispose();
    }

    private PluginCatalog Catalog(PluginFeed? feed = null) => new(feed ?? _nuget.Feed(), _store);

    private FakeNuGet.Published Publish(TestPackage package) =>
        _nuget.PublishFile(package.Write(Path.Combine(_paths.BaseDataPath, "made")), "the-owner");

    private async Task<FeedInstall> Best(PluginCatalog catalog, string id) =>
        new((await catalog.LookUpAsync(id, null, Now)).Choice.Best!, await catalog.OwnersAsync(id, Now));

    private static string[] Downloaded() => Directory.GetFiles(Path.GetTempPath(), "cmm-*.nupkg");

    private async Task Refused<T>(PluginCatalog catalog, FeedInstall install, string why) where T : Exception
    {
        var before = Downloaded();

        var error = await Assert.ThrowsAsync<T>(() => catalog.InstallAsync(install, null, Now));

        Assert.Contains(why, error.Message);
        Assert.Empty(_store.All());
        Assert.Empty(Downloaded().Except(before));
    }

    [Fact]
    public async Task WhatIsPublishedIsDownloadedCheckedAndInstalledWithItsOwners()
    {
        Publish(new TestPackage("Some.Plugin"));
        var catalog = Catalog();
        var before = Downloaded();
        long received = 0;

        var record = await catalog.InstallAsync(await Best(catalog, "Some.Plugin"),
            new Immediately(p => received = p.Received), Now);

        Assert.Equal(("Some.Plugin", "1.0.0"), (record.Id, record.Version));
        Assert.Equal(["the-owner"], Assert.Single(_store.All()).Owners!);
        Assert.True(received > 0);
        Assert.Empty(Downloaded().Except(before));
    }

    [Fact]
    public async Task APackageOtherThanThePublishedHashSaysIsRefused()
    {
        Publish(new TestPackage("Some.Plugin")).Hash = Convert.ToBase64String(new byte[64]);
        var catalog = Catalog();

        await Refused<PluginInstallException>(catalog, await Best(catalog, "Some.Plugin"), "SHA-512");
    }

    [Fact]
    public async Task ADifferentPluginThanTheOneAskedForIsRefused()
    {
        var served = Publish(new TestPackage("Other.Plugin"));
        _nuget.Publish("Some.Plugin", "1.0.0").Package = served.Package;
        var catalog = Catalog();

        await Refused<PluginInstallException>(catalog, await Best(catalog, "Some.Plugin"), "asked for");
    }

    [Fact]
    public async Task ADownloadOverTheLimitIsStopped()
    {
        Publish(new TestPackage("Some.Plugin"));
        var feed = new PluginFeed(new HttpClient(_nuget, disposeHandler: false), _nuget.Index, new("CMM", "1"))
        {
            MostDownloadBytes = 100,
        };
        var catalog = Catalog(feed);

        await Refused<PluginFeedException>(catalog, await Best(catalog, "Some.Plugin"), "too large");
    }

    [Fact]
    public async Task CancellingTheDownloadLeavesNothing()
    {
        Publish(new TestPackage("Some.Plugin"));
        var catalog = Catalog();
        var install = await Best(catalog, "Some.Plugin");
        using var cancel = new CancellationTokenSource();
        var before = Downloaded();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => catalog.InstallAsync(install, new Immediately(_ => cancel.Cancel()), cancel.Token));

        Assert.Empty(_store.All());
        Assert.Empty(Downloaded().Except(before));
    }

    [Fact]
    public async Task APluginWithNothingListedIsGoneAndTheInstalledVersionIsDescribed()
    {
        _nuget.Publish("Some.Plugin", "1.0.0").Listed = false;

        var published = await Catalog().LookUpAsync("Some.Plugin", "1.0.0", Now);

        Assert.True(published.Gone);
        Assert.Equal("1.0.0", published.Installed!.Version);
        Assert.True((await Catalog().LookUpAsync("Unknown", null, Now)).Gone);
    }

    private sealed class Immediately(Action<FeedProgress> report) : IProgress<FeedProgress>
    {
        public void Report(FeedProgress value) => report(value);
    }
}
