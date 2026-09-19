using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Capabilities;
using CatModManager.Core.Models;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// The Files tab answers "what is in this mod" and "which of it actually reaches the game" on the
/// same rows, because the second question is about the first one's files.
/// </summary>
[Integration]
public class ModFileOverridesTests : IDisposable
{
    private readonly string _dir;
    private readonly Mod    _mod;

    public ModFileOverridesTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "CMM_Overrides_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_dir, "meshes", "armor"));
        File.WriteAllText(Path.Combine(_dir, "meshes", "armor", "steel.nif"), "x");
        File.WriteAllText(Path.Combine(_dir, "meshes", "armor", "iron.nif"),  "x");
        File.WriteAllText(Path.Combine(_dir, "readme.txt"), "x");

        _mod = new Mod("Armour Replacer", _dir, 0);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static ModFileNode Node(ModFileNode root, string relPath) =>
        (ModFileNode)relPath.Split('/')
            .Aggregate((FileTreeNode)root, (n, name) => n.Children.Single(c => c.Name == name));

    private ModFileNode Marked(params ModConflictInfo[] conflicts)
    {
        var root = ModFileNode.Of(_mod);
        root.Mark(conflicts);
        return root;
    }

    /// <summary>
    /// The report spells paths the way the mount does. The tree splits them on either separator, so
    /// a report keyed with backslashes has to land on nodes keyed without them.
    /// </summary>
    [Fact]
    public void AFileAnotherModCoversNamesTheModThatTakesIt()
    {
        var root = Marked(new ModConflictInfo(@"meshes\armor\steel.nif", "Better Armours", ConflictType.Loses));

        var steel = Node(root, "meshes/armor/steel.nif");

        Assert.True(steel.IsLost);
        Assert.Equal("Better Armours", steel.LosesTo);
        Assert.Contains("lost to Better Armours", steel.Details);
    }

    /// <summary>Winning is worth saying too: it is how the user sees what this mod is replacing.</summary>
    [Fact]
    public void AFileThisModCoversNamesWhatItCovers()
    {
        var root = Marked(new ModConflictInfo(@"meshes\armor\steel.nif", "Vanilla Fixes", ConflictType.Wins));

        var steel = Node(root, "meshes/armor/steel.nif");

        Assert.False(steel.IsLost);
        Assert.Contains("overrides Vanilla Fixes", steel.Details);
    }

    /// <summary>
    /// A folder collapsed over a hundred files still has to say that something under it is lost —
    /// otherwise the mark is only visible to someone who already expanded the right branch.
    /// </summary>
    [Fact]
    public void AFolderCountsWhatIsLostBeneathIt()
    {
        var root = Marked(
            new ModConflictInfo(@"meshes\armor\steel.nif", "Better Armours", ConflictType.Loses),
            new ModConflictInfo(@"meshes\armor\iron.nif",  "Better Armours", ConflictType.Loses),
            new ModConflictInfo(@"readme.txt",             "Doc Pack",       ConflictType.Wins));

        Assert.Equal(2, Node(root, "meshes").LostCount);
        Assert.Equal(2, root.LostCount);
        Assert.Contains("2 lost", Node(root, "meshes/armor").Details);
    }

    /// <summary>A file nobody disputes reads exactly as it did before any of this existed.</summary>
    [Fact]
    public void AnUndisputedFileSaysNothingAboutOverrides()
    {
        var details = Node(Marked(), "readme.txt").Details;

        Assert.DoesNotContain("overrid", details, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("lost",    details, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Marking replaces the previous answer instead of adding to it. The same tree is marked again
    /// whenever the report is recomputed, and a file that stopped losing has to stop saying so.
    /// </summary>
    [Fact]
    public void MarkingAgainReplacesWhatWasThere()
    {
        var root = ModFileNode.Of(_mod);

        root.Mark([new ModConflictInfo(@"readme.txt", "Doc Pack", ConflictType.Loses)]);
        root.Mark([]);

        Assert.False(Node(root, "readme.txt").IsLost);
        Assert.Equal(0, root.LostCount);
    }
}
