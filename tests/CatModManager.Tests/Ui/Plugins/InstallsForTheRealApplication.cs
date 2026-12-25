using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Plugins;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using CatModManager.Ui;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace CatModManager.Tests.Ui.Plugins;

/// <summary>
/// What eng/app.sh runs to serve packages as nuget.org would, and to install them from there into the data
/// folder of the application it starts.
/// </summary>
[Integration]
public class InstallsForTheRealApplication
{
    private const string Packages = "CMM_PACKAGES";
    private const string FeedFolder = "CMM_FEED_FOLDER";
    private const string DataFolder = "CMM_INSTALL_DATA";
    private const string SomebodyElses = "SamplePlugin";

    private static string Required(string variable)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        Assert.False(string.IsNullOrWhiteSpace(value), $"{variable} is not set.");
        return value!;
    }

    [Fact(Explicit = true)]
    public void TheNamedPackagesAreWrittenAsAFeed()
    {
        var index = new Uri(Required(NuGetOfThisApp.Variable));
        var nuget = new FakeNuGet { Root = new Uri(index, "/") };
        foreach (var package in Required(Packages).Split(Path.PathSeparator))
            nuget.PublishFile(package,
                Path.GetFileName(package).StartsWith("CmmPlugin.") ? CmmPublisher.Owner : "somebody");

        nuget.Write(Required(FeedFolder));
    }

    /// <summary>Through the services of the application and what its windows are made of.</summary>
    [Fact(Explicit = true)]
    public async Task OursAreInstalledByTheFirstRunAndTheOtherBySearch()
    {
        Environment.SetEnvironmentVariable(CatPathService.DataHomeVariable, Required(DataFolder));
        Required(NuGetOfThisApp.Variable);
        var services = new ServiceCollection();
        App.ConfigureServices(services);
        await using var app = services.BuildServiceProvider();
        var dialogs = new FakeDialogs();

        var first = ActivatorUtilities.CreateInstance<FirstRunViewModel>(app);
        first.Dialogs = dialogs;
        await first.LoadAsync();
        Assert.Equal("", first.Message);
        foreach (var row in first.Rows) row.Ticked = true;
        var done = false;
        first.Done += () => done = true;
        await first.AcceptCommand.ExecuteAsync(null);
        Assert.True(done, first.Message);

        using var search = ActivatorUtilities.CreateInstance<PluginsViewModel>(app);
        search.Dialogs = dialogs;
        await search.FindAsync(SomebodyElses);
        await search.InstallFoundCommand.ExecuteAsync(Assert.Single(search.Found));
        Assert.Equal("", search.Status);

        Assert.Equal(Required(Packages).Split(Path.PathSeparator).Length,
            app.GetRequiredService<PluginStore>().All().Count);
        SqliteConnection.ClearAllPools();
    }
}
