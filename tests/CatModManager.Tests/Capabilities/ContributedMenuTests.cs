using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using CatModManager.Capabilities;
using Xunit;

namespace CatModManager.Tests.Capabilities;

public class ContributedMenuTests
{
    private static MenuEntry Entry(string label, string section) =>
        new(label, () => true, () => Task.FromResult<string?>(null)) { Section = section };

    private static string[] Shown(ItemsControl menu) =>
        menu.Items.Select(i => i is MenuItem item ? (string)item.Header! : "-").ToArray();

    private static void Fill(ItemsControl menu, params MenuEntry[] entries) =>
        ContributedMenu.Fill(menu, entries, _ => { }, (_, _) => { });

    [AvaloniaFact]
    public void AnEntryJoinsItsSectionEvenWhenItArrivesLast()
    {
        var menu = new MenuItem();

        Fill(menu, Entry("Open", "open"), Entry("Enable", "state"), Entry("Open Page", "open"));

        Assert.Equal(["Open", "Open Page", "-", "Enable"], Shown(menu));
    }

    [AvaloniaFact]
    public void ASubmenuShowsItsEntriesAndIsGreyedOutWithNone()
    {
        var menu = new MenuItem();

        Fill(menu, MenuEntry.Submenu("Full", () => [Entry("A", "")]), MenuEntry.Submenu("Empty", () => []));

        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(["A"], Shown(items[0]));
        Assert.True(items[0].IsEnabled);
        Assert.False(items[1].IsEnabled);
    }

    [AvaloniaFact]
    public void TwoSourcesShareAMenuWithoutDisturbingEachOther()
    {
        var menu = new MenuItem();
        void From(string source, MenuEntry entry) =>
            ContributedMenu.Fill(menu, [entry], _ => { }, (_, _) => { }, source);

        From("one", Entry("A", ""));
        From("two", Entry("B", ""));
        From("one", Entry("A2", ""));

        Assert.Equal(["A2", "-", "B"], Shown(menu));
    }

    [AvaloniaFact]
    public void ButtonsLeaveOutWhatCannotBeUsed()
    {
        var panel = new StackPanel();
        var off   = new MenuEntry("Off", () => false, () => Task.FromResult<string?>(null));

        ContributedButtons.Fill(panel, [Entry("On", "a"), off], _ => { }, (_, _) => { });

        var row = Assert.IsType<WrapPanel>(Assert.Single(panel.Children));
        Assert.Equal("On", Assert.IsType<Button>(Assert.Single(row.Children)).Content);
    }

    [AvaloniaFact]
    public void FillingAgainReplacesWhatWasContributedAndKeepsTheRest()
    {
        var menu = new MenuItem();
        menu.Items.Add(new MenuItem { Header = "Own" });

        Fill(menu, Entry("A", "a"), Entry("B", "b"));
        Fill(menu, Entry("C", "c"));

        Assert.Equal(["Own", "-", "C"], Shown(menu));
    }
}
