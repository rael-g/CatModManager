using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.Core.Plugins;
using CatModManager.Core.Plugins.Feed;

namespace CatModManager.Tests.Core.Plugins.Feed;

public class VersionChoiceTests
{
    private static readonly HostVersions Host = new(new Version(0, 2, 1), new Dictionary<string, Version>());

    private const string Fits = "[0.2.0, 0.3.0)";
    private const string Later = "[0.3.0, 0.4.0)";

    private static FeedVersion V(string version, string range = Fits, bool listed = true) =>
        new("P", version, range, listed, null, [], "", "");

    private static (string? Best, string? Newer) Choose(string? installed, params FeedVersion[] versions)
    {
        var choice = VersionChoice.Of(versions, Host, installed);
        return (choice.Best?.Version, choice.Newer);
    }

    [Theory]
    [InlineData("99999999999.0.0")]
    [InlineData("1.99999999999.0")]
    [InlineData("1.0.99999999999")]
    [InlineData("1.0.0.99999999999")]
    public void ANumberNoVersionHoldsMakesNoVersion(string version) =>
        Assert.Null(PluginPackage.Normalized(version));

    [Fact]
    public void TheNewestThatWorksIsChosenAndItIsSaidWhenThereIsANewerOne()
    {
        Assert.Equal(("1.1.0", null), Choose(null, V("1.0.0"), V("1.1.0")));
        Assert.Equal(("1.1.0", "2.0.0"), Choose(null, V("1.1.0"), V("2.0.0", Later)));
        Assert.Equal(("1.0.0", null), Choose(null, V("1.0.0"), V("1.1.0", listed: false)));
    }

    [Fact]
    public void PrereleasesAreChosenOnlyWithNoStableOneThatWorksOrOneInstalled()
    {
        Assert.Equal(("1.0.0", null), Choose(null, V("1.0.0"), V("1.1.0-beta")));
        Assert.Equal(("1.1.0-beta", null), Choose(null, V("1.0.0", Later), V("1.1.0-beta")));
        Assert.Equal(("1.1.0-beta.10", null), Choose("1.0.0-alpha", V("1.0.0"), V("1.1.0-beta.10"), V("1.1.0-beta.2")));
    }

    [Theory]
    [InlineData("[0.3.0, 0.4.0)", "Made for SDK 0.3, this CMM has 0.2")]
    [InlineData("[0.1.0, 0.2.0)", "Made for SDK 0.1, this CMM has 0.2")]
    [InlineData("[0.2.2, 0.3.0)", "Made for SDK 0.2.2, this CMM has 0.2.1")]
    [InlineData("0.1.0", "Made for SDK 0.1, this CMM has 0.2")]
    [InlineData("", "It does not say which SDK it works with")]
    public void WhenNoneWorksItSaysWhy(string range, string why)
    {
        var choice = VersionChoice.Of([V("1.0.0", range)], Host, null);

        Assert.Null(choice.Best);
        Assert.Equal(why, choice.Why);
    }

    [Theory]
    [InlineData("[0.2.0, )")]
    [InlineData("[0.2.1]")]
    [InlineData("0.2.0")]
    public void ARangeThatHoldsTheSdkWorks(string range) => Assert.Equal("1.0.0", Choose(null, V("1.0.0", range)).Best);

    [Fact]
    public void VersionsAreInTheOrderOfSemanticVersioning()
    {
        string[] ordered = ["1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0", "1.0.0.1", "1.2.0"];

        Assert.Equal(ordered, ordered.Reverse().Order(PluginVersions.Order));
    }
}
