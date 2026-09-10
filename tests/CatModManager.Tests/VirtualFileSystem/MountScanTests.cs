using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.VirtualFileSystem;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.VirtualFileSystem;

/// <summary>
/// What the session left in the game folder.
///
/// The scan exists to be read, not acted on. Whether an <c>enbcache/</c> is worth keeping and a
/// <c>d3d11.log</c> is worth deleting is not something evidence CMM can gather answers — so the
/// only thing measured here is that the list is right, and that nothing on it moved.
/// </summary>
[Integration]
public class MountScanTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CMM_Scan_" + Guid.NewGuid().ToString("N"));

    public MountScanTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    /// <summary>
    /// The clock the scan compares against has to be the clock the files are stamped by. Linux
    /// stamps inodes from a coarse clock that trails the one .NET reads, so a file created just
    /// after <see cref="DateTime.UtcNow"/> was sampled comes out a millisecond older than it — and
    /// a file that appeared in the first moments of a session would be filed as having been there
    /// all along, silently and for good.
    /// </summary>
    [Fact]
    public void TheClockIsTheOneTheFilesAreStampedBy()
    {
        Write("before.bin", "x");
        var mountStart = FileFacts.ClockOf(_dir);
        Write("after.bin", "x");

        Assert.True(FileFacts.ChangedAtUtc(Path.Combine(_dir, "before.bin")) <= mountStart);
        Assert.True(FileFacts.ChangedAtUtc(Path.Combine(_dir, "after.bin"))  >= mountStart);
    }

    /// <summary>The probe that reads the clock does not stay in the folder it read it from.</summary>
    [Fact]
    public void ReadingTheClockLeavesNothingBehind()
    {
        FileFacts.ClockOf(_dir);

        Assert.Empty(Directory.GetFileSystemEntries(_dir));
    }

    [Fact]
    public void WhatWasThereBeforeTheMountIsNotWhatAppearedDuringIt()
    {
        Write("game.esm", "shipped with the game");
        var mountStart = ClockPastEverythingHere();

        Write("d3d11.log", "chatter");
        Write(Path.Combine("enbcache", "cache_0f2a.bin"), "cache");

        var found = MountScan.Since(_dir, mountStart, new HashSet<string>());

        Assert.Equal(
            ["d3d11.log", Path.Combine("enbcache", "cache_0f2a.bin")],
            found.Select(f => f.RelPath).OrderBy(p => p, StringComparer.Ordinal));
    }

    /// <summary>
    /// The links CMM deployed arrived during the mount like everything else, and reporting them
    /// would drown the handful of files that are the point in a list of the entire load order.
    /// </summary>
    [Fact]
    public void WhatCmmDeployedIsNotReportedBackToIt()
    {
        var mountStart = FileFacts.ClockOf(_dir);

        Write("mod.esp", "deployed by CMM");
        Write("d3d11.log", "chatter");

        var ours = new HashSet<string> { Path.Combine(_dir, "mod.esp") };
        var found = MountScan.Since(_dir, mountStart, ours);

        Assert.Equal("d3d11.log", Assert.Single(found).RelPath);
    }

    [Fact]
    public void TheScanDoesNotTouchWhatItFinds()
    {
        var mountStart = FileFacts.ClockOf(_dir);
        Write("d3d11.log", "chatter");

        MountScan.Since(_dir, mountStart, new HashSet<string>());

        Assert.Equal("chatter", File.ReadAllText(Path.Combine(_dir, "d3d11.log")));
    }

    /// <summary>
    /// A cache folder is thousands of files and one fact. The summary is what makes the log readable
    /// at all, and it leads with size because that is what decides whether the folder matters.
    /// </summary>
    [Fact]
    public void TheSummaryIsOneLinePerDirectoryLargestFirst()
    {
        var found = new List<AppearedFile>
        {
            new("d3d11.log", 412),
            new(Path.Combine("enbcache", "a.bin"), 4_000_000),
            new(Path.Combine("enbcache", "b.bin"), 2_000_000),
        };

        var lines = MountScan.Summarize(found).ToList();

        Assert.Equal(2, lines.Count);
        Assert.StartsWith("enbcache", lines[0]);
        Assert.Contains("2 file(s)", lines[0]);
        Assert.StartsWith(".", lines[1]);
    }

    [Fact]
    public void ADirectoryBeyondTheLimitIsCountedRatherThanListed()
    {
        var found = Enumerable.Range(0, 12)
            .Select(i => new AppearedFile(Path.Combine("dir" + i, "f.bin"), 12 - i))
            .ToList();

        var lines = MountScan.Summarize(found, directories: 10).ToList();

        Assert.Equal(11, lines.Count);
        Assert.Equal("and 2 more director(ies)", lines[^1]);
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    /// <summary>
    /// A mount instant the files written so far are strictly older than.
    ///
    /// Inode timestamps come from a clock that ticks, and everything written inside one tick carries
    /// the same stamp. The scan counts a tie as having appeared — a file it cannot place is one it
    /// reports rather than one it hides — so a test about telling before from after has to step over
    /// the tick where there is no before and after.
    /// </summary>
    private DateTime ClockPastEverythingHere()
    {
        var newest = Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories)
                              .Select(FileFacts.ChangedAtUtc)
                              .Max() ?? DateTime.MinValue;

        DateTime now;
        while ((now = FileFacts.ClockOf(_dir)) <= newest) System.Threading.Thread.Sleep(1);
        return now;
    }

    private void Write(string relPath, string content)
    {
        var full = Path.Combine(_dir, relPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }
}
