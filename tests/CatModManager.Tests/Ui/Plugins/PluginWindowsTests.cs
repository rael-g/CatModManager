using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Plugins;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Tests.Ui.Plugins;

[Integration]
public sealed class PluginWindowsTests : IDisposable
{
    private readonly PluginWorld _world = new();

    public void Dispose() => _world.Dispose();

    private string Settings(string id) => Path.Combine(_world.Paths.BaseDataPath, "settings", id + ".json");

    [Fact]
    public async Task WhatIsFoundIsInstalledOnlyAfterAQuestionThatSaysWhoPublishesIt()
    {
        _world.Publish(new TestPackage("Some.Plugin"), "stranger");
        var window = _world.Window();
        await window.OpenAsync();
        var found = Assert.Single(window.Found);
        Assert.Equal(("Works with this CMM.", "Published by stranger", "Install"),
            (found.Fit, found.By, found.ActionLabel));

        _world.Dialogs.Accepts = false;
        await window.InstallFoundCommand.ExecuteAsync(found);

        Assert.Empty(_world.Store.All());
        Assert.False(window.Changed);

        _world.Dialogs.Accepts = true;
        await window.InstallFoundCommand.ExecuteAsync(found);

        var question = _world.Dialogs.Asked.Last();
        Assert.Equal("Install Some.Plugin?", question.Title);
        Assert.Equal(["Version 1.0.0, from nuget.org", "Published by stranger"], question.Plugins.Single().Lines);
        Assert.Equal("Some.Plugin", Assert.Single(_world.Store.All()).Id);
        Assert.True(window.Changed);
        Assert.False(Assert.Single(window.Found).CanInstall);
        Assert.Equal("On the next start", Assert.Single(window.Installed).State);
    }

    [Fact]
    public async Task OnlyTheOwnerSaysSomethingIsOursAndNotItsId()
    {
        _world.Publish(new TestPackage("CmmPlugin.Impostor"), "stranger");
        _world.Publish(new TestPackage("Anything"), CmmPublisher.Owner);
        var window = _world.Window();

        await window.OpenAsync();

        Assert.Equal(["By the CMM authors", "Published by stranger"], window.Found.Select(f => f.By));
    }

    [Fact]
    public async Task TheInstalledListSaysWhatNuGetKnowsAndOffersTheUpdate()
    {
        var old = _world.Publish(new TestPackage("Some.Plugin"), "stranger");
        var gone = _world.Publish(new TestPackage("Gone.Plugin"), "stranger");
        var window = _world.Window();
        await window.OpenAsync();
        foreach (var found in window.Found.ToList()) await window.InstallFoundCommand.ExecuteAsync(found);
        old.Vulnerable = true;
        gone.Listed = false;
        _world.Publish(new TestPackage("Some.Plugin", "1.1.0"), "stranger");
        _world.Start();
        window = _world.Window();

        await window.OpenAsync();

        var rows = window.Installed.ToDictionary(r => r.Id);
        Assert.Equal("Version 1.0.0 has a known vulnerability.", rows["Some.Plugin"].Warning);
        Assert.Equal("Update to 1.1.0", rows["Some.Plugin"].UpdateLabel);
        Assert.Equal("No longer on nuget.org.", rows["Gone.Plugin"].Note);
        Assert.False(rows["Gone.Plugin"].CanUpdate);

        await window.UpdateCommand.ExecuteAsync(rows["Some.Plugin"]);

        Assert.Equal("Update Some.Plugin title?", _world.Dialogs.Asked.Last().Title);
        Assert.Equal("1.1.0", _world.Store.All().Single(r => r.Id == "Some.Plugin").Version);
    }

    [Fact]
    public async Task WithNoNetworkTheInstalledOnesAreListedAndItSaysSo()
    {
        InstallFromNuGet("Some.Plugin", "stranger");
        _world.NuGet.Offline = true;
        var window = _world.Window();

        await window.OpenAsync();

        Assert.Equal("Could not reach nuget.org.", window.SearchMessage);
        Assert.Equal("Could not reach nuget.org.", window.Status);
        Assert.Equal("Could not reach nuget.org.", window.Footer);
        window.Tab = PluginsViewModel.SearchTab;
        Assert.Equal("", window.Footer);
        Assert.Equal("Some.Plugin title", Assert.Single(window.Installed).Name);
    }

    [Fact]
    public async Task AFileIsAskedAboutWithItsAuthorAsAClaim()
    {
        _world.Dialogs.Package = _world.Pack(new TestPackage("Some.Plugin"));

        await _world.Window().InstallFileCommand.ExecuteAsync(null);

        var lines = Assert.Single(_world.Dialogs.Asked).Plugins.Single().Lines;
        Assert.Equal("Some.Plugin", lines[0]);
        Assert.Contains("the file ", lines[1]);
        Assert.Equal("It says its author is \"Somebody\". Nothing checks that.", lines[2]);
        Assert.Null(Assert.Single(_world.Store.All()).Owners);
    }

    [Theory]
    [InlineData(false, PluginRemoval.KeepData)]
    [InlineData(true, PluginRemoval.DeleteData)]
    public async Task UninstallingDeletesTheDataOnlyWhenAsked(bool deleteData, PluginRemoval removal)
    {
        _world.Store.Install(_world.Pack(new TestPackage("Some.Plugin")));
        _world.Dialogs.DeletesData = deleteData;
        var window = _world.Window();
        window.Refresh();

        await window.UninstallCommand.ExecuteAsync(window.Installed.Single());

        Assert.Equal(removal, _world.Store.All().Single().Removal);
    }

    [Fact]
    public async Task FindOpensOnTheSearchForThatIdAlone()
    {
        _world.Publish(new TestPackage("Some.Plugin"), "stranger");
        _world.Publish(new TestPackage("Some.Plugin.More"), "stranger");
        var window = _world.Window();

        await window.FindAsync("Some.Plugin");

        Assert.Equal(PluginsViewModel.SearchTab, window.Tab);
        Assert.Equal("Some.Plugin", Assert.Single(window.Found).Id);

        await window.FindAsync("Nobody.Has.It");

        Assert.Equal("nuget.org has no plugin with the id Nobody.Has.It.", window.SearchMessage);
    }

    private FirstRunViewModel FirstRun() =>
        new(_world.Store, _world.Catalog, _world.Installs, _world.Log) { Dialogs = _world.Dialogs };

    [Fact]
    public async Task TheFirstRunOffersOursThoseWithSettingsFirstAndNeverSaveManager()
    {
        foreach (var id in new[] { "CmmPlugin.Alpha", "CmmPlugin.Beta", "CmmPlugin.SaveManager" })
            _world.Publish(new TestPackage(id), CmmPublisher.Owner);
        _world.Publish(new TestPackage("CmmPlugin.Foreign"), "stranger");
        Directory.CreateDirectory(Path.GetDirectoryName(Settings("x"))!);
        File.WriteAllText(Settings("CmmPlugin.Beta"), "{}");
        var window = FirstRun();

        await window.LoadAsync();

        Assert.Equal(["CmmPlugin.Beta", "CmmPlugin.Alpha"], window.Rows.Select(r => r.Id));
        Assert.DoesNotContain(window.Rows, r => r.Ticked);
        Assert.False(window.AcceptCommand.CanExecute(null));

        foreach (var row in window.Rows) row.Ticked = true;
        var done = false;
        window.Done += () => done = true;
        await window.AcceptCommand.ExecuteAsync(null);

        Assert.Equal("Install 2 plugins?", Assert.Single(_world.Dialogs.Asked).Title);
        Assert.Equal(2, _world.Store.All().Count);
        Assert.True(done);
        Assert.False(_world.Store.OwesFirstRun);
    }

    [Fact]
    public async Task ClosingTheFirstRunSettlesItOnlyOnceOursWereShown()
    {
        _world.Publish(new TestPackage("CmmPlugin.Alpha"), CmmPublisher.Owner);
        _world.NuGet.Offline = true;
        var window = FirstRun();
        await window.LoadAsync();

        Assert.Equal(("Could not reach nuget.org.", true, "Close"), (window.Message, window.CanRetry, window.DismissLabel));
        window.WindowClosed();
        Assert.True(_world.Store.OwesFirstRun);

        _world.NuGet.Offline = false;
        await window.LoadCommand.ExecuteAsync(null);
        Assert.Equal("Not now", window.DismissLabel);
        window.WindowClosed();
        Assert.False(_world.Store.OwesFirstRun);
    }

    [Fact]
    public async Task AFirstRunWithNothingToOfferIsStillOwed()
    {
        var window = FirstRun();

        await window.LoadAsync();
        window.WindowClosed();

        Assert.Equal(("nuget.org has no plugin for this CMM yet.", "Close"), (window.Message, window.DismissLabel));
        Assert.True(_world.Store.OwesFirstRun);
    }

    private void InstallFromNuGet(string id, params string[] owners) =>
        _world.Store.Install(_world.Pack(new TestPackage(id)), owners: owners);

    private bool Asked(string id) =>
        _world.NuGet.Requests.Any(r => r.RequestUri!.AbsoluteUri.Contains(id, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public async Task OneInstalledFromAFileIsNeverLookedUp()
    {
        _world.Store.Install(_world.Pack(new TestPackage("From.File")));
        _world.NuGet.Publish("From.File", "2.0.0", "stranger");
        var window = _world.Window();
        window.SearchText = "nothing matches this";

        await window.OpenAsync();
        var updates = await new PluginStartup(_world.Session, _world.Store, _world.Catalog, _world.Log)
            .CountUpdatesAsync(TestContext.Current.CancellationToken);

        Assert.False(Assert.Single(window.Installed).CanUpdate);
        Assert.Equal(0, updates);
        Assert.False(Asked("From.File"));
    }

    [Fact]
    public async Task TheSearchPutsTheOneOfNuGetInPlaceOfAFileSayingSo()
    {
        _world.Store.Install(_world.Pack(new TestPackage("From.File")));
        _world.Publish(new TestPackage("From.File", "0.5.0"), "stranger");
        var window = _world.Window();
        await window.OpenAsync();
        var found = Assert.Single(window.Found);
        Assert.Equal(("Replace", "Version 1.0.0 is installed from a file. 0.5.0 of nuget.org can take its place."),
            (found.ActionLabel, found.Fit));

        await window.InstallFoundCommand.ExecuteAsync(found);

        var question = _world.Dialogs.Asked.Single();
        Assert.Equal("Replace From.File?", question.Title);
        Assert.Contains("The installed one came from a file.", question.Plugins.Single().Lines);
        Assert.Equal(["stranger"], _world.Store.All().Single().Owners);
    }

    [Fact]
    public async Task AnUpdateSaysWhenThePublisherIsNotTheOneItWasInstalledFrom()
    {
        InstallFromNuGet("Some.Plugin", "first-owner");
        _world.Publish(new TestPackage("Some.Plugin", "1.1.0"), "another-owner");
        var window = _world.Window();
        await window.OpenAsync();

        await window.UpdateCommand.ExecuteAsync(window.Installed.Single());

        Assert.Contains("The installed one was published by first-owner.",
            _world.Dialogs.Asked.Single().Plugins.Single().Lines);
    }

    [Fact]
    public async Task ATitleIsShownAsTheNameWithTheIdBeneath()
    {
        _world.Publish(new TestPackage("CmmPlugin.BethesdaTools"), CmmPublisher.Owner).Title = "Bethesda Tools";
        var window = _world.Window();
        await window.OpenAsync();
        var found = Assert.Single(window.Found);
        var first = FirstRun();
        await first.LoadAsync();
        var offered = Assert.Single(first.Rows);

        await window.InstallFoundCommand.ExecuteAsync(found);

        Assert.Equal(("Bethesda Tools", "CmmPlugin.BethesdaTools"), (found.Name, found.IdBeneath));
        Assert.Equal(("Bethesda Tools", "CmmPlugin.BethesdaTools"), (offered.Name, offered.IdBeneath));
        var question = _world.Dialogs.Asked.Single();
        Assert.Equal("Install Bethesda Tools?", question.Title);
        Assert.Equal("CmmPlugin.BethesdaTools", question.Plugins.Single().Lines[0]);
    }

    private static HostVersions Later() =>
        HostVersions.OfThisApp() with { Sdk = new Version(0, 2, 0) };

    [Fact]
    public async Task WhatANewSdkLeftBehindIsNamedOnceAndUpdatedTogether()
    {
        InstallFromNuGet("With.Update", "stranger");
        InstallFromNuGet("Without.Update", "stranger");
        _world.NuGet.Publish("With.Update", "2.0.0", "stranger").Range = "[0.2.0, 0.3.0)";
        _world.Store.Install(_world.Pack(new TestPackage("From.File")));
        _world.NuGet.Publish("From.File", "2.0.0", "stranger").Range = "[0.2.0, 0.3.0)";
        _world.Start(Later());
        var startup = new PluginStartup(_world.Session, _world.Store, _world.Catalog, _world.Log);

        var left = startup.LeftBehind();
        var window = new LeftBehindViewModel(left, _world.Store, _world.Catalog, _world.Installs, _world.Log)
        {
            Dialogs = _world.Dialogs,
        };
        await window.LoadAsync();

        Assert.Equal(["From.File title", "With.Update title", "Without.Update title"], window.Rows.Select(r => r.Name));
        Assert.Equal("Made for SDK 0.1, this CMM has 0.2. A version for this CMM has to come from where it was "
                     + "obtained.", window.Rows[0].Detail);
        Assert.Equal("Made for SDK 0.1, this CMM has 0.2. Version 2.0.0 works.", window.Rows[1].Detail);
        Assert.Equal("Made for SDK 0.1, this CMM has 0.2. No version on nuget.org works with this CMM yet.",
            window.Rows[2].Detail);
        Assert.False(Asked("From.File"));
        Assert.Empty(startup.LeftBehind());
        Assert.True(window.AcceptCommand.CanExecute(null));
    }

    [Fact]
    public async Task TheStartCountsUpdatesAndInstallsNothing()
    {
        InstallFromNuGet("Some.Plugin", "stranger");
        _world.NuGet.Publish("Some.Plugin", "1.5.0", "stranger");
        var startup = new PluginStartup(_world.Session, _world.Store, _world.Catalog, _world.Log);

        Assert.Equal(1, await startup.CountUpdatesAsync(CancellationToken.None));

        Assert.Equal("1.0.0", _world.Store.All().Single().Version);
        Assert.False(startup.OwesFirstRun(alone: true, noPlugins: false));
    }
}
