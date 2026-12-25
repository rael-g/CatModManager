using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Imports;
using CatModManager.Core.Services.Downloads;
using CatModManager.PluginSdk;
using CatModManager.Tests.Pictures;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using CmmPlugin.NexusCollections;
using CmmPlugin.NexusMods;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using static CatModManager.Tests.Plugins.NexusMods.NexusDownloadSourceTests;

namespace CatModManager.Tests.Cycle;

[Integration]
public sealed class ImportCollectionTests : IDisposable
{
    private const string Domain = "skyrimspecialedition";
    private const string Collection = Domain + "/collections/abc/revisions/3";
    private const string Manifest = """
        { "info": { "name": "c", "domainName": "skyrimspecialedition" },
          "mods": [
            { "name": "Shield", "version": "1.1", "source": { "type": "nexus", "modId": 101, "fileId": 201, "tag": "s" } },
            { "name": "Sword", "version": "2.0", "source": { "type": "nexus", "modId": 100, "fileId": 200, "tag": "w" },
              "choices": { "type": "fomod", "options": [ { "name": "S", "groups": [
                { "name": "G", "choices": [ { "name": "O", "idx": 0 } ] } ] } ] } } ],
          "modRules": [ { "type": "before", "source": { "tag": "w" }, "reference": { "tag": "s" } } ] }
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-collection-" + Path.GetRandomFileName());
    private readonly RecordedNexus _nexus = new();
    private readonly LocalServer _server = new();
    private readonly IDownloadHost _host = Substitute.For<IDownloadHost>();

    public void Dispose()
    {
        _server.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch { }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACollectionKeepsItsNamesVersionsOrderAndChoices(bool paid)
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        IServiceProvider services = null!;
        var app = await App.StartAsync(rig, composed: provider => services = provider, replace: collection =>
        {
            _host.OpenGameId.Returns(CycleRig.GameId);
            collection.AddSingleton(_host);
        });
        var folder = Path.Combine(_root, "downloads");
        Directory.CreateDirectory(folder);
        app.GameConfig.DownloadsFolderPath = folder;
        await app.GameManager.SaveCurrentGameAsync();

        var api = new NexusApiService(new NexusDatabase(Path.Combine(_root, "nexus")), new SilentLogger(), _nexus)
        {
            ApiKey = "test-key",
        };
        var ui = services.GetRequiredService<UiExtensionHost>();
        ui.RegisterDownloadSource(new NexusDownloadSource(
            api, new NexusInstalled(new FakeModOrigins()), () => [], new SilentLogger()));
        ui.RegisterRecipeReader(new CollectionRecipeReader(_ => { }));
        var definition = services.GetRequiredService<IModManagerState>().Games.Single().DefinitionId;
        api.SetDomainOverride(definition!, Domain);
        string? arrived = null;
        app.OpenImport = (path, _) =>
        {
            arrived = path;
            return Task.FromResult(ImportOutcome.Closed);
        };
        Serve("/v1/collections/abc/revisions/3/download_link.json", "c", Zip(("collection.json", Manifest)));
        Serve("/v1/games/skyrimspecialedition/mods/100/files/200/download_link.json", "w", Zip(("sword.txt", "w")));
        Serve("/v1/games/skyrimspecialedition/mods/101/files/201/download_link.json", "s", Zip(("shield.txt", "s")));
        if (!paid) Refuse();

        var downloads = services.GetRequiredService<DownloadService>();
        await downloads.Enqueue([new DownloadRequest("nexus", Collection) { Name = "Survival" }], CycleRig.GameId);
        if (!paid) await ClickAsync(downloads, Collection, "c");
        await ScreenSession.UntilAsync(() => arrived != null, "the collection arrived");
        Assert.Equal("Survival-r3.zip", Path.GetFileName(arrived));

        using var opened = await services.GetRequiredService<RecipeImport>().OpenAsync(CycleRig.GameId, arrived!);
        var choices = opened!.Recipe.Mods.Single(m => m.Name == "Sword").Packages[0].Choices!.Data;
        Assert.Equal("O", FomodPreset.Parse(choices)!.Steps[0].Groups[0].Options[0].Name);
        var profile = await opened.ImportAsync("Survival", new HashSet<int>(), new Dictionary<int, string>());
        if (!paid)
        {
            // One page at a time, in the order the downloads were asked for.
            foreach (var _ in new[] { 0, 1 })
            {
                await ScreenSession.UntilAsync(
                    () => downloads.Items.Any(i => i.State == DownloadState.WaitingForUser), "a page is open");
                var waiting = downloads.Items.Single(i => i.State == DownloadState.WaitingForUser).Reference;
                await ClickAsync(downloads, waiting, waiting.EndsWith("200") ? "w" : "s");
                await ScreenSession.UntilAsync(
                    () => downloads.Items.Single(i => i.Reference == waiting).State == DownloadState.Completed,
                    "the file arrived");
            }
        }

        var mods = () => rig.Profiles.LoadProfileAsync(profile).Result!.Mods.Where(m => m.IsEnabled).ToList();
        await ScreenSession.UntilAsync(() => mods().Count == 2, "both mods are in");
        // Sword is installed before Shield, so Shield is above it.
        Assert.Equal([("Shield", "1.1"), ("Sword", "2.0")], mods().Select(m => (m.Name, m.Version)));
        Assert.Equal(["Shield-101-1.1-201.zip", "Sword-100-2.0-200.zip"],
            Directory.GetFiles(folder, "S*-1*").Select(Path.GetFileName).Order());
    }

    private void Serve(string links, string page, byte[] file)
    {
        _server.At(page).Bytes = file;
        _server.At(page).Release();
        _nexus.Json(links, $$"""[ { "URI": "{{_server.Url(page)}}.zip" } ]""");
        _server.At(page + ".zip").Bytes = file;
        _server.At(page + ".zip").Release();
        _links[page] = links;
    }

    private readonly Dictionary<string, string> _links = new();

    private void Refuse()
    {
        foreach (var links in _links.Values) _nexus.Status(links, HttpStatusCode.Forbidden);
    }

    /// <summary>The user clicking on the page, which sends the link with its key back.</summary>
    private async Task ClickAsync(DownloadService downloads, string reference, string page)
    {
        await ScreenSession.UntilAsync(
            () => downloads.Items.Any(i => i.Reference == reference && i.State == DownloadState.WaitingForUser),
            "the page is open");
        _nexus.Json(_links[page], $$"""[ { "URI": "{{_server.Url(page)}}.zip" } ]""");
        await downloads.ReceiveLink($"nxm://{reference}?key=k&expires=1");
    }

    private static byte[] Zip(params (string Name, string Content)[] entries)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
        return stream.ToArray();
    }
}
