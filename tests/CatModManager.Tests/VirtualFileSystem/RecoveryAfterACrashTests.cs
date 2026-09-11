using System;
using System.IO;
using System.Linq;
using System.Threading;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using CatModManager.VirtualFileSystem;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.VirtualFileSystem;

/// <summary>
/// A session that never unmounted is the one that left the most behind, and until now it was the one
/// nobody asked about: recovery took the links out and walked away, so everything the tools wrote
/// during that session stayed in the game folder, unasked, forever.
///
/// Recovering one mount point at a time is what fixes it. A stored entry knows its own destination
/// but names no folder to walk and no instant to compare against; a mount point has both.
/// </summary>
[Integration]
public class RecoveryAfterACrashTests : IDisposable
{
    private readonly string _dir;
    private readonly string _data;
    private readonly string _mods;

    private readonly MemoryHardlinkStateStore _store = new();
    private readonly MockLogService           _log   = new();

    public RecoveryAfterACrashTests()
    {
        _dir  = Path.Combine(Path.GetTempPath(), "CMM_Crash_" + Guid.NewGuid().ToString("N"));
        _data = Path.Combine(_dir, "game", "Data");
        _mods = Path.Combine(_dir, "mods");

        Directory.CreateDirectory(_data);
        Directory.CreateDirectory(_mods);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private VfsOrchestrationService Service() => new(
        Substitute.For<IConflictResolver>(), _store, new MockVfsStateService(), _log);

    /// <summary>
    /// Stages what a session that died mid-play left on disk: one mod file deployed, and whatever
    /// the tools wrote afterwards still sitting there.
    /// </summary>
    private void ACrashedSessionLeft(params string[] appeared)
    {
        var modFile = Path.Combine(_mods, "SKSE.dll");
        File.WriteAllText(modFile, "mod");

        _store.BeginMount(_data, FileFacts.ClockOf(_data));
        Thread.Sleep(20);

        var deployed = Path.Combine(_data, "SKSE.dll");
        new HardlinkDriver(_store).DeployFile(modFile, deployed, "SKSE.dll");

        _store.Save(_data, [new HardlinkStateEntry("SKSE.dll", deployed, null, FileFacts.Identity(deployed))]);

        foreach (var name in appeared)
        {
            var path = Path.Combine(_data, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "written while playing");
        }
    }

    [Fact]
    public void WhatTheDeadSessionLeftIsPutOnTheReviewQueue()
    {
        ACrashedSessionLeft("d3d11.log");

        var service = Service();
        service.RecoverStaleMounts();

        var mount = Assert.Single(service.PendingReview);
        Assert.Equal(_data, mount.MountPoint);
        Assert.Equal("d3d11.log", Assert.Single(mount.Appeared).RelPath);
    }

    /// <summary>Recovery still does what it always did. The survey is on top, not instead.</summary>
    [Fact]
    public void TheLinksTheDeadSessionLeftAreStillTakenOut()
    {
        ACrashedSessionLeft("d3d11.log");

        Service().RecoverStaleMounts();

        Assert.False(File.Exists(Path.Combine(_data, "SKSE.dll")));
        Assert.True(File.Exists(Path.Combine(_mods, "SKSE.dll")));
    }

    /// <summary>
    /// Our own links are not something that appeared: they are what the session deployed, and they
    /// are gone by the time the folder is walked.
    /// </summary>
    [Fact]
    public void OurOwnDeployedFilesAreNotReportedAsHavingAppeared()
    {
        ACrashedSessionLeft();

        var service = Service();
        service.RecoverStaleMounts();

        Assert.Empty(service.PendingReview.SelectMany(m => m.Appeared));
    }

    /// <summary>
    /// Nothing is carried out here. Recovery runs before a game is open, and the answers belong to a
    /// game — a file moved or deleted against nobody's memory is a file moved for no reason.
    /// </summary>
    [Fact]
    public void NothingIsMovedOrDeletedByTheRecoveryItself()
    {
        ACrashedSessionLeft("d3d11.log");

        Service().RecoverStaleMounts();

        Assert.True(File.Exists(Path.Combine(_data, "d3d11.log")));
    }

    [Fact]
    public void AMountPointNothingWasRecordedForIsNotInvented()
    {
        var service = Service();
        service.RecoverStaleMounts();

        Assert.Empty(service.PendingReview);
    }
}
