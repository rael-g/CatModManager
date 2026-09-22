using System.Collections.Generic;
using System.Linq;
using CatModManager.Capabilities;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;
using CatModManager.VirtualFileSystem;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// Deciding what becomes of what the session left behind, and turning a tree of clicks into the
/// fewest decisions that say the same thing.
/// </summary>
public class OverwriteReviewTests
{
    private static OverwriteReviewViewModel Review(params (string Path, long Size)[] files) =>
        new(files.Select(f => new AppearedFile(f.Path, f.Size)).ToList(), "/games/skyrim");

    private static AppearedFileNode Node(AppearedFileNode root, string relPath) =>
        (AppearedFileNode)relPath.Split('/')
            .Aggregate((FileTreeNode)root, (n, name) => n.Children.Single(c => c.Name == name));

    [Fact]
    public void NothingDecidedRecordsNothing()
    {
        var review = Review(("d3d11.log", 412), ("enbcache/a.bin", 4_000_000));

        Assert.Empty(review.Decisions());
    }

    [Fact]
    public void AFolderCarriesWhatIsUnderIt()
    {
        var review = Review(("enbcache/a.bin", 4_000_000), ("enbcache/deep/b.bin", 2_000_000));

        var folder = Node(review.Root, "enbcache");
        Assert.Equal(6_000_000, folder.Size);
        Assert.Equal(2, folder.FileCount);
    }

    /// <summary>
    /// A thousand files answered the same way are one decision. Recording one row per file would
    /// leave tomorrow's new file inside the folder uncovered, and the dialog would come back.
    /// </summary>
    [Fact]
    public void AnAgreeingFolderIsOneDecisionRatherThanOnePerFile()
    {
        var review = Review(("enbcache/a.bin", 1), ("enbcache/deep/b.bin", 1));

        Node(review.Root, "enbcache").Disposition = FileDisposition.Capture;

        var decision = Assert.Single(review.Decisions());
        Assert.Equal(new FileDecision("enbcache", FileDisposition.Capture), decision);
    }

    [Fact]
    public void DecidingOnAFolderDecidesForEverythingUnderIt()
    {
        var review = Review(("enbcache/deep/b.bin", 1));

        Node(review.Root, "enbcache").Disposition = FileDisposition.Ignore;

        Assert.Equal(FileDisposition.Ignore, Node(review.Root, "enbcache/deep/b.bin").Disposition);
    }

    /// <summary>
    /// The exception is the point of the tree: capture the cache, leave the scratch file inside it.
    /// The folder stops claiming an answer it no longer has.
    /// </summary>
    [Fact]
    public void OneExceptionSplitsTheFolderIntoTheRowsItNeeds()
    {
        var review = Review(("enbcache/a.bin", 2), ("enbcache/rebuild.tmp", 1));

        Node(review.Root, "enbcache").Disposition = FileDisposition.Capture;
        Node(review.Root, "enbcache/rebuild.tmp").Disposition = FileDisposition.Ignore;

        Assert.Null(Node(review.Root, "enbcache").Disposition);
        Assert.Equal(
            [
                new FileDecision("enbcache/a.bin",       FileDisposition.Capture),
                new FileDecision("enbcache/rebuild.tmp", FileDisposition.Ignore),
            ],
            review.Decisions().OrderBy(d => d.RelPath, System.StringComparer.Ordinal));
    }

    /// <summary>
    /// Rows answered one by one stay one by one. Folding them because they happen to agree would
    /// promote them into a rule over the folder — and the folder keeps files nobody has seen yet.
    /// </summary>
    [Fact]
    public void AnsweringEveryRowOfAFolderIsNotARuleOverTheFolder()
    {
        var review = Review(("enbcache/a.bin", 2), ("enbcache/rebuild.tmp", 1));

        Node(review.Root, "enbcache/a.bin").Disposition       = FileDisposition.Ignore;
        Node(review.Root, "enbcache/rebuild.tmp").Disposition = FileDisposition.Ignore;

        Assert.Null(Node(review.Root, "enbcache").Disposition);
        Assert.Equal(
            [
                new FileDecision("enbcache/a.bin",       FileDisposition.Ignore),
                new FileDecision("enbcache/rebuild.tmp", FileDisposition.Ignore),
            ],
            review.Decisions().OrderBy(d => d.RelPath, System.StringComparer.Ordinal));
    }

    /// <summary>
    /// The lone file in a chain of folders is still just that file. Its answer cannot become a rule
    /// over the game's own mod folder, where the next thing to appear would be swept up unseen.
    /// </summary>
    [Fact]
    public void AnsweringTheOnlyFileDecidesTheFileAndNotItsFolders()
    {
        var review = Review(("archive/pc/mod/modlist.txt", 378));

        Node(review.Root, "archive/pc/mod/modlist.txt").Disposition = FileDisposition.Capture;

        Assert.Equal(
            new FileDecision("archive/pc/mod/modlist.txt", FileDisposition.Capture),
            Assert.Single(review.Decisions()));
        Assert.Null(Node(review.Root, "archive").Disposition);
    }

    [Fact]
    public void ApplyToAllAnswersEveryRow()
    {
        var review = Review(("d3d11.log", 1), ("enbcache/a.bin", 2));

        review.ApplyToAll(FileDisposition.Ignore);

        Assert.Equal(
            [
                new FileDecision("d3d11.log", FileDisposition.Ignore),
                new FileDecision("enbcache",  FileDisposition.Ignore),
            ],
            review.Decisions().OrderBy(d => d.RelPath, System.StringComparer.Ordinal));
    }

    /// <summary>
    /// Answering every row at once is a statement about the rows on screen. Folding it into a single
    /// decision on the game folder would make it a standing rule over files nobody has seen — the
    /// next expansion would be captured without ever having been shown.
    /// </summary>
    [Fact]
    public void AnsweringEveryRowIsNotARuleOverTheWholeGameFolder()
    {
        var review = Review(("d3d11.log", 1), ("enbcache/a.bin", 2));

        review.ApplyToAll(FileDisposition.Ignore);

        Assert.DoesNotContain("", review.Decisions().Select(d => d.RelPath));
    }

    /// <summary>
    /// The banner claims a platform update may have happened. It says so only when the session
    /// actually saw a game file rewritten from outside — CMM reports what it observed rather than
    /// asking the user to guess.
    /// </summary>
    [Fact]
    public void TheWarningOnlyShowsWhenSomethingWasObserved()
    {
        var appeared = new List<AppearedFile> { new("d3d11.log", 1) };

        Assert.False(new OverwriteReviewViewModel(appeared, "/games/skyrim").WarnAboutRewrites);
        Assert.True(new OverwriteReviewViewModel(appeared, "/games/skyrim", rewrittenGameFiles: 3).WarnAboutRewrites);
    }

    [Fact]
    public void FoldersComeFirstAndTheBiggestLeads()
    {
        var review = Review(("d3d11.log", 9_000_000), ("small/a.bin", 1), ("big/b.bin", 100));

        Assert.Equal(["big", "small", "d3d11.log"], review.Root.Children.Select(c => c.Name));
    }
}
