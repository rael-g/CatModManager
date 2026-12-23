using System.Linq;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// The LOG tab keeps every line and shows the ones the filter lets through. The filter has to
/// reach backwards: a failure is looked at after it happened, and a filter that only applied to the
/// next line would make reproducing the problem the price of reading about it.
/// </summary>
public class LogTabFilterTests
{
    private static LogTabViewModel Tab() => new(Substitute.For<IModManagerState>());

    private static LogTabViewModel TabWith(params LogLine[] entries)
    {
        var tab = Tab();
        foreach (var entry in entries) tab.Add(entry);
        return tab;
    }

    private static LogLine Info(string text)  => new(text, IsError: false);
    private static LogLine Error(string text) => new(text, IsError: true);

    private static string[] Shown(LogTabViewModel tab) => tab.Displayed.Select(e => e.Text).ToArray();

    [Fact]
    public void EverythingIsShownUntilTheLevelIsRaised()
    {
        var tab = TabWith(Info("mounted"), Error("could not mount"));

        Assert.Equal(["mounted", "could not mount"], Shown(tab));
    }

    [Fact]
    public void RaisingTheLevelHidesTheLinesThatAlreadyWentBy()
    {
        var tab = TabWith(Info("mounted"), Error("could not mount"), Info("unmounted"));

        tab.ShowOnlyErrors = true;

        Assert.Equal(["could not mount"], Shown(tab));
    }

    [Fact]
    public void LoweringTheLevelBringsThemBack()
    {
        var tab = TabWith(Info("mounted"), Error("could not mount"));

        tab.ShowOnlyErrors = true;
        tab.ShowOnlyErrors = false;

        Assert.Equal(["mounted", "could not mount"], Shown(tab));
    }

    [Fact]
    public void ALineArrivingBelowTheLevelIsKeptButNotShown()
    {
        var tab = TabWith(Error("could not mount"));
        tab.ShowOnlyErrors = true;

        tab.Add(Info("mounted"));

        Assert.Equal(["could not mount"], Shown(tab));
        Assert.Equal(2, tab.Entries.Count);
    }

    /// <summary>
    /// The level is a property of the entry, not a word in it: a mod, a path or a profile called
    /// "ERROR" would otherwise be read as a failure.
    /// </summary>
    [Fact]
    public void ALineIsClassifiedByItsLevelAndNotByItsText()
    {
        var tab = TabWith(Info("Installed 'ERROR 404 Loading Screens'"));

        tab.ShowOnlyErrors = true;

        Assert.Empty(tab.Displayed);
    }

    [Fact]
    public void ClearingEmptiesBothTheBufferAndTheView()
    {
        var tab = TabWith(Info("mounted"), Error("could not mount"));

        tab.Clear();

        Assert.Empty(tab.Entries);
        Assert.Empty(tab.Displayed);
    }

    /// <summary>
    /// The buffer is capped, and the view is a projection of it — dropping the oldest line must not
    /// leave the view showing a line the buffer no longer has.
    /// </summary>
    [Fact]
    public void TheViewFollowsTheBufferWhenTheOldestLinesAreDropped()
    {
        var tab = Tab();
        for (int i = 0; i < 2100; i++) tab.Add(i % 2 == 0 ? Info($"line {i}") : Error($"line {i}"));

        Assert.Equal(2000, tab.Entries.Count);
        Assert.Equal(tab.Entries.Count, tab.Displayed.Count);
        Assert.Equal(tab.Entries[0].Text, tab.Displayed[0].Text);
    }
}
