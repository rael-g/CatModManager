using System.Linq;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using Xunit;

namespace CatModManager.Tests.Core.Models;

/// <summary>
/// The mapping that installs the folder the user pointed at inside an archive, built from a file
/// list, because that is all an extractor promises.
/// </summary>
public class ArchiveLayoutTests
{
    private static readonly string[] Wrapped =
    [
        @"MyMod\Data\Textures\rock.dds",
        @"MyMod\Data\thing.esp",
        @"MyMod\readme.txt",
    ];

    /// <summary>Pressing Enter on the archive as it came: every top-level entry keeps its place.</summary>
    [Fact]
    public void TheArchiveRootMapsEveryTopLevelEntryOntoItself()
    {
        var mapping = ArchiveLayout.MappingForRoot("", Wrapped);

        Assert.Equal(new[] { "MyMod" }, mapping.Select(m => m.Source));
        Assert.Equal("MyMod", Destination(mapping, "MyMod"));
    }

    /// <summary>The wrapped mod: pointing at the wrapper lifts what is inside it to the mod root.</summary>
    [Fact]
    public void PointingAtAFolderLiftsItsChildrenToTheModRoot()
    {
        var mapping = ArchiveLayout.MappingForRoot("MyMod", Wrapped);

        Assert.Equal(@"Data",       Destination(mapping, @"MyMod\Data"));
        Assert.Equal(@"readme.txt", Destination(mapping, @"MyMod\readme.txt"));
        Assert.Equal(2, mapping.Count);
    }

    /// <summary>The deeper case: MyMod\Data\Textures, where the user clicks Data.</summary>
    [Fact]
    public void ADeeperFolderWorksTheSameWay()
    {
        var mapping = ArchiveLayout.MappingForRoot(@"MyMod\Data", Wrapped);

        Assert.Equal("Textures",  Destination(mapping, @"MyMod\Data\Textures"));
        Assert.Equal("thing.esp", Destination(mapping, @"MyMod\Data\thing.esp"));
        Assert.Equal(2, mapping.Count);
    }

    /// <summary>Everything outside the chosen root is left behind — that is what choosing means.</summary>
    [Fact]
    public void EntriesOutsideTheChosenRootAreNotInstalled()
    {
        var mapping = ArchiveLayout.MappingForRoot("Main", [@"Main\a.esp", @"Optional\b.esp"]);

        Assert.Equal("a.esp", Assert.Single(mapping).Destination);
    }

    [Fact]
    public void AFolderSpelledInTwoCasesIsMappedOnceAsFirstWritten()
    {
        var mapping = ArchiveLayout.MappingForRoot("", [@"Data\a.esp", @"data\b.esp"]);

        Assert.Equal(new FileMove("Data", "Data"), Assert.Single(mapping));
    }

    private static string Destination(FileMapping mapping, string source) =>
        mapping.Single(m => m.Source == source).Destination;
}
