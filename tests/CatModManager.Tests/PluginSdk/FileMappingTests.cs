using System.Linq;
using CatModManager.PluginSdk;
using Xunit;

namespace CatModManager.Tests.PluginSdk;

/// <summary>
/// The mapping an install copies. Its order is the promise: two moves may want the same destination,
/// and the one added later is the one the user sees afterwards.
/// </summary>
public class FileMappingTests
{
    [Fact]
    public void MovesComeBackInTheOrderTheyWereAdded()
    {
        var mapping = new FileMapping();
        mapping.Add("Third", "c");
        mapping.Add("First", "a");
        mapping.Add("Second", "b");

        Assert.Equal(["Third", "First", "Second"], mapping.Select(m => m.Source));
    }

    [Fact]
    public void TwoSourcesMayShareADestinationAndBothSurvive()
    {
        var mapping = new FileMapping();
        mapping.Add("Main/", "");
        mapping.Add("Addon/", "");

        Assert.Equal(2, mapping.Count);
        Assert.Equal("Addon/", mapping[^1].Source);
    }

    [Fact]
    public void OneSourceMayGoToSeveralDestinations()
    {
        var mapping = new FileMapping();
        mapping.Add("Data", "Data");
        mapping.Add("data", "Elsewhere");

        Assert.Equal(["Data", "Elsewhere"], mapping.Select(m => m.Destination));
    }

    [Fact]
    public void TheSameMoveAgainIsKeptOnceAtTheLaterPosition()
    {
        var mapping = new FileMapping([new FileMove("a", "x"), new FileMove("b", "x")]);
        mapping.Add("A", "X");

        Assert.Equal(["b", "A"], mapping.Select(m => m.Source));
    }

    [Fact]
    public void AddRangeAppendsWithoutDisturbingWhatIsAlreadyThere()
    {
        var mapping = new FileMapping([new FileMove("Main/", "")]);
        mapping.AddRange([new FileMove("Main/", ""), new FileMove("Addon/", "")]);

        Assert.Equal(["Main/", "Addon/"], mapping.Select(m => m.Source));
    }
}
