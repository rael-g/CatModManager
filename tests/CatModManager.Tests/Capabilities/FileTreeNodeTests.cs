using System.Linq;
using CatModManager.Capabilities;
using Xunit;

namespace CatModManager.Tests.Capabilities;

/// <summary>
/// The shape every file tree on screen is built from. Flat paths in, because a list of files is all
/// an archive, a scan or an extractor ever promises.
/// </summary>
public class FileTreeNodeTests
{
    private static readonly (string, long)[] Wrapped =
    [
        (@"MyMod\Data\Textures\rock.dds", 300),
        (@"MyMod\Data\thing.esp", 20),
        (@"MyMod\readme.txt", 2),
    ];

    private static FileTreeNode Tree(params (string Path, long Size)[] entries) =>
        FileTreeNode.Build(entries, "root", (relPath, name) => new FileTreeNode(relPath, name));

    private static FileTreeNode Child(FileTreeNode node, string name) =>
        node.Children.Single(c => c.Name == name);

    [Fact]
    public void FoldersComeFromThePathsOfTheFiles()
    {
        var myMod = Assert.Single(Tree(Wrapped).Children);

        Assert.Equal("MyMod", myMod.Name);
        Assert.Equal(3, myMod.FileCount);
        Assert.Equal("MyMod/Data", Child(myMod, "Data").RelPath);
    }

    [Fact]
    public void ForwardSlashesAreTheSameTree()
    {
        Assert.Equal("MyMod/Data", Child(Child(Tree(("MyMod/Data/thing.esp", 1)), "MyMod"), "Data").RelPath);
    }

    /// <summary>A folder's weight is everything below it, which is what the user is really choosing.</summary>
    [Fact]
    public void AFolderCarriesTheTotalOfWhatIsUnderIt()
    {
        var data = Child(Child(Tree(Wrapped), "MyMod"), "Data");

        Assert.Equal(320, data.Size);
        Assert.Equal(2, data.FileCount);
    }

    /// <summary>
    /// A folder is what a path made a folder, not what happens to have children. Deriving it from
    /// the child count would call an empty folder a file, which is visible and wrong.
    /// </summary>
    [Fact]
    public void AFolderWithNothingInItIsStillAFolder()
    {
        var tree = Tree(("MyMod/readme.txt", 1));

        Assert.True(Child(tree, "MyMod").IsDirectory);
        Assert.False(Child(Child(tree, "MyMod"), "readme.txt").IsDirectory);
    }

    [Fact]
    public void FoldersComeFirstAndTheBiggestLeads()
    {
        var tree = Tree(("loose.log", 9_000), ("small/a.bin", 1), ("big/b.bin", 100));

        Assert.Equal(["big", "small", "loose.log"], tree.Children.Select(c => c.Name));
    }
}
