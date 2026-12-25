using System.Collections.Generic;
using System.Linq;
using CatModManager.Core.Plugins;

namespace CatModManager.Tests.Core.Plugins;

public class PluginListTests
{
    private static readonly PluginRecord Installed = new("A", "1.0.0") { Proven = "1.0.0" };

    private static PluginListing Only(
        PluginRecord record, string? loaded = null, SkippedPlugin? skipped = null, bool mounted = false) =>
        Assert.Single(PluginList.Of(new ListFacts(
            [record], loaded == null ? [] : [new SessionPlugin("A", loaded, false)], skipped == null ? [] : [skipped],
            [], [], mounted, (_, _) => null)));

    private static (PluginState, string?) Said(PluginListing listing) => (listing.State, listing.Reason);

    [Fact]
    public void ALoadedPluginMayBeTurnedOffAndUninstalled()
    {
        var listing = Only(Installed, loaded: "1.0.0");

        Assert.Equal((PluginState.Loaded, null), Said(listing));
        Assert.Equal(PluginOperations.TurnOff | PluginOperations.Uninstall, listing.Operations);
    }

    [Theory]
    [InlineData(false, PluginState.OnNextStart)]
    [InlineData(true, PluginState.AfterUnmounting)]
    public void WhatWasAskedSaysWhenItTakesEffect(bool mounted, PluginState when)
    {
        Assert.Equal((when, "Turns off"), Said(Only(Installed with { Off = true }, "1.0.0", mounted: mounted)));
        Assert.Equal((when, "Replaces version 1.0.0"),
            Said(Only(Installed with { Version = "2.0.0" }, "1.0.0", mounted: mounted)));
        Assert.Equal((when, "Uninstalls"),
            Said(Only(Installed with { Removal = PluginRemoval.KeepData }, "1.0.0", mounted: mounted)));
        Assert.Equal((when, null), Said(Only(Installed, mounted: mounted)));
    }

    [Fact]
    public void ATurnedOffPluginMayBeTurnedOn()
    {
        var listing = Only(Installed with { Off = true });

        Assert.Equal(PluginState.TurnedOff, listing.State);
        Assert.True(listing.Operations.HasFlag(PluginOperations.TurnOn));
    }

    [Fact]
    public void OneThatDidNotLoadSaysWhy()
    {
        var skipped = new SkippedPlugin("A", "1.0.0", PluginSkip.Failed, "Made for SDK 0.2, this CMM has 0.3", false);

        Assert.Equal((PluginState.NotLoaded, skipped.Reason), Said(Only(Installed, skipped: skipped)));
    }

    [Fact]
    public void OneCmmDiedLoadingCanBeTriedAgain()
    {
        var listing = Only(Installed with { Died = "1.0.0" });

        Assert.Equal((PluginState.NotLoaded, PluginStartPlan.DiedReason), Said(listing));
        Assert.True(listing.Operations.HasFlag(PluginOperations.TryAgain));
    }

    [Fact]
    public void AFailedUpdateIsSaidOfTheVersionThatStayed()
    {
        var back = Installed with { FailedVersion = "2.0.0", FailedReason = "broken" };

        Assert.Equal((PluginState.Loaded, "Version 2.0.0 did not load: broken"), Said(Only(back, "1.0.0")));
    }

    [Fact]
    public void FoldersCmmDidNotInstallAndPluginsInDevelopmentAreListed()
    {
        var list = PluginList.Of(new ListFacts(
            [Installed], [new SessionPlugin("A", "9.0.0", true)], [], [new DevelopmentPlugin("A", "A.dll", "s")],
            ["Stray"], false, (_, _) => null));

        Assert.Equal(
            new List<(string, PluginState, PluginOperations)>
            {
                ("A", PluginState.NotLoaded, PluginOperations.TurnOff | PluginOperations.Uninstall),
                ("A", PluginState.Development, PluginOperations.None),
                ("Stray", PluginState.NotInstalledByCmm, PluginOperations.Install),
            },
            list.Select(p => (p.Id, p.State, p.Operations)).ToList());
    }
}
