using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Plugins.Feed;
using CatModManager.Tests.Support;

namespace CatModManager.Tests.Core.Plugins.Feed;

public class PluginFeedTests
{
    private readonly FakeNuGet _nuget = new();
    private static CancellationToken Now => TestContext.Current.CancellationToken;

    private static HttpResponseMessage To(string address) =>
        new(HttpStatusCode.Found) { Headers = { Location = new Uri(address) } };

    private async Task<string> Failure(Func<Task> work) =>
        (await Assert.ThrowsAsync<PluginFeedException>(work)).Message;

    [Fact]
    public async Task OnlyTheServiceIndexIsKnownBeforehandAndNothingOfTheUserIsSent()
    {
        _nuget.Publish("Some.Plugin", "1.0.0");

        await _nuget.Feed().SearchAsync("some", 0, 20, Now);

        Assert.Equal(_nuget.Index, _nuget.Requests[0].RequestUri);
        Assert.Contains("packageType=CmmPlugin", _nuget.Requests[1].RequestUri!.Query);
        Assert.All(_nuget.Requests, request =>
        {
            var header = Assert.Single(request.Headers);
            Assert.Equal(("User-Agent", "CatModManager/9.9.9"), (header.Key, string.Join(" ", header.Value)));
        });
    }

    [Fact]
    public async Task TheSearchTellsWhoPublishesAndWhoIsClaimed()
    {
        var published = _nuget.Publish("Some.Plugin", "1.2.0", "owner-one", "owner-two");
        published.Authors = "A claim";

        var found = Assert.Single((await _nuget.Feed().SearchAsync("", 0, 20, Now)).Plugins);

        Assert.Equal(("Some.Plugin", "1.2.0", 1234L), (found.Id, found.Version, found.Downloads));
        Assert.Equal(["owner-one", "owner-two"], found.Owners);
        Assert.Equal(["A claim"], found.Authors);
    }

    [Fact]
    public async Task APluginIsFoundByItsExactIdOnly()
    {
        _nuget.Publish("Some.Plugin.More", "1.0.0");

        Assert.Null(await _nuget.Feed().FindAsync("Some.Plugin", Now));
        Assert.NotNull(await _nuget.Feed().FindAsync("some.plugin.more", Now));
    }

    [Fact]
    public async Task VersionsSayWhatTheyNeedAndWhatIsKnownAgainstThem()
    {
        var one = _nuget.Publish("Some.Plugin", "1.0.0");
        one.Vulnerable = true;
        one.Deprecation = "Old";
        _nuget.Publish("Some.Plugin", "2.0.0").Listed = false;

        var versions = (await _nuget.Feed().VersionsAsync("Some.Plugin", Now))!;

        Assert.Equal(["1.0.0", "2.0.0"], versions.Select(v => v.Version));
        Assert.Equal(("[0.1.0, 0.2.0)", true, "Old", 1),
            (versions[0].SdkRange, versions[0].Listed, versions[0].Deprecation, versions[0].Vulnerabilities.Count));
        Assert.False(versions[1].Listed);
        Assert.Null(await _nuget.Feed().VersionsAsync("Unknown", Now));
    }

    [Fact]
    public async Task WithNoNetworkItSaysSo()
    {
        _nuget.Offline = true;

        Assert.Equal("Could not reach nuget.org.", await Failure(() => _nuget.Feed().SearchAsync("", 0, 20, Now)));
    }

    [Theory]
    [InlineData("http://nuget.test/v3/index.json")]
    [InlineData("http://localhost/index.json")]
    [InlineData("file:///etc/passwd")]
    public async Task ARedirectAwayFromHttpsIsNotFollowed(string where)
    {
        _nuget.Instead = address => address == _nuget.Index ? To(where) : null;

        Assert.Contains("only follows https", await Failure(() => _nuget.Feed().SearchAsync("", 0, 20, Now)));
        Assert.Single(_nuget.Requests);
    }

    [Fact]
    public async Task PlainHttpIsFollowedOnlyToThisComputerAndOnlyWhenAsked()
    {
        var local = new FakeNuGet { Root = new Uri("http://127.0.0.1:1234/") };
        var away = new FakeNuGet { Root = new Uri("http://nuget.test/") };

        await local.Feed(loopbackHttp: true).SearchAsync("", 0, 20, Now);
        await Failure(() => local.Feed().SearchAsync("", 0, 20, Now));
        await Failure(() => away.Feed(loopbackHttp: true).SearchAsync("", 0, 20, Now));

        Assert.Empty(away.Requests);
    }

    [Fact]
    public async Task ARedirectThatStaysOnHttpsIsFollowed()
    {
        _nuget.Publish("Some.Plugin", "1.0.0");
        _nuget.Instead = address => address == _nuget.Index ? To("https://elsewhere.test/index.json") : null;
        var elsewhere = _nuget.Instead;
        _nuget.Instead = address => address.Host == "elsewhere.test"
            ? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"resources":[{"@id":"https://nuget.test/query","@type":"SearchQueryService/3.5.0"}]}"""),
            }
            : elsewhere(address);

        Assert.Single((await _nuget.Feed().SearchAsync("", 0, 20, Now)).Plugins);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("{}")]
    [InlineData("""{"resources":"no"}""")]
    public async Task AnAnswerThatMakesNoSenseIsSaidToBeSo(string answer)
    {
        _nuget.Instead = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer) };

        Assert.Contains("does not understand", await Failure(() => _nuget.Feed().SearchAsync("", 0, 20, Now)));
    }
}
