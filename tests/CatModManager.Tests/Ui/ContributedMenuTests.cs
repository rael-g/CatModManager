using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CatModManager.PluginSdk;
using CatModManager.Ui;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CatModManager.Tests.Ui;

/// <summary>
/// A contributed entry is a menu entry like any other: it lands inside the menu it named, or opens
/// one of its own. What it must never be is a "Plugins" drawer where everything a plugin does goes
/// to be looked for.
///
/// Each test names a menu of its own: the registry lives in the application's container and outlives
/// a single test, so a shared name would have one test reading another's entries.
/// </summary>
public class ContributedMenuTests
{
    [AvaloniaFact]
    public void AnEntryLandsInTheMenuItNamed()
    {
        var host = Host();
        host.RegisterMenuAction(new StubMenuAction("Game", "Do The Thing"));

        var menu = ShowWindowWith();
        var game = TopLevel(menu, "Game");

        Assert.Contains("Do The Thing", Labels(game));

        // Behind a separator, so where ours end is visible rather than guessed at.
        int separator = game.Items.OfType<Control>().ToList().FindLastIndex(i => i is Separator);
        int entry     = game.Items.OfType<Control>().ToList()
                            .FindIndex(i => i is MenuItem m && (m.Header as string) == "Do The Thing");
        Assert.True(separator < entry, "The contributed entry runs on from ours with nothing between them.");
    }

    [AvaloniaFact]
    public void AnUnknownMenuNameOpensAMenuOfItsOwn()
    {
        var host = Host();
        host.RegisterMenuAction(new StubMenuAction("Saves", "Back Up Saves Now"));

        var menu = ShowWindowWith();

        var saves = TopLevel(menu, "Saves");
        Assert.Equal(["Back Up Saves Now"], Labels(saves));
    }

    [AvaloniaFact]
    public void EntriesAppearInTheOrderTheyAskedFor_NotTheOrderTheyRegistered()
    {
        var host = Host();
        host.RegisterMenuAction(new StubMenuAction("Ordering", "Third",  Order: 30));
        host.RegisterMenuAction(new StubMenuAction("Ordering", "First",  Order: 10));
        host.RegisterMenuAction(new StubMenuAction("Ordering", "Second", Order: 20));

        var menu = ShowWindowWith();

        Assert.Equal(["First", "Second", "Third"], Labels(TopLevel(menu, "Ordering")));
    }

    /// <summary>
    /// Whether an entry can be used is asked as the menu opens. Read at build time it would answer
    /// for startup, when no game is open and nothing a plugin offers is ready yet.
    /// </summary>
    [AvaloniaFact]
    public void WhetherItIsUsableIsAskedWhenTheMenuOpens()
    {
        var host   = Host();
        var action = new StubMenuAction("Usable", "Back Up Saves Now") { Enabled = false };
        host.RegisterMenuAction(action);

        var menu  = ShowWindowWith();
        var saves = TopLevel(menu, "Usable");
        var entry = saves.Items.OfType<MenuItem>().Single();

        // Enabled is where a fresh MenuItem starts, so the first open has to be the one that turns
        // it off — otherwise this passes without the question ever being asked.
        saves.Open();
        Dispatcher.UIThread.RunJobs();
        Assert.False(entry.IsEnabled);

        action.Enabled = true;
        saves.Close();
        saves.Open();
        Dispatcher.UIThread.RunJobs();
        Assert.True(entry.IsEnabled);
    }

    private static UiExtensionHost Host() =>
        ((App)Application.Current!).Services!.GetRequiredService<UiExtensionHost>();

    private static Menu ShowWindowWith()
    {
        var window = new MainWindow
        {
            DataContext = ((App)Application.Current!).Services!.GetRequiredService<MainWindowViewModel>()
        };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        return window.FindControl<Menu>("TopMenu")!;
    }

    private static MenuItem TopLevel(Menu menu, string header)
    {
        var item = menu.Items.OfType<MenuItem>()
            .FirstOrDefault(m => (m.Header as string)?.Replace("_", "") == header);

        Assert.True(item != null, $"No '{header}' menu. There are: "
            + string.Join(", ", menu.Items.OfType<MenuItem>().Select(m => m.Header)));
        return item!;
    }

    private static string[] Labels(MenuItem menu) =>
        menu.Items.OfType<MenuItem>().Select(m => (m.Header as string) ?? "").ToArray();

    private sealed record StubMenuAction(string Menu, string Label, int Order = 0) : IMenuAction
    {
        public bool Enabled { get; set; } = true;
        public bool IsEnabled => Enabled;
        public Task ExecuteAsync() => Task.CompletedTask;
    }
}
