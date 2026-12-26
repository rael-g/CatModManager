using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Vfs;
using CatModManager.Tests.Support;
using CatModManager.VirtualFileSystem;
using Xunit;

namespace CatModManager.Tests.VirtualFileSystem;

/// <summary>
/// A file has one change time however many names it has, and deploying or removing a name moves it.
/// None of that is the game writing into the mod.
/// </summary>
[Integration]
public sealed class ChangeTimeAcrossLinksTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "CMM_Links_" + Guid.NewGuid().ToString("N"));
    private readonly string _gameDir;
    private readonly string _otherDir;
    private readonly string _source;
    private readonly MemoryHardlinkStateStore _store = new();

    public ChangeTimeAcrossLinksTests()
    {
        _gameDir  = Path.Combine(_root, "Game");
        _otherDir = Path.Combine(_root, "Other");
        Directory.CreateDirectory(_gameDir);
        Directory.CreateDirectory(_otherDir);
        _source = Path.Combine(_root, "mod.esp");
        File.WriteAllText(_source, "mod");
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Fact]
    public void OneFileDeployedUnderTwoNamesIsNotReportedAsEdited()
    {
        var driver = Mounted(_gameDir, "a.esp", "b.esp");

        driver.Unmount();

        Assert.Empty(driver.EditedInPlace);
    }

    [Fact]
    public void AFileTheGameOnlyReadIsNotReportedAsEdited()
    {
        var driver = Mounted(_gameDir, "a.esp");
        FileClock.PastEverythingIn(_gameDir);
        File.ReadAllText(Path.Combine(_gameDir, "a.esp"));

        driver.Unmount();

        Assert.Empty(driver.EditedInPlace);
    }

    [Fact]
    public void OneFileDeployedAtTwoMountPointsIsNotReportedAsEdited()
    {
        var first  = Mounted(_gameDir, "a.esp");
        var second = Mounted(_otherDir, "b.esp");

        first.Unmount();
        second.Unmount();

        Assert.Empty(first.EditedInPlace);
        Assert.Empty(second.EditedInPlace);
    }

    [Fact]
    public void AnEditMadeBeforeAnotherMountPointLinkedTheFileIsStillReported()
    {
        var first = Mounted(_gameDir, "a.esp");
        FileClock.PastEverythingIn(_gameDir);
        File.AppendAllText(Path.Combine(_gameDir, "a.esp"), " written by the game");

        var second = Mounted(_otherDir, "b.esp");
        second.Unmount();
        first.Unmount();

        Assert.Equal("a.esp", Assert.Single(first.EditedInPlace));
        Assert.Empty(second.EditedInPlace);
    }

    [Fact]
    public void ARevertTriedAgainDoesNotReportWhatItCouldNotTakeOut()
    {
        var stuck  = Path.Combine("locked", "b.esp");
        var driver = Mounted(_gameDir, "a.esp", stuck);

        using (new Stuck(Path.Combine(_gameDir, stuck)))
            Assert.Throws<UnrevertedFilesException>(driver.Unmount);
        driver.Unmount();

        Assert.Empty(driver.EditedInPlace);
    }

    /// <summary>A driver with the one mod file deployed under each of <paramref name="names"/>.</summary>
    private HardlinkDriver Mounted(string mountPoint, params string[] names)
    {
        var driver = new HardlinkDriver(_store, null, BackupFolder.RootFor(mountPoint, "Game Root"));
        driver.Mount(mountPoint, new ModFileSystemBackend(names.ToDictionary(
            name => name.Replace(Path.DirectorySeparatorChar, '\\'),
            _ => (IFileSource)new PhysicalFileSource(_source))));
        return driver;
    }
}
