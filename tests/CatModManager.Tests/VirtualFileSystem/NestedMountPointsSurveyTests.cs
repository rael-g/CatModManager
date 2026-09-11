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
/// A game root and its Data folder are two mount points over one directory tree, and the outer one
/// deploys files that land inside the inner one. Surveyed mount point by mount point, each answer
/// names the other's links as files somebody else left — and the whole deployment comes back as
/// having "appeared", dot-backups included.
/// </summary>
[Integration]
public class NestedMountPointsSurveyTests : IDisposable
{
    private readonly string _dir;
    private readonly string _root;
    private readonly string _data;
    private readonly string _mods;

    private readonly MemoryHardlinkStateStore _store = new();
    private readonly MockLogService           _log   = new();

    public NestedMountPointsSurveyTests()
    {
        _dir  = Path.Combine(Path.GetTempPath(), "CMM_Nested_" + Guid.NewGuid().ToString("N"));
        _root = Path.Combine(_dir, "game");
        _data = Path.Combine(_root, "Data");
        _mods = Path.Combine(_dir, "mods");

        Directory.CreateDirectory(_data);
        Directory.CreateDirectory(_mods);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private VfsOrchestrationService Service() => new(
        Substitute.For<IConflictResolver>(), _store, new MockVfsStateService(), _log);

    private string AModCalled(string name)
    {
        var path = Path.Combine(_mods, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "mod content");
        return path;
    }

    /// <summary>
    /// Stages a session that died with both mount points deployed: the game root reaching into Data,
    /// and Data mounted over the same folder.
    /// </summary>
    private void BothMountPointsWereDeployed()
    {
        _store.BeginMount(_root, FileFacts.ClockOf(_root));
        _store.BeginMount(_data, FileFacts.ClockOf(_data));
        Thread.Sleep(20);

        var driver = new HardlinkDriver(_store);

        // The game root's own file, which happens to live inside the Data folder.
        var fromRoot = AModCalled("FromRoot.esp");
        var rootDest = Path.Combine(_data, "FromRoot.esp");
        driver.DeployFile(fromRoot, rootDest, "Data/FromRoot.esp");
        _store.Save(_root, [new HardlinkStateEntry(
            "Data/FromRoot.esp", rootDest, null, FileFacts.Identity(rootDest))]);

        var fromData = AModCalled("FromData.esp");
        var dataDest = Path.Combine(_data, "FromData.esp");
        driver.DeployFile(fromData, dataDest, "FromData.esp");
        _store.Save(_data, [new HardlinkStateEntry(
            "FromData.esp", dataDest, null, FileFacts.Identity(dataDest))]);
    }

    /// <summary>
    /// Takes over the mount the dead session left standing and brings it down, which is what runs
    /// the survey. Adopting on its own touches nothing.
    /// </summary>
    private async Task<VfsOrchestrationService> TakenOverAndBroughtDown()
    {
        var service = Service();
        service.AdoptExistingMounts();
        await service.UnmountAsync();
        return service;
    }

    [Fact]
    public async Task OneMountPointsLinksAreNotReportedAsTheOthersLeftovers()
    {
        BothMountPointsWereDeployed();

        var service = await TakenOverAndBroughtDown();

        Assert.Empty(service.PendingReview.SelectMany(m => m.Appeared));
    }

    /// <summary>
    /// The dot-backup is the tell: only CMM writes one, so a survey reporting it is a survey that
    /// does not recognise CMM's own work.
    /// </summary>
    [Fact]
    public async Task ABackupTakenByTheOuterMountPointIsNotReportedByTheInnerOne()
    {
        var vanilla = Path.Combine(_data, "Skyrim - Shaders.bsa");
        File.WriteAllText(vanilla, "the game's own file");

        _store.BeginMount(_root, FileFacts.ClockOf(_root));
        _store.BeginMount(_data, FileFacts.ClockOf(_data));
        Thread.Sleep(20);

        var backup = Path.Combine(_data, ".Skyrim - Shaders.bsa");
        File.Move(vanilla, backup);

        var replacement = AModCalled("Shaders.bsa");
        new HardlinkDriver(_store).DeployFile(replacement, vanilla, "Data/Skyrim - Shaders.bsa");

        _store.Save(_root, [new HardlinkStateEntry(
            "Data/Skyrim - Shaders.bsa", vanilla, backup, FileFacts.Identity(vanilla))]);
        _store.Save(_data, []);

        var service = await TakenOverAndBroughtDown();

        Assert.DoesNotContain(
            service.PendingReview.SelectMany(m => m.Appeared),
            f => f.RelPath.Contains("Shaders.bsa"));
    }

    /// <summary>
    /// The deepest mount point containing a file owns it: its overwrite folder is the one that puts
    /// the file back where it was found.
    /// </summary>
    [Fact]
    public async Task AFileIsAttributedToTheDeepestMountPointHoldingIt()
    {
        BothMountPointsWereDeployed();
        File.WriteAllText(Path.Combine(_data, "tool.log"), "written while playing");

        var service = await TakenOverAndBroughtDown();

        var mount = Assert.Single(service.PendingReview);
        Assert.Equal(_data, mount.MountPoint);
        Assert.Equal("tool.log", Assert.Single(mount.Appeared).RelPath);
    }

    /// <summary>What lands outside the inner mount point still belongs to the one above it.</summary>
    [Fact]
    public async Task AFileOutsideTheInnerMountPointGoesToTheOuterOne()
    {
        BothMountPointsWereDeployed();
        File.WriteAllText(Path.Combine(_root, "crash.log"), "written while playing");

        var service = await TakenOverAndBroughtDown();

        var mount = Assert.Single(service.PendingReview, m => m.MountPoint == _root);
        Assert.Equal("crash.log", Assert.Single(mount.Appeared).RelPath);
    }

    /// <summary>
    /// No mount point reports a file another one already claimed, or the review asks twice about one
    /// file and two answers decide the same path.
    /// </summary>
    [Fact]
    public async Task NothingIsReportedUnderTwoMountPointsAtOnce()
    {
        BothMountPointsWereDeployed();
        File.WriteAllText(Path.Combine(_data, "tool.log"), "written while playing");
        File.WriteAllText(Path.Combine(_root, "crash.log"), "written while playing");

        var service = await TakenOverAndBroughtDown();

        var all = service.PendingReview
            .SelectMany(m => m.Appeared.Select(f => Path.Combine(m.MountPoint, f.RelPath)))
            .ToList();

        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Equal(2, all.Count);
    }
}
