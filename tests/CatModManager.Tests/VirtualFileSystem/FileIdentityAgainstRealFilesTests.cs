using System;
using System.IO;
using System.Threading;
using CatModManager.Tests.Support;
using CatModManager.VirtualFileSystem;
using Xunit;

namespace CatModManager.Tests.VirtualFileSystem;

/// <summary>
/// The answer the whole deployment guarantee rests on, asked of a real filesystem.
///
/// Every other test of adoption and of the replacement guard overrides <c>IsSameFile</c>, because
/// the rules are what they are testing. That leaves the one part that is platform work — reading an
/// inode through a struct whose layout has to be right — covered by nothing. A wrong offset does not
/// throw: it returns a plausible, wrong identity, and the driver then adopts a file that is not its
/// own. That is worse than not adopting at all, so it is worth one test that touches real files.
/// </summary>
[Integration]
public class FileIdentityAgainstRealFilesTests : IDisposable
{
    private readonly string _dir;

    public FileIdentityAgainstRealFilesTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "CMM_Identity_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string Write(string name, string content = "x")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void AFileIsItself()
    {
        var path = Write("a.esp");

        Assert.NotNull(FileFacts.Identity(path));
        Assert.Equal(FileFacts.Identity(path), FileFacts.Identity(path));
    }

    /// <summary>
    /// The positive answer the driver acts on: a leftover link from a session that never unmounted
    /// is adopted rather than filed away as the player's original.
    /// </summary>
    [Fact]
    public void AHardLinkSharesTheIdentityOfWhatItLinksTo()
    {
        var source = Write("mod.esp");
        var link   = Path.Combine(_dir, "deployed.esp");

        new HardlinkDriver(new NullHardlinkStateStore()).DeployFile(source, link, "deployed.esp");

        Assert.Equal(FileFacts.Identity(source), FileFacts.Identity(link));
    }

    /// <summary>
    /// The negative answer, and the more dangerous one to get wrong: two files with identical
    /// contents, size and name length are still two files.
    /// </summary>
    [Fact]
    public void TwoFilesWithTheSameContentsAreStillTwoFiles()
    {
        var a = Write("a.esp", "identical");
        var b = Write("b.esp", "identical");

        Assert.NotEqual(FileFacts.Identity(a), FileFacts.Identity(b));
    }

    /// <summary>
    /// What the replacement guard reads: a name that now holds a different file than it did. This is
    /// a platform update overwriting our link, and it is the whole reason identity is recorded.
    /// </summary>
    [Fact]
    public void ReplacingAFileChangesWhatItsNameIdentifies()
    {
        var path   = Write("d3d11.dll", "ours");
        var before = FileFacts.Identity(path);

        var replacement = Write("incoming.tmp", "theirs");
        File.Move(replacement, path, overwrite: true);

        Assert.NotEqual(before, FileFacts.Identity(path));
    }

    /// <summary>
    /// Null means "cannot tell", and the caller must never read it as a match. Two unknowns matching
    /// would make every missing file look like every other missing file.
    /// </summary>
    [Fact]
    public void WhatIsNotThereCannotBeIdentified()
    {
        Assert.Null(FileFacts.Identity(Path.Combine(_dir, "never-existed")));
    }

    [Fact]
    public void ADirectoryIsNotConfusedWithAFileOfTheSameName()
    {
        var file = Write("thing");
        var dir  = Path.Combine(_dir, "thing.d");
        Directory.CreateDirectory(dir);

        Assert.NotEqual(FileFacts.Identity(file), FileFacts.Identity(dir));
    }

    /// <summary>
    /// The stamp the mount start is compared against. A file that arrives later must not read as
    /// older than the moment the session began.
    /// </summary>
    [Fact]
    public void AFileThatArrivesAfterTheClockWasReadIsNewerThanIt()
    {
        var clock = FileFacts.ClockOf(_dir);
        Thread.Sleep(20);

        var arrived = FileFacts.ChangedAtUtc(Write("late.log"));

        Assert.NotNull(arrived);
        Assert.True(arrived >= clock, $"file stamped {arrived:O}, clock read {clock:O}");
    }

    /// <summary>
    /// Extraction routinely backdates write times, so the driver asks for the inode change time,
    /// which userspace cannot set at all.
    /// </summary>
    [Fact]
    public void ABackdatedWriteTimeDoesNotBackdateTheFile()
    {
        var before = FileFacts.ClockOf(_dir);

        var path = Write("extracted.esp");
        File.SetLastWriteTimeUtc(path, new DateTime(1999, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.True(FileFacts.ChangedAtUtc(path) >= before);
    }
}
