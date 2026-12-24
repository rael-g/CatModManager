using System;
using System.Collections.Generic;
using System.Linq;
using CmmPlugin.BethesdaTools.Services;
using Xunit;

namespace CatModManager.Tests.Plugins.BethesdaTools;

public class PluginOrderTests
{
    private static List<PluginState> Order(string names) => names.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Select(n => new PluginState(n.TrimStart('-'), !n.StartsWith('-'))).ToList();

    private static string Text(IEnumerable<PluginState> order) =>
        string.Join(' ', order.Select(p => (p.Enabled ? "" : "-") + p.Name));

    [Theory]
    [InlineData("a x b", "b a", "b x a")]
    [InlineData("a b", "-b a", "-b a")]
    [InlineData("a b", "", "a b")]
    [InlineData("", "b -a", "b -a")]
    [InlineData("a b", "c d", "a b")]
    [InlineData("a b", "a n b", "a n b")]
    [InlineData("a b", "n a b", "n a b")]
    [InlineData("x a b", "n b a", "x n b a")]
    [InlineData("a -x b", "b a", "b -x a")]
    public void ReadingBackAStarredFile(string order, string file, string expected) =>
        Assert.Equal(expected, Text(PluginOrder.ReadBack(Order(order), Order(file), true, ["a", "b", "x"])));

    [Theory]
    [InlineData("a b c", "c a", "c -b a")]
    [InlineData("a -b c", "a b c", "a b c")]
    [InlineData("a b gone", "a", "a -b gone")]
    [InlineData("a b", "", "a b")]
    public void ReadingBackAFileOfEnabledPluginsOnly(string order, string file, string expected) =>
        Assert.Equal(expected, Text(PluginOrder.ReadBack(Order(order), Order(file), false, ["a", "b", "c"])));

    [Theory]
    [InlineData("a b", "h a b", "h a b")]
    [InlineData("b a", "h a b", "h b a")]
    [InlineData("b a", "a h b", "b a h")]
    [InlineData("b", "a h b", "h b")]
    [InlineData("", "a -h", "-h")]
    [InlineData("a b", "a h k b", "a h k b")]
    public void KeepingWhatNoModProvidesPutsItByItsNeighbours(string written, string file, string expected) =>
        Assert.Equal(expected, Text(PluginOrder.Keep(
            Order(written), Order(file), new HashSet<string>(["h", "k"], StringComparer.OrdinalIgnoreCase))));

    [Fact]
    public void MergingKeepsWhatIsNotInstalledAndPlacesNewMastersAfterTheMasters()
    {
        var installed = new HashSet<string>(["new.esm", "z.esp", "a.esp"], StringComparer.OrdinalIgnoreCase);

        var merged = PluginOrder.Merge(Order("old.esm -gone.esp A.esp"), installed);

        Assert.Equal("old.esm new.esm -gone.esp A.esp z.esp", Text(merged));
    }

    [Fact]
    public void ArrangingTheInstalledOnesLeavesTheOthersInTheirPlaces() =>
        Assert.Equal("c gone -a", Text(PluginOrder.Arrange(Order("a gone c"), Order("c -a"))));
}
