using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.Downloads;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CmmPlugin.NexusMods;
using Microsoft.Data.Sqlite;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Plugins.NexusMods;

[Integration]
public class NexusDownloadSourceTests : IDisposable
{
    private const string Sword = "skyrimspecialedition/mods/100/files/200";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CMM_NexusSource_" + Guid.NewGuid().ToString("N"));
    private readonly RecordedNexus _nexus = new();
    private readonly List<string> _told = [];
    private readonly NexusApiService _api;
    private readonly FakeModOrigins _origins = new();
    private readonly NexusDownloadSource _source;

    public NexusDownloadSourceTests()
    {
        var database = new NexusDatabase(_dir);
        _api = new NexusApiService(database, new SilentLogger(), _nexus) { ApiKey = "test-key" };
        _source = Source();

        _nexus.Json("/v1/games/skyrimspecialedition/mods/100.json",
            """{ "name": "Sword Page", "version": "1.0", "category_id": 7 }""");
        _nexus.Json("/v1/games/skyrimspecialedition/mods/100/files.json",
            """{ "files": [ { "file_id": 200, "name": "Sword Main", "version": "2.0" } ] }""");
        _nexus.Json("/v1/games/skyrimspecialedition.json",
            """{ "id": 1704, "categories": [ { "category_id": 7, "name": "Weapons" } ] }""");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, true);
    }

    private void PaidAccount() =>
        _nexus.Json("/v1/games/skyrimspecialedition/mods/100/files/200/download_link.json",
            """[ { "URI": "https://cdn.example/150cdeff.7z" } ]""");

    private void FreeAccount() =>
        _nexus.Status("/v1/games/skyrimspecialedition/mods/100/files/200/download_link.json", HttpStatusCode.Forbidden);

    private Task<DownloadAnswer> Resolve(DownloadRequest request) =>
        _source.ResolveAsync(request, CancellationToken.None);

    private static DownloadRequest Request(string reference) => new(NexusDownloadSource.SourceId, reference);

    [Fact]
    public void AModLinkKeepsItsPermissionOutOfTheReference()
    {
        var request = _source.Read("nxm://SkyrimSpecialEdition/mods/100/files/200?key=abc&expires=99&user_id=1")!;

        Assert.Equal((Sword, "key=abc&expires=99"), (request.Reference, request.Grant));
    }

    [Theory]
    [InlineData("fake://mods/1/files/2")]
    [InlineData("nxm://skyrim/mods/1")]
    [InlineData("nxm://skyrim/other/1/files/2")]
    public void OtherLinksAreNotRead(string link) => Assert.Null(_source.Read(link));

    [Fact]
    public async Task APaidAccountGetsTheFileWithTheNameVersionAndGroupOfNexus()
    {
        PaidAccount();

        var ready = Assert.IsType<DownloadAnswer.Ready>(await Resolve(Request(Sword)));

        Assert.Equal(("https://cdn.example/150cdeff.7z", "Sword Main-100-2.0-200.7z", "Sword Main", "2.0", "Weapons"),
                     (ready.Url, ready.FileName, ready.Name, ready.Version, ready.Group));
    }

    [Fact]
    public async Task TheNameAndVersionAskedForNameTheFile()
    {
        PaidAccount();

        var ready = Assert.IsType<DownloadAnswer.Ready>(
            await Resolve(Request(Sword) with { Name = "Sword Page", Version = "1.0" }));

        Assert.Equal("Sword Page-100-1.0-200.7z", ready.FileName);
    }

    [Fact]
    public async Task TheGrantOfTheLinkGoesWithTheRequestForTheFile()
    {
        PaidAccount();

        await Resolve(Request(Sword) with { Grant = "key=abc&expires=99" });

        Assert.Contains(_nexus.Asked, u => u.EndsWith("download_link.json?key=abc&expires=99"));
    }

    [Fact]
    public async Task AFreeAccountIsSentToThePageOfTheFile()
    {
        FreeAccount();

        var needs = Assert.IsType<DownloadAnswer.NeedsUser>(await Resolve(Request(Sword)));

        Assert.Equal("https://www.nexusmods.com/skyrimspecialedition/mods/100?tab=files&file_id=200&nmm=1", needs.Page);
    }

    [Fact]
    public async Task ARefusedKeyIsSaidWithWhereToChangeItAndNoPageIsOpened()
    {
        _nexus.Status("/v1/games/skyrimspecialedition/mods/100/files/200/download_link.json",
            HttpStatusCode.Unauthorized);

        var refused = Assert.IsType<DownloadAnswer.Refused>(await Resolve(Request(Sword)));

        Assert.Contains("refused the API key", refused.Message);
        Assert.Contains("DOWNLOADS tab", refused.Message);
    }

    [Fact]
    public async Task ACollectionWithoutItsManifestSaysWhatIsMissing()
    {
        _nexus.Json("/v2/graphql", """
            { "data": { "collectionRevision": { "modFiles": [
              { "fileId": 200, "file": { "mod": { "modId": 100, "name": "Sword Page" } } } ] } } }
            """);

        Assert.IsType<DownloadAnswer.Expands>(
            await Resolve(Request("skyrimspecialedition/collections/abc/revisions/3")));

        Assert.Contains("choices and the install order", Assert.Single(_told));
    }

    [Fact]
    public async Task WithoutAnApiKeyNothingIsAsked()
    {
        _api.ApiKey = "";

        Assert.IsType<DownloadAnswer.Refused>(await Resolve(Request(Sword)));

        Assert.Empty(_nexus.Asked);
    }

    [Fact]
    public async Task ACollectionExpandsToItsRequiredModsInPhaseOrderWithTheirChoices()
    {
        _nexus.Json("/v2/graphql", """
            { "data": { "collectionRevision": { "modFiles": [
              { "fileId": 200, "file": { "mod": { "modId": 100, "name": "Sword Page" } } },
              { "fileId": 201, "file": { "mod": { "modId": 101, "name": "Shield Page" } } } ] } } }
            """);
        _nexus.Json("/v1/collections/abc/revisions/3/download_link.json",
            """[ { "URI": "https://cdn.example/collection.zip" } ]""");
        _nexus.Zip("/collection.zip", "collection.json", """
            { "mods": [
              { "name": "a", "version": "2.0", "phase": 1, "source": { "type": "nexus", "modId": 100, "fileId": 200 } },
              { "name": "b", "version": "1.1", "phase": 0, "source": { "type": "nexus", "modId": 101, "fileId": 201 },
                "choices": { "type": "fomod", "options": [ { "name": "S", "groups": [
                  { "name": "G", "choices": [ { "name": "O", "idx": 0 } ] } ] } ] } },
              { "name": "c", "version": "1", "optional": true, "source": { "type": "nexus", "modId": 102, "fileId": 202 } } ] }
            """);

        var expands = Assert.IsType<DownloadAnswer.Expands>(
            await Resolve(Request("skyrimspecialedition/collections/abc/revisions/3")));

        Assert.Equal(
            [("skyrimspecialedition/mods/101/files/201", "Shield Page", "1.1"), (Sword, "Sword Page", "2.0")],
            expands.Requests.Select(r => (r.Reference, r.Name, r.Version)));
        var chosen = FomodPreset.Parse(expands.Requests[0].Choices!.Data)!;
        Assert.Equal("O", chosen.Steps[0].Groups[0].Options[0].Name);
        Assert.Null(expands.Requests[1].Choices);

        PaidAccount();
        var restarted = Source();
        foreach (var source in new[] { _source, restarted })
        {
            var ready = Assert.IsType<DownloadAnswer.Ready>(
                await source.ResolveAsync(expands.Requests[1], CancellationToken.None));
            Assert.Equal("Sword Page-100-2.0-200.7z", ready.FileName);
        }
    }

    [Fact]
    public void AFileIsForTheGameOfItsDomain()
    {
        var skyrim = new ManagedGame(1, "Skyrim", IsOpen: false, NexusDomain: "skyrimspecialedition");

        Assert.True(_source.IsFor(Sword, skyrim));
        Assert.False(_source.IsFor(Sword, skyrim with { NexusDomain = "fallout4" }));
        Assert.Null(_source.IsFor(Sword, skyrim with { NexusDomain = null }));
        Assert.Null(_source.IsFor("archive/x.zip", skyrim));
    }

    [Fact]
    public void TheDomainPickedByHandCountsForTheGamesOfThatDefinition()
    {
        _api.SetDomainOverride("generic", "skyrimspecialedition");

        Assert.True(_source.IsFor(Sword, new ManagedGame(1, "Mine", IsOpen: false, DefinitionId: "generic")));
        Assert.True(_source.IsListFor("skyrimspecialedition",
            new ManagedGame(1, "Mine", IsOpen: false, DefinitionId: "generic")));
    }

    [Fact]
    public async Task ALinkGoesToAGameThatIsNotOpenByTheDomainPickedByHandForIt()
    {
        _api.SetDomainOverride("picked", "skyrimspecialedition");
        var games = new FakeGameService();
        await games.SaveGameAsync(new Game { DisplayName = "Open", GameSupportId = "other" });
        var theirs = await games.SaveGameAsync(new Game { DisplayName = "Picked", GameSupportId = "picked" });
        var host = new FakeDownloadHost { OpenGameId = 1 };
        var store = new MemoryDownloadStore();
        var supports = Substitute.For<IGameSupportService>();
        supports.GetSupportById(default).ReturnsForAnyArgs(call =>
        {
            var support = Substitute.For<IGameSupport>();
            support.GameId.Returns(call.Arg<string?>() ?? "generic");
            return support;
        });
        var service = new DownloadService(store, new UncontestedLock(), games, supports, [_source], host,
            new MockLogService(), new SystemClock(), new FileTransfer(new HttpClient()));
        service.GamesLoaded();

        await service.ReceiveLink("nxm://skyrimspecialedition/mods/100/files/200?key=k&expires=1");
        await service.WhenIdle();

        Assert.Equal(theirs, Assert.Single(service.Items).GameId);
    }

    [Fact]
    public void TheModToUpdateIsTheInstalledOneOfTheSameFileTheOpenGameFirst()
    {
        Assert.Null(_source.InstalledFolder(Sword));
        var elsewhere = Directory.CreateDirectory(Path.Combine(_dir, "Other")).FullName;
        var here = Directory.CreateDirectory(Path.Combine(_dir, "Sword")).FullName;
        var origin = new ModOrigin(NexusDownloadSource.SourceId, Sword);
        _origins.Add(elsewhere, origin, gameId: 2);
        _origins.Add(Path.Combine(_dir, "Gone"), origin);
        _origins.Add(here, origin);

        Assert.Equal(here, _source.InstalledFolder(Sword));
    }

    private NexusDownloadSource Source() => new(_api, new NexusInstalled(_origins),
        () => [new ManagedGame(1, "Open", IsOpen: true)], new SilentLogger(), _told.Add);

    private const string Hash = "0123456789abcdef0123456789abcdef";
    private const string Search = "/v1/games/skyrimspecialedition/mods/md5_search/" + Hash + ".json";
    private static readonly ManagedGame Skyrim = new(1, "Skyrim", true, "skyrimspecialedition");

    [Fact]
    public async Task RecognisesEveryFileWithTheContentAndSendsOnlyTheHash()
    {
        _nexus.Json(Search, """
            [ { "mod": { "mod_id": 100, "domain_name": "skyrimspecialedition", "name": "Sword" },
                "file_details": { "file_id": 200, "file_name": "Sword-100.7z", "md5": "0123456789ABCDEF0123456789ABCDEF" } },
              { "mod": { "mod_id": "101" }, "file_details": { "file_id": "201" }, "unknown": [1] },
              { "mod": { "mod_id": 102, "domain_name": "fallout4" }, "file_details": { "file_id": 202 } },
              { "mod": { "mod_id": 103 }, "file_details": { "file_id": 203, "md5": "ffffffffffffffffffffffffffffffff" } },
              { "mod": { "mod_id": 104 } },
              7 ]
            """);

        var found = await _source.RecogniseAsync(Hash.ToUpperInvariant(), Skyrim, default);

        Assert.Equal(
            [new RecognisedFile(Sword, "Sword-100.7z"),
             new RecognisedFile("skyrimspecialedition/mods/101/files/201", "")], found);
        Assert.Equal("https://api.nexusmods.com" + Search, Assert.Single(_nexus.Asked));
    }

    [Fact]
    public async Task AHashNexusDoesNotKnowIsNoFile() =>
        Assert.Empty(await _source.RecogniseAsync(Hash, Skyrim, default));

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task ANexusThatCannotAnswerIsSaidAndNotTakenForNoFile(HttpStatusCode status)
    {
        _nexus.Status(Search, status);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _source.RecogniseAsync(Hash, Skyrim, default));
    }

    [Theory]
    [InlineData("<html>")]
    [InlineData("""{ "message": "no" }""")]
    public async Task AnAnswerThatIsNoListIsSaidAndNotTakenForNoFile(string answer)
    {
        _nexus.Json(Search, answer);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _source.RecogniseAsync(Hash, Skyrim, default));
    }

    [Fact]
    public async Task AGameWithNoDomainOrATextThatIsNoHashIsNotSent()
    {
        Assert.Empty(await _source.RecogniseAsync(Hash, new ManagedGame(1, "Other", true), default));
        Assert.Empty(await _source.RecogniseAsync("../../users", Skyrim, default));

        Assert.Empty(_nexus.Asked);
    }

    private sealed class RecordedNexus : HttpMessageHandler
    {
        private readonly Dictionary<string, (HttpStatusCode Status, byte[] Body)> _answers = new();

        public List<string> Asked { get; } = [];

        public void Json(string path, string body) => _answers[path] = (HttpStatusCode.OK, Encoding.UTF8.GetBytes(body));

        public void Status(string path, HttpStatusCode status) => _answers[path] = (status, []);

        public void Zip(string path, string entry, string content)
        {
            var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            using (var writer = new StreamWriter(zip.CreateEntry(entry).Open()))
                writer.Write(content);
            _answers[path] = (HttpStatusCode.OK, stream.ToArray());
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!.AbsoluteUri);
            var (status, body) = _answers.GetValueOrDefault(request.RequestUri.AbsolutePath, (HttpStatusCode.NotFound, []));
            var content = new ByteArrayContent(body);
            content.Headers.ContentType = new("application/json");
            return Task.FromResult(new HttpResponseMessage(status) { Content = content });
        }
    }
}
