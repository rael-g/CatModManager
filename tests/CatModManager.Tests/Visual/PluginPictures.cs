using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using CatModManager.Core.Imports;
using CatModManager.Core.Plugins;
using CatModManager.Core.Plugins.Feed;
using CatModManager.Ui;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views;
using Microsoft.Extensions.DependencyInjection;

namespace CatModManager.Tests.Pictures;

/// <summary>
/// Draws every state of the windows of plugins into the folder <c>CMM_PICTURES</c> names, to be looked at.
/// </summary>
[Integration]
[Visual]
public sealed class PluginPictures
{
    private static readonly (int, int) Smallest = (560, 420);
    private static readonly (int, int) Usual = (780, 620);
    private static readonly (int, int) SmallestOffer = (460, 360);
    private static readonly (int, int) UsualOffer = (560, 520);

    private readonly string _folder = Environment.GetEnvironmentVariable("CMM_PICTURES") ?? "";

    [AvaloniaFact(Explicit = true)]
    public async Task EveryStateOfTheWindowsOfPlugins()
    {
        Assert.NotEqual("", _folder);
        Directory.CreateDirectory(_folder);

        foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
        {
            Application.Current!.RequestedThemeVariant = theme;
            var suffix = theme == ThemeVariant.Dark ? "" : "-light";
            await Searches(suffix);
            await Questions(suffix);
            await InstalledList(suffix);
            await Offers(suffix);
        }
        Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        await UpdatesAndImport();
    }

    private async Task UpdatesAndImport()
    {
        await using var session = await ScreenSession.OpenAsync(withContent: true);
        await ScreenSession.ShowsAsync(session.Window, ScreenFixture.SelectedMod);
        var shell = ((App)Application.Current!).Services!.GetRequiredService<MainWindowViewModel>();

        shell.PluginUpdates = 2;
        (await ScreenSession.FrameAsync(session.Window)).Save(Path.Combine(_folder, "updates-status-bar.png"));

        var window = new ImportRecipeWindow(
            shell, ((App)Application.Current!).Services!.GetRequiredService<RecipeImport>(), ImportPicture.Write(), fromDownload: true);
        await Shoot("import-find", window, [(460, 1400), (640, 1500)],
            () => ScreenSession.Texts(window).Contains("Data: tool.exe"));
    }

    private static void Catalogue(PluginWorld world)
    {
        var bethesda = world.Publish(new TestPackage("CmmPlugin.BethesdaTools"), CmmPublisher.Owner);
        bethesda.Title = Titled(bethesda.Id);
        bethesda.Description =
            "Plugin load order, loose files and launch setup for Bethesda games.";
        var nexus = world.Publish(new TestPackage("CmmPlugin.NexusMods"), CmmPublisher.Owner);
        nexus.Title = "Nexus Mods";
        nexus.Description = "Browse, download and update mods from Nexus Mods.";
        var odd = world.Publish(new TestPackage("A.Very.Long.Plugin.Id.That.Goes.On.And.On.To.See.What.Wraps"),
            "a-stranger", "another-one-with-a-long-name");
        odd.Description = string.Join(' ', Enumerable.Repeat("A long description that says a lot about very little.", 12));
        odd.Authors = "Somebody Who Writes Plugins, and Friends";
        odd.Deprecation = "Use another one.";
        odd.Vulnerable = true;
        world.NuGet.Publish("Too.New", "3.0.0", "a-stranger").Range = "[0.9.0, 0.10.0)";
        world.Publish(new TestPackage("Partly.Newer"), "a-stranger");
        world.NuGet.Publish("Partly.Newer", "2.0.0", "a-stranger").Range = "[0.9.0, 0.10.0)";
    }

    private static string Titled(string id) => id.Split('.')[^1] switch
    {
        "BethesdaTools" => "Bethesda Tools",
        "FomodInstaller" => "FOMOD Installer",
        "NexusCollections" => "Nexus Collections",
        "NexusMods" => "Nexus Mods",
        _ => "Capcom RE Engine",
    };

    private async Task Searches(string suffix)
    {
        using var world = new PluginWorld();
        Catalogue(world);
        world.Store.Install(world.Pack(new TestPackage("CmmPlugin.NexusMods")), owners: [CmmPublisher.Owner]);
        world.Start();

        var model = world.Window();
        model.Tab = PluginsViewModel.SearchTab;
        await Shoot("search-results" + suffix, new PluginsWindow(model), [Smallest, Usual], () => model.Found.All(f => f.Fit != "Checking…") && model.Found.Count > 0);
        await Shoot("search-results-all" + suffix, new PluginsWindow(Second(world)), [(780, 1100)], null);

        var held = new TaskCompletionSource();
        world.NuGet.Held = held.Task;
        model = world.Window();
        model.Tab = PluginsViewModel.SearchTab;
        await Shoot("search-searching" + suffix, new PluginsWindow(model), [Smallest], () => model.IsSearching, still: false);
        held.SetResult();
        world.NuGet.Held = Task.CompletedTask;

        model = world.Window();
        model.Tab = PluginsViewModel.SearchTab;
        model.SearchText = "nothing has this name";
        await Shoot("search-nothing" + suffix, new PluginsWindow(model), [Smallest], () => model.SearchMessage == "No plugins found.");

        world.NuGet.Offline = true;
        model = world.Window();
        model.Tab = PluginsViewModel.SearchTab;
        await Shoot("search-offline" + suffix, new PluginsWindow(model), [Smallest], () => model.SearchMessage == "Could not reach nuget.org.");
    }

    private static PluginsViewModel Second(PluginWorld world)
    {
        var model = world.Window();
        model.Tab = PluginsViewModel.SearchTab;
        return model;
    }

    private async Task Questions(string suffix)
    {
        IReadOnlyList<string> ours = [CmmPublisher.Owner];
        var several = new[] { "CmmPlugin.BethesdaTools", "CmmPlugin.FomodInstaller", "CmmPlugin.NexusCollections",
            "CmmPlugin.NexusMods", "CmmPlugin.REEngine" }
            .Select(id => new PluginQuestion.FromNuGet(id, Titled(id), "1.0.0", ours)).ToList();

        await Ask("question-one" + suffix, PluginQuestion.Published([several[0]], update: false));
        await Ask("question-several" + suffix, PluginQuestion.Published(several, update: false));
        await Ask("question-update-data" + suffix, PluginQuestion.Published(
            [new PluginQuestion.FromNuGet("Some.SaveKeeper", "Save keeper", "2.0.0", ["a-stranger"], DataTooLarge: true,
                Installed: new PluginRecord("Some.SaveKeeper", "1.0.0") { Owners = ["the-one-before"] })], update: true));
        await Ask("question-replace-file" + suffix, PluginQuestion.Published(
            [new PluginQuestion.FromNuGet("Some.SaveKeeper", "Save keeper", "2.0.0", ["a-stranger"],
                Installed: new PluginRecord("Some.SaveKeeper", "1.0.0"))], update: true));
        await Ask("question-file" + suffix, PluginQuestion.Local(
            new PluginAssemblyMetadata("Some.Plugin", "Some plugin", "1.0.0", "The CMM authors", null),
            "the file /home/someone/Downloads/a-folder-with-a-long-name/Some.Plugin.1.0.0.nupkg"));

        var owner = Host();
        _ = new PluginDialogs(owner).ConfirmUninstallAsync("Some plugin");
        await CaptureQuestion("question-uninstall" + suffix, owner);
    }

    private static Window Host()
    {
        var owner = new Window { Width = 560, Height = 420 };
        owner.Show();
        return owner;
    }

    private async Task Ask(string name, PluginQuestion question)
    {
        var owner = Host();
        _ = new PluginDialogs(owner).ConfirmInstallAsync(question);
        await CaptureQuestion(name, owner);
    }

    private async Task CaptureQuestion(string name, Window owner)
    {
        await ScreenSession.UntilAsync(() => owner.OwnedWindows.Count == 1, "the question is asked");
        var dialog = owner.OwnedWindows[0];
        (await ScreenSession.FrameAsync(dialog)).Save(Path.Combine(_folder, name + ".png"));
        dialog.Close();
        owner.Close();
    }

    private static InstalledPluginRow Row(
        string name, PluginState state, string? reason, PluginOperations operations, string warning = "",
        string note = "", string? update = null, string[]? owners = null, string contributions = "") =>
        new(new PluginListing(name, name, "1.0.0", "Somebody", state, reason, operations, owners),
            state is PluginState.Development or PluginState.NotInstalledByCmm
                ? null
                : new PluginRecord(name, "1.0.0") { Owners = owners }, contributions)
        {
            Warning = warning,
            Note = note,
            Update = update == null ? null : new FeedVersion(name, update, "", true, null, [], "", ""),
        };

    private async Task InstalledList(string suffix)
    {
        using var world = new PluginWorld();
        var model = world.Window();
        await Shoot("installed-none" + suffix, new PluginsWindow(model), [Smallest], null);

        const PluginOperations on = PluginOperations.TurnOff | PluginOperations.Uninstall;
        InstalledPluginRow[] rows =
        [
            Row("Loaded plugin", PluginState.Loaded, null, on, owners: [CmmPublisher.Owner], contributions: "1 inspector tab · 2 menu entries"),
            Row("Has an update", PluginState.Loaded, null, on, update: "1.2.0", owners: ["a-stranger"]),
            Row("Vulnerable and deprecated", PluginState.Loaded, null, on,
                warning: "Version 1.0.0 has a known vulnerability. Deprecated by its owner. Use another one.", update: "1.0.1", owners: ["a-stranger"]),
            Row("Gone", PluginState.Loaded, null, on, note: "No longer on nuget.org.", owners: ["a-stranger"]),
            Row("Just installed", PluginState.OnNextStart, null, on, owners: ["a-stranger"]),
            Row("Mounted", PluginState.AfterUnmounting, "Uninstalls, with its data", PluginOperations.None, owners: ["a-stranger"]),
            Row("Turned off", PluginState.TurnedOff, null, PluginOperations.TurnOn | PluginOperations.Uninstall),
            Row("Update that failed", PluginState.Loaded, "Version 2.0.0 did not load: Object reference not set to an instance of an object.", on),
            Row("Did not start", PluginState.NotLoaded, "Could not load file or assembly 'Some.Library, Version=1.0.0.0'.", on),
            Row("CMM died loading it", PluginState.NotLoaded, PluginStartPlan.DiedReason, on | PluginOperations.TryAgain),
            Row("Made for another SDK", PluginState.NotLoaded, "Made for SDK 0.2, this CMM has 0.3", on,
                note: "No version works with this CMM yet.", owners: ["a-stranger"]),
            Row("Files missing", PluginState.NotLoaded, "Its files are missing", on),
            Row("In development", PluginState.Development, null, PluginOperations.None),
            Row("A.Folder.Somebody.Copied.There.With.A.Very.Long.Name.Indeed", PluginState.NotInstalledByCmm, null, PluginOperations.Install),
        ];

        model = world.Window();
        var window = new PluginsWindow(model);
        await Shoot("installed-states" + suffix, window, [Smallest, Usual, (780, 1900)], () =>
        {
            if (model.Installed.Count == rows.Length) return true;
            if (model.Found.Count > 0 || model.SearchMessage.Length == 0) return false;

            model.Installed.Clear();
            foreach (var row in rows) model.Installed.Add(row);
            model.NothingInstalled = false;
            model.Changed = true;
            model.Status = "Downloading Has an update… 42%";
            return true;
        });
    }

    private async Task Offers(string suffix)
    {
        using var world = new PluginWorld();
        Catalogue(world);

        FirstRunViewModel FirstRun() => new(world.Store, world.Catalog, world.Installs, world.Log);

        var first = FirstRun();
        await Shoot("first-run" + suffix, new PluginOfferWindow(first), [SmallestOffer, UsualOffer], () => first.Rows.Count > 0);

        Directory.CreateDirectory(Path.Combine(world.Paths.BaseDataPath, "settings"));
        File.WriteAllText(Path.Combine(world.Paths.BaseDataPath, "settings", "CmmPlugin.NexusMods.json"), "{}");
        var settled = FirstRun();
        var window = new PluginOfferWindow(settled);
        await Shoot("first-run-with-settings" + suffix, window, [UsualOffer], () =>
        {
            if (settled.Rows.Count == 0) return false;
            settled.Rows[0].Ticked = true;
            return true;
        });

        world.NuGet.Offline = true;
        var offline = FirstRun();
        await Shoot("first-run-offline" + suffix, new PluginOfferWindow(offline), [SmallestOffer], () => offline.CanRetry);
        world.NuGet.Offline = false;

        world.Store.Install(world.Pack(new TestPackage("With.An.Update")), owners: ["a-stranger"]);
        world.Store.Install(world.Pack(new TestPackage("Without.One")), owners: ["a-stranger"]);
        world.Store.Install(world.Pack(new TestPackage("From.A.File")));
        world.NuGet.Publish("With.An.Update", "2.0.0", "a-stranger").Range = "[0.2.0, 0.3.0)";
        world.Start(HostVersions.OfThisApp() with { Sdk = new Version(0, 2, 0) });
        var left = new PluginStartup(world.Session, world.Store, world.Catalog, world.Log).LeftBehind();
        var behind = new LeftBehindViewModel(left, world.Store, world.Catalog, world.Installs, world.Log);
        await Shoot("left-behind" + suffix, new PluginOfferWindow(behind), [SmallestOffer, UsualOffer], () => behind.Rows.Count > 0);

        world.NuGet.Offline = true;
        var unreached = new LeftBehindViewModel(left, world.Store, world.Catalog, world.Installs, world.Log);
        await Shoot("left-behind-offline" + suffix, new PluginOfferWindow(unreached), [SmallestOffer], () => unreached.CanRetry);
    }

    private async Task Shoot(
        string name, Window window, (int Width, int Height)[] sizes, Func<bool>? ready, bool still = true)
    {
        window.Show();
        await ScreenSession.UntilAsync(() => ready?.Invoke() ?? true, $"{name} is ready");

        foreach (var (width, height) in sizes)
        {
            window.Width = width;
            window.Height = height;
            Dispatcher.UIThread.RunJobs();
            var frame = still ? await ScreenSession.FrameAsync(window) : window.CaptureRenderedFrame()!;
            frame.Save(Path.Combine(_folder, $"{name}-{width}x{height}.png"));
        }
        window.Close();
    }
}
