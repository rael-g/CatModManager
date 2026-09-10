using System.Linq;
using CatModManager.Core.Models;
using Xunit;

namespace CatModManager.Tests.Core.Models;

/// <summary>
/// Answering for a path from what was decided about it or about something containing it.
/// </summary>
public class FileDecisionSetTests
{
    [Fact]
    public void APathNobodyRuledOnHasNoAnswer()
    {
        var set = new FileDecisionSet([new FileDecision("d3d11.log", FileDisposition.Discard)]);

        Assert.Null(set.For("enbcache/cache_0f2a.bin"));
    }

    [Fact]
    public void ADecisionCoversWhatIsUnderIt()
    {
        var set = new FileDecisionSet([new FileDecision("enbcache", FileDisposition.Capture)]);

        Assert.Equal(FileDisposition.Capture, set.For("enbcache/deep/cache_0f2a.bin"));
    }

    [Fact]
    public void TheMoreSpecificDecisionWins()
    {
        var set = new FileDecisionSet([
            new FileDecision("enbcache", FileDisposition.Capture),
            new FileDecision("enbcache/rebuild.tmp", FileDisposition.Discard),
        ]);

        Assert.Equal(FileDisposition.Discard, set.For("enbcache/rebuild.tmp"));
        Assert.Equal(FileDisposition.Capture, set.For("enbcache/cache_0f2a.bin"));
    }

    /// <summary>
    /// A name that only shares a prefix with a decided folder is not inside it. Comparing text
    /// rather than path segments would hand <c>enbcache-old/</c> the answer given to
    /// <c>enbcache/</c>, and capture or delete a folder nobody was asked about.
    /// </summary>
    [Fact]
    public void ASiblingWithALongerNameIsNotADescendant()
    {
        var set = new FileDecisionSet([new FileDecision("enbcache", FileDisposition.Discard)]);

        Assert.Null(set.For("enbcache-old/cache_0f2a.bin"));
    }

    [Fact]
    public void HowThePathIsSpelledDoesNotChangeTheAnswer()
    {
        var set = new FileDecisionSet([new FileDecision("/enbcache/", FileDisposition.Capture)]);

        Assert.Equal(FileDisposition.Capture, set.For(@"enbcache\cache_0f2a.bin"));
    }

    [Fact]
    public void ThePathDecidedOnLastIsTheOneThatCounts()
    {
        var set = new FileDecisionSet([
            new FileDecision("d3d11.log", FileDisposition.Capture),
            new FileDecision("d3d11.log", FileDisposition.Discard),
        ]);

        Assert.Equal(FileDisposition.Discard, set.For("d3d11.log"));
        Assert.Single(set.All());
    }

    [Fact]
    public void NothingDecidedAnswersNothing()
    {
        Assert.Null(FileDecisionSet.Empty.For("d3d11.log"));
        Assert.Empty(FileDecisionSet.Empty.All());
    }
}
