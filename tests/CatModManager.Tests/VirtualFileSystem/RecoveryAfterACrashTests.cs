using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using CatModManager.VirtualFileSystem;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.VirtualFileSystem;

/// <summary>
/// A session that never unmounted left its mount standing, and the next session takes it over
/// rather than tearing it down. Nothing on disk is touched until the user asks for it — and when
/// they do, what the dead session left behind is surveyed and asked about, exactly as it would be
/// for a mount made in this session.
///
/// Working one mount point at a time is what makes the survey possible. A stored entry knows its own
/// destination but names no folder to walk and no instant to compare against; a mount point has both.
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
        Substitute.For<IConflictResolver>(), _store, _log);

    /// <summary>
    /// Stages what a session that died mid-play left on disk: one mod file deployed, and whatever
    /// the tools wrote afterwards still sitting there.
    /// </summary>
    private void ASessionThatDiedLeft(params string[] appeared)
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
    public void TheMountIsStillStandingAndNothingIsTouchedByAdoptingIt()
    {
        ASessionThatDiedLeft("d3d11.log");

        var service = Service();
        var adopted = service.AdoptExistingMounts();

        Assert.Equal(_data, Assert.Single(adopted));
        Assert.True(service.IsMounted);
        Assert.True(File.Exists(Path.Combine(_data, "SKSE.dll")), "Adopting took the links out.");
    }

    [Fact]
    public async Task WhatTheDeadSessionLeftIsPutOnTheReviewQueueWhenTheMountComesDown()
    {
        ASessionThatDiedLeft("d3d11.log");

        var service = Service();
        service.AdoptExistingMounts();
        await service.UnmountAsync();

        var mount = Assert.Single(service.PendingReview);
        Assert.Equal(_data, mount.MountPoint);
        Assert.Equal("d3d11.log", Assert.Single(mount.Appeared).RelPath);
    }

    [Fact]
    public async Task TheLinksTheDeadSessionLeftComeOutOnUnmount()
    {
        ASessionThatDiedLeft("d3d11.log");

        var service = Service();
        service.AdoptExistingMounts();
        await service.UnmountAsync();

        Assert.False(service.IsMounted);
        Assert.False(File.Exists(Path.Combine(_data, "SKSE.dll")));
        Assert.True(File.Exists(Path.Combine(_mods, "SKSE.dll")));
    }

    /// <summary>
    /// Our own links are not something that appeared: they are what the session deployed, and they
    /// are gone by the time the folder is walked.
    /// </summary>
    [Fact]
    public async Task OurOwnDeployedFilesAreNotReportedAsHavingAppeared()
    {
        ASessionThatDiedLeft();

        var service = Service();
        service.AdoptExistingMounts();
        await service.UnmountAsync();

        Assert.Empty(service.PendingReview.SelectMany(m => m.Appeared));
    }

    /// <summary>
    /// Nothing is carried out by the unmount. The answers belong to a game, and this unmount was
    /// asked for by nobody who could name one — a file moved or deleted against nobody's memory is
    /// a file moved for no reason.
    /// </summary>
    [Fact]
    public async Task NothingIsMovedOrDeletedByTheUnmountItself()
    {
        ASessionThatDiedLeft("d3d11.log");

        var service = Service();
        service.AdoptExistingMounts();
        await service.UnmountAsync();

        Assert.True(File.Exists(Path.Combine(_data, "d3d11.log")));
    }

    /// <summary>
    /// The mount was standing and the record of what was deployed into it is gone — the two are kept
    /// apart and cleared at different moments, so one can outlive the other. With nothing known to be
    /// ours, every deployed link in the folder answers "arrived during the session, nobody claims it",
    /// and the survey offers the whole deployment up as files somebody left behind.
    /// </summary>
    [Fact]
    public async Task AMountWhoseDeployedFilesAreUnknownIsNotSurveyed()
    {
        _store.BeginMount(_data, FileFacts.ClockOf(_data));
        Thread.Sleep(20);
        File.WriteAllText(Path.Combine(_data, "SKSE.dll"), "deployed by the dead session");

        var service = Service();
        service.AdoptExistingMounts();
        await service.UnmountAsync();

        Assert.Empty(service.PendingReview);
    }

    [Fact]
    public void AMountPointNothingWasRecordedForIsNotInvented()
    {
        var service = Service();

        Assert.Empty(service.AdoptExistingMounts());
        Assert.False(service.IsMounted);
        Assert.Empty(service.PendingReview);
    }
}
