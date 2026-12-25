using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.Core.Plugins;

namespace CatModManager.Tests.Core.Plugins;

public class PluginStartPlanTests
{
    private static readonly PluginRecord Installed = new("A", "1.0.0");
    private static readonly PluginRecord Proven = Installed with { Proven = "1.0.0" };
    private static readonly PluginRecord Updating = Proven with { Version = "2.0.0" };
    private static readonly DevelopmentPlugin Developed = new("A", "/build/A.dll", "stamp");

    private static PluginStartPlan Plan(
        PluginRecord[] records, Dictionary<string, string>? mounted = null, bool somethingMounted = false,
        Dictionary<string, string>? loading = null, DevelopmentPlugin[]? development = null,
        bool noPlugins = false, string[]? missing = null, string[]? copies = null) =>
        PluginStartPlan.Of(new StartFacts(
            records, somethingMounted || mounted != null, mounted, loading ?? [], development ?? [],
            (_, version) => missing?.Contains(version) != true, noPlugins, copies ?? []));

    private static PluginStartPlan Plan(PluginRecord record) => Plan([record]);

    private static Type[] Changes(PluginStartPlan plan) => plan.Changes.Select(c => c.GetType()).ToArray();

    private static (string Version, PluginSkip? Skip) Only(PluginStartPlan plan)
    {
        var decision = Assert.Single(plan.Plugins);
        return (decision.Version, decision.Skip);
    }

    [Fact]
    public void AnInstalledPluginLoads()
    {
        var plan = Plan(Installed);

        Assert.Equal(("1.0.0", null), Only(plan));
        Assert.Equal([typeof(PruneVersions)], Changes(plan));
    }

    [Fact]
    public void AnUpdateCopiesTheDataBeforeItRuns()
    {
        var plan = Plan(Updating);

        Assert.Equal(("2.0.0", null), Only(plan));
        Assert.Equal([typeof(PruneVersions), typeof(CopyPluginData)], Changes(plan));
        Assert.Equal(["2.0.0", "1.0.0"], ((PruneVersions)plan.Changes[0]).Keep);
    }

    [Fact]
    public void OnlyACopyOfAnUpdateUnderWayOrAPutBackIsKept()
    {
        Assert.Contains(new DropPluginCopy("A"), Plan([Proven], copies: ["A"]).Changes);
        Assert.Contains(new DropPluginCopy("Gone"), Plan([], copies: ["Gone"]).Changes);
        Assert.DoesNotContain(new DropPluginCopy("A"), Plan([Updating], copies: ["A"]).Changes);
        Assert.DoesNotContain(new DropPluginCopy("A"), Plan([Proven with { PutBack = true }], copies: ["A"]).Changes);
        Assert.Empty(Plan([], somethingMounted: true, copies: ["Gone"]).Changes);
    }

    [Fact]
    public void AFailedUpdateIsPutBackAndTheOldVersionLoads()
    {
        var plan = Plan(Updating with { PutBack = true, FailedVersion = "2.0.0" });

        Assert.Equal(("1.0.0", null), Only(plan));
        Assert.Equal([typeof(PutDataBack), typeof(PruneVersions)], Changes(plan));
        Assert.Equal(["1.0.0"], ((PruneVersions)plan.Changes[1]).Keep);
    }

    [Fact]
    public void AVersionInstalledAfterTheOneThatFailedStaysAndHasTheDataCopiedAgain()
    {
        var plan = Plan(Updating with { Version = "3.0.0", PutBack = true, FailedVersion = "2.0.0" });

        Assert.Equal(("3.0.0", null), Only(plan));
        Assert.Equal([typeof(PutDataBack), typeof(PruneVersions), typeof(CopyPluginData)], Changes(plan));
    }

    [Fact]
    public void AnUninstalledPluginIsRemovedAndDoesNotLoad()
    {
        var plan = Plan(Proven with { Removal = PluginRemoval.DeleteData });

        Assert.Empty(plan.Plugins);
        Assert.Equal([typeof(RemovePlugin)], Changes(plan));
    }

    [Fact]
    public void ATurnedOffPluginDoesNotLoadNorCopy()
    {
        var plan = Plan(Updating with { Off = true });

        Assert.Equal(("2.0.0", PluginSkip.TurnedOff), Only(plan));
        Assert.DoesNotContain(typeof(CopyPluginData), Changes(plan));
    }

    [Fact]
    public void WithSomethingMountedNothingChangesAndWhatWasMountedLoads()
    {
        var changed = Updating with { Off = true, Removal = PluginRemoval.KeepData };

        var plan = Plan([changed], mounted: new() { ["A"] = "1.0.0" });

        Assert.Equal(("1.0.0", null), Only(plan));
        Assert.Empty(plan.Changes);
    }

    [Fact]
    public void APluginInstalledSinceTheMountWaits()
    {
        var plan = Plan([Installed], mounted: []);

        Assert.Equal(PluginSkip.WaitsForUnmount, Only(plan).Skip);
    }

    [Fact]
    public void AnUpdateDoesNotRunWhenWhatWasMountedIsNotKnown()
    {
        var plan = Plan([Updating], somethingMounted: true);

        Assert.Equal(PluginSkip.WaitsForUnmount, Only(plan).Skip);
        Assert.Empty(plan.Changes);
    }

    [Fact]
    public void APluginCmmDiedLoadingIsSkipped()
    {
        var plan = Plan([Installed], loading: new() { ["A"] = "1.0.0" });

        Assert.Equal(("1.0.0", PluginSkip.Died), Only(plan));
        Assert.Equal("1.0.0", ((ForgetLoading)plan.Changes[0]).Record!.Died);
    }

    [Fact]
    public void DyingWhileLoadingAnUpdateIsItsFailure()
    {
        var plan = Plan([Updating], loading: new() { ["A"] = "2.0.0" });

        Assert.Equal(("1.0.0", null), Only(plan));
        Assert.Equal([typeof(ForgetLoading), typeof(PutDataBack), typeof(PruneVersions)], Changes(plan));
    }

    [Fact]
    public void AnotherVersionThanTheOneDiedOnLoads()
    {
        Assert.Null(Only(Plan(Installed with { Version = "2.0.0", Died = "1.0.0" })).Skip);
    }

    [Fact]
    public void NoPluginsLoadsNoneAndStillUninstalls()
    {
        var plan = Plan([Updating, new PluginRecord("B", "1.0.0") { Removal = PluginRemoval.KeepData }], noPlugins: true);

        Assert.Equal(PluginSkip.NoPlugins, Only(plan).Skip);
        Assert.Equal([typeof(PruneVersions), typeof(RemovePlugin)], Changes(plan));
    }

    [Fact]
    public void AVersionWithoutFilesIsSaid()
    {
        Assert.Equal(PluginSkip.FilesMissing, Only(Plan([Installed], missing: ["1.0.0"])).Skip);
    }

    [Fact]
    public void TheOneInDevelopmentWinsOverTheInstalledOne()
    {
        var plan = Plan([Updating], development: [Developed]);

        Assert.Collection(plan.Plugins,
            installed => Assert.Equal(PluginSkip.ReplacedByDevelopment, installed.Skip),
            developed => Assert.Equal((null, Developed), (developed.Skip, developed.Development!)));
        Assert.DoesNotContain(typeof(CopyPluginData), Changes(plan));
    }

    [Theory]
    [InlineData("stamp", PluginSkip.Died)]
    [InlineData("built before", null)]
    public void OneInDevelopmentCmmDiedLoadingIsSkippedUntilBuiltAgain(string marked, PluginSkip? skip)
    {
        var plan = Plan([], loading: new() { ["A"] = marked }, development: [Developed]);

        Assert.Equal(skip, Assert.Single(plan.Plugins).Skip);
        Assert.Equal(skip == null ? 1 : 0, plan.Changes.Count);
    }
}
