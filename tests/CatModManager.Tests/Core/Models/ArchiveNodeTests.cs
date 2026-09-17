using System.Linq;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using Xunit;

namespace CatModManager.Tests.Core.Models;

/// <summary>
/// The folder tree the install dialog shows, and the mapping that installs the folder the user
/// pointed at. Built from a file list, because that is all an extractor promises.
/// </summary>
public class ArchiveNodeTests
{
    private static readonly string[] Wrapped =
    [
        @"MyMod\Data\Textures\rock.dds",
        @"MyMod\Data\thing.esp",
        @"MyMod\readme.txt",
    ];

    [Fact]
    public void FoldersComeFromThePathsOfTheFiles()
    {
        var root = ArchiveNode.Build(Wrapped);

        var myMod = Assert.Single(root.Children);
        Assert.Equal("MyMod", myMod.Name);
        Assert.Equal(1, myMod.FileCount);
        Assert.Equal(3, myMod.TotalFileCount);

        var data = Assert.Single(myMod.Children);
        Assert.Equal(@"MyMod\Data", data.Path);
        Assert.Equal(1, data.FileCount);
        Assert.Equal(2, data.TotalFileCount);
    }

    [Fact]
    public void ForwardSlashesAreTheSameTree()
    {
        var root = ArchiveNode.Build(["MyMod/Data/thing.esp"]);

        Assert.Equal(@"MyMod\Data", root.Children.Single().Children.Single().Path);
    }

    /// <summary>Pressing Enter on the archive as it came: every top-level entry keeps its place.</summary>
    [Fact]
    public void TheArchiveRootMapsEveryTopLevelEntryOntoItself()
    {
        var mapping = ArchiveNode.MappingForRoot("", Wrapped);

        Assert.Equal(new[] { "MyMod" }, mapping.Select(m => m.Source));
        Assert.Equal("MyMod", Destination(mapping, "MyMod"));
    }

    /// <summary>The wrapped mod: pointing at the wrapper lifts what is inside it to the mod root.</summary>
    [Fact]
    public void PointingAtAFolderLiftsItsChildrenToTheModRoot()
    {
        var mapping = ArchiveNode.MappingForRoot("MyMod", Wrapped);

        Assert.Equal(@"Data",       Destination(mapping, @"MyMod\Data"));
        Assert.Equal(@"readme.txt", Destination(mapping, @"MyMod\readme.txt"));
        Assert.Equal(2, mapping.Count);
    }

    /// <summary>The deeper case: MyMod\Data\Textures, where the user clicks Data.</summary>
    [Fact]
    public void ADeeperFolderWorksTheSameWay()
    {
        var mapping = ArchiveNode.MappingForRoot(@"MyMod\Data", Wrapped);

        Assert.Equal("Textures",  Destination(mapping, @"MyMod\Data\Textures"));
        Assert.Equal("thing.esp", Destination(mapping, @"MyMod\Data\thing.esp"));
        Assert.Equal(2, mapping.Count);
    }

    /// <summary>Everything outside the chosen root is left behind — that is what choosing means.</summary>
    [Fact]
    public void EntriesOutsideTheChosenRootAreNotInstalled()
    {
        var mapping = ArchiveNode.MappingForRoot("Main", [@"Main\a.esp", @"Optional\b.esp"]);

        Assert.Equal("a.esp", Assert.Single(mapping).Destination);
    }

    private static string Destination(FileMapping mapping, string source) =>
        mapping.Single(m => m.Source == source).Destination;
}
