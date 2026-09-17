using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using CatModManager.Tests.Support;
using Xunit;
using CatModManager.VirtualFileSystem;
using CatModManager.Core.Models;
using CatModManager.Core.Services;

namespace CatModManager.Tests.VirtualFileSystem;

[Integration]
public class HardlinkDriverTests : IDisposable
{
    private readonly string              _root;
    private readonly string              _gameDir;
    private readonly string              _modDir;
    private readonly IHardlinkStateStore _store;

    public HardlinkDriverTests()
    {
        _root    = Path.Combine(Path.GetTempPath(), "CMM_HL_" + Guid.NewGuid().ToString("N"));
        _gameDir = Path.Combine(_root, "Game");
        _modDir  = Path.Combine(_root, "Mods", "Mod1");
        Directory.CreateDirectory(_gameDir);
        Directory.CreateDirectory(_modDir);

        var db = new AppDatabase(new MockCatPathService(Path.Combine(_root, "AppData")));
        _store = new SqliteHardlinkStateStore(db);
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private string BackupRoot => BackupFolder.RootFor(_gameDir, "Game Root");

    private HardlinkDriver NewDriver() => new(_store, null, BackupRoot);

    private static IFileSystem SingleFileFs(string relPath, string physPath)
        => new StubFileSystem(relPath, physPath);

    // ── tests ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Mount_CreatesHardLink_InGameDir()
    {
        var sourceFile = Path.Combine(_modDir, "pak.pak");
        File.WriteAllText(sourceFile, "mod content");

        var driver = NewDriver();
        driver.Mount(_gameDir, SingleFileFs("pak.pak", sourceFile));

        Assert.True(driver.IsMounted);
        var destFile = Path.Combine(_gameDir, "pak.pak");
        Assert.True(File.Exists(destFile), "Hard link should exist in game dir");
        Assert.Equal("mod content", File.ReadAllText(destFile));

        // Prove it is a link and not a copy: writing through one name must be visible
        // through the other, because both point at the same inode / MFT record. A silent
        // fallback to File.Copy would pass every other assertion in this suite.
        File.WriteAllText(sourceFile, "changed via source");
        Assert.Equal("changed via source", File.ReadAllText(destFile));

        driver.Unmount();
    }

    [Fact]
    public void Mount_MovesTheDisplacedGameFile_IntoTheBackupTree()
    {
        var gameFile = Path.Combine(_gameDir, "pak.pak");
        File.WriteAllText(gameFile, "original content");

        var sourceFile = Path.Combine(_modDir, "pak.pak");
        File.WriteAllText(sourceFile, "mod content");

        var driver = NewDriver();
        driver.Mount(_gameDir, SingleFileFs("pak.pak", sourceFile));

        var backup = Path.Combine(BackupRoot, "pak.pak");
        Assert.True(File.Exists(backup), "The original should be under the backup root");
        Assert.Equal("original content", File.ReadAllText(backup));
        Assert.Equal("mod content", File.ReadAllText(gameFile));

        // Nothing of ours is left beside the file a tool would read.
        Assert.False(File.Exists(Path.Combine(_gameDir, ".pak.pak")));

        driver.Unmount();
    }

    [Fact]
    public void Unmount_RemovesLink_AndRestoresBackup()
    {
        var gameFile   = Path.Combine(_gameDir, "pak.pak");
        File.WriteAllText(gameFile, "original");

        var sourceFile = Path.Combine(_modDir, "pak.pak");
        File.WriteAllText(sourceFile, "mod");

        var driver = NewDriver();
        driver.Mount(_gameDir, SingleFileFs("pak.pak", sourceFile));
        driver.Unmount();

        Assert.False(driver.IsMounted);
        Assert.True(File.Exists(gameFile));
        Assert.Equal("original", File.ReadAllText(gameFile));
        Assert.False(File.Exists(Path.Combine(BackupRoot, "pak.pak")));
        // The tree it was filed into goes with it, rather than staying as an empty skeleton.
        Assert.False(Directory.Exists(BackupRoot));
        // No .cmm_hl.json should exist — state is in DB now
        Assert.False(File.Exists(Path.Combine(_gameDir, ".cmm_hl.json")));
    }

    [Fact]
    public void AFileDeployedUnderADifferentNameIsTakenBackOutByThatName()
    {
        var sourceFile = Path.Combine(_modDir, "Icons.pak");
        File.WriteAllText(sourceFile, "mod");

        var driver = NewDriver();
        driver.Mount(_gameDir, SingleFileFs("pak_mods/002_Icons.pak", sourceFile));

        var deployed = Path.Combine(_gameDir, "pak_mods", "002_Icons.pak");
        Assert.True(File.Exists(deployed));
        Assert.False(File.Exists(Path.Combine(_gameDir, "pak_mods", "Icons.pak")));

        driver.Unmount();

        Assert.False(File.Exists(deployed));
        Assert.False(Directory.Exists(Path.Combine(_gameDir, "pak_mods")));
        Assert.True(File.Exists(sourceFile), "The mod's own copy must survive the round trip.");
    }

    [Fact]
    public void Unmount_WithoutPriorMount_IsNoop()
    {
        var driver = NewDriver();
        driver.Unmount();
        Assert.False(driver.IsMounted);
    }

    [Fact]
    public void Mount_IsIdempotent_WhenAlreadyMounted()
    {
        var sourceFile = Path.Combine(_modDir, "pak.pak");
        File.WriteAllText(sourceFile, "mod");

        var driver = NewDriver();
        driver.Mount(_gameDir, SingleFileFs("pak.pak", sourceFile));

        var sourceFile2 = Path.Combine(_modDir, "other.pak");
        File.WriteAllText(sourceFile2, "other");
        driver.Mount(_gameDir, SingleFileFs("other.pak", sourceFile2));

        Assert.True(File.Exists(Path.Combine(_gameDir, "pak.pak")));
        Assert.False(File.Exists(Path.Combine(_gameDir, "other.pak")));
        driver.Unmount();
    }

    [Fact]
    public void CrashRecovery_NewInstance_CleansUpStaleLinks()
    {
        var gameFile   = Path.Combine(_gameDir, "pak.pak");
        File.WriteAllText(gameFile, "original");

        var sourceFile = Path.Combine(_modDir, "pak.pak");
        File.WriteAllText(sourceFile, "mod");

        // driverA mounts but crashes (no Unmount called)
        var driverA = NewDriver();
        driverA.Mount(_gameDir, SingleFileFs("pak.pak", sourceFile));
        Assert.True(driverA.IsMounted);

        // driverB is a fresh instance on app restart — same DB, no in-memory state
        var driverB = NewDriver();
        Assert.False(driverB.IsMounted);

        // Crash recovery: Unmount() on fresh instance loads all stale DB entries
        driverB.Unmount();

        // Original file must be restored
        Assert.True(File.Exists(gameFile));
        Assert.Equal("original", File.ReadAllText(gameFile));
        // Backup removed
        Assert.False(File.Exists(Path.Combine(BackupRoot, "pak.pak")));
    }

    /// <summary>
    /// Two mount points holding the same relative path — a Data and an Other each with a foo.esp —
    /// file two different originals away. One tree for both would put the second over the first, and
    /// the unmount would hand each folder the other's file back.
    /// </summary>
    [Fact]
    public void TwoMountPointsWithTheSameRelativePathKeepTheirOwnOriginals()
    {
        var mods = new List<(string Dir, string Content)>();
        foreach (var (folder, content) in new[] { ("Data", "data original"), ("Other", "other original") })
        {
            var target = Path.Combine(_gameDir, folder);
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "foo.esp"), content);

            var modFile = Path.Combine(_modDir, folder + ".esp");
            File.WriteAllText(modFile, "mod for " + folder);

            var driver = new HardlinkDriver(_store, null, BackupFolder.RootFor(_gameDir, folder));
            driver.Mount(target, SingleFileFs("foo.esp", modFile));
            mods.Add((target, content));
        }

        foreach (var (target, content) in mods)
        {
            string folder = Path.GetFileName(target);
            Assert.Equal(content,
                File.ReadAllText(Path.Combine(BackupFolder.RootFor(_gameDir, folder), "foo.esp")));

            var driver = new HardlinkDriver(_store, null, BackupFolder.RootFor(_gameDir, folder));
            driver.Recover(target);

            Assert.Equal(content, File.ReadAllText(Path.Combine(target, "foo.esp")));
        }
    }

    [Fact]
    public void Mount_SubDirectory_CreatesLinkInSubDir()
    {
        Directory.CreateDirectory(Path.Combine(_modDir, "Data"));
        var sourceFile = Path.Combine(_modDir, "Data", "mesh.bin");
        File.WriteAllText(sourceFile, "mesh data");

        var driver = NewDriver();
        driver.Mount(_gameDir, SingleFileFs(Path.Combine("Data", "mesh.bin"), sourceFile));

        var destFile = Path.Combine(_gameDir, "Data", "mesh.bin");
        Assert.True(File.Exists(destFile));
        Assert.Equal("mesh data", File.ReadAllText(destFile));

        driver.Unmount();
        Assert.False(File.Exists(destFile));
    }

    [Fact]
    public void Mount_CrossVolumeFallback_CopiesFileWhenHardLinkFails()
    {
        // Simulate a cross-volume scenario by using a driver subclass that always
        // reports ERROR_NOT_SAME_DEVICE from CreateHardLinkW, forcing the copy path.
        var sourceFile = Path.Combine(_modDir, "pak.pak");
        File.WriteAllText(sourceFile, "mod content");

        var driver = new CrossVolumeSimulatingDriver(_store, BackupRoot);
        driver.Mount(_gameDir, SingleFileFs("pak.pak", sourceFile));

        var destFile = Path.Combine(_gameDir, "pak.pak");
        Assert.True(File.Exists(destFile), "File should be deployed via copy");
        Assert.Equal("mod content", File.ReadAllText(destFile));

        driver.Unmount();
        Assert.False(File.Exists(destFile), "Copied file should be removed on unmount");
    }

    [Fact]
    public void Mount_CrossVolumeFallback_RestoresBackupOnUnmount()
    {
        var gameFile = Path.Combine(_gameDir, "pak.pak");
        File.WriteAllText(gameFile, "original");

        var sourceFile = Path.Combine(_modDir, "pak.pak");
        File.WriteAllText(sourceFile, "mod content");

        var driver = new CrossVolumeSimulatingDriver(_store, BackupRoot);
        driver.Mount(_gameDir, SingleFileFs("pak.pak", sourceFile));
        driver.Unmount();

        Assert.True(File.Exists(gameFile));
        Assert.Equal("original", File.ReadAllText(gameFile));
    }

    /// <summary>
    /// Unmount must not clear the state store for a file it failed to remove: the file stays in the
    /// game folder and the only record that it belongs to CMM is gone with it — an orphan hard link
    /// nothing will ever clean up.
    /// </summary>
    [UnixFact("read-only directory permissions do not stop a delete on Windows")]
    public void Unmount_WhenAFileCannotBeReverted_Throws_AndKeepsItInState()
    {
        var subDir = Path.Combine(_gameDir, "locked");
        Directory.CreateDirectory(subDir);

        var sourceFile = Path.Combine(_modDir, "pak.pak");
        File.WriteAllText(sourceFile, "mod content");

        var driver = NewDriver();
        driver.Mount(_gameDir, SingleFileFs(Path.Combine("locked", "pak.pak"), sourceFile));

        var destFile = Path.Combine(subDir, "pak.pak");
        Assert.True(File.Exists(destFile));

        // Dropping write permission on the parent is what makes the unlink fail; the file itself
        // stays perfectly readable.
        File.SetUnixFileMode(subDir, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Assert.Throws<IOException>(() => driver.Unmount());
            Assert.True(File.Exists(destFile), "The link is still deployed...");
            Assert.Single(_store.Load(_gameDir));  // ...so the state must still say so.
        }
        finally
        {
            File.SetUnixFileMode(subDir,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        // And once the obstacle is gone, a retry finishes the job and forgets it.
        driver.Unmount();
        Assert.False(File.Exists(destFile));
        Assert.Empty(_store.Load(_gameDir));
    }

    /// <summary>
    /// The drive the game lives on goes away between mounting and unmounting. Every probe the revert
    /// makes answers as if the files had already been taken back out, so the pass "succeeds" and the
    /// record is cleared — leaving the links deployed and the originals in the backup tree, with
    /// nothing left saying so.
    /// </summary>
    [Fact]
    public void Unmount_WhenTheMountPointCannotBeReached_Throws_AndKeepsTheState()
    {
        var sourceFile = Path.Combine(_modDir, "pak.pak");
        File.WriteAllText(sourceFile, "mod content");

        var gameFile = Path.Combine(_gameDir, "pak.pak");
        File.WriteAllText(gameFile, "the game's own");

        var driver = NewDriver();
        driver.Mount(_gameDir, SingleFileFs("pak.pak", sourceFile));

        // Standing in for the filesystem being unmounted: the path stops resolving while everything
        // under it is intact and will come back.
        var parked = Path.Combine(_root, "Parked");
        Directory.Move(_gameDir, parked);

        var recovery = FileSystemFactory.CreateCrashRecoveryDriver(_store);
        Assert.Throws<IOException>(() => recovery.Recover(_gameDir));

        Assert.Single(_store.Load(_gameDir));

        Directory.Move(parked, _gameDir);

        // Back, and the retry does the whole job: the link out, the game's own file returned.
        FileSystemFactory.CreateCrashRecoveryDriver(_store).Recover(_gameDir);
        Assert.Equal("the game's own", File.ReadAllText(gameFile));
        Assert.Empty(_store.Load(_gameDir));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    // ── mocks ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Simulates a cross-volume mount by always choosing the File.Copy path
    /// (overrides DeployFile to skip CreateHardLinkW entirely).
    /// </summary>
    private class CrossVolumeSimulatingDriver : HardlinkDriver
    {
        public CrossVolumeSimulatingDriver(IHardlinkStateStore store, string backupRoot)
            : base(store, null, backupRoot) { }

        internal override void DeployFile(string sourcePath, string destPath, string relPath)
            => File.Copy(sourcePath, destPath, overwrite: true);
    }

    private class MockCatPathService : ICatPathService
    {
        public string BaseDataPath { get; }
        public string GameSupportsPath => Path.Combine(BaseDataPath, "game_definitions");
        public string DownloadsPath    => Path.Combine(BaseDataPath, "downloads");
        public MockCatPathService(string path) => BaseDataPath = path;
    }

    /// <summary>
    /// The owner is written against the row the mount itself created, so it only sticks once the
    /// mount has begun.
    /// </summary>
    [Fact]
    public void AMountRemembersWhichGameAndProfileItWasMadeFor()
    {
        _store.BeginMount(_gameDir, DateTime.UtcNow);
        _store.RecordOwner(_gameDir, new MountOwner(7, "Testing"));

        Assert.Equal(new MountOwner(7, "Testing"), _store.OwnerOf(_gameDir));
    }

    /// <summary>
    /// A mount from a version that recorded no owner answers nothing rather than answering with the
    /// column default, which would read as "the game with id 0".
    /// </summary>
    [Fact]
    public void AMountThatNobodyClaimedNamesNobody()
    {
        _store.BeginMount(_gameDir, DateTime.UtcNow);

        Assert.Null(_store.OwnerOf(_gameDir));
        Assert.Null(_store.OwnerOf(Path.Combine(_root, "never mounted")));
    }

    /// <summary>
    /// Where the mount captures into is kept with it, so the session that finds it standing can act
    /// on a decision recorded as Capture without having resolved a folder itself.
    /// </summary>
    [Fact]
    public void AMountRemembersWhereItCapturesInto()
    {
        _store.BeginMount(_gameDir, DateTime.UtcNow);
        _store.RecordCaptureTarget(_gameDir, "/mods/[overwrite] Testing — Data", "Data");

        Assert.Equal(("/mods/[overwrite] Testing — Data", "Data"), _store.CaptureTargetOf(_gameDir));
    }

    [Fact]
    public void AMountWithNoCaptureFolderRecordedNamesNone()
    {
        _store.BeginMount(_gameDir, DateTime.UtcNow);

        Assert.Null(_store.CaptureTargetOf(_gameDir));
        Assert.Null(_store.CaptureTargetOf(Path.Combine(_root, "never mounted")));
    }

    // ── stub ─────────────────────────────────────────────────────────────────

    private class StubFileSystem : IFileSystem
    {
        private readonly string _relPath;
        private readonly string _physPath;

        public StubFileSystem(string relPath, string physPath)
        {
            _relPath  = relPath.Replace('/', Path.DirectorySeparatorChar);
            _physPath = physPath;
        }

        public FileSystemNodeInfo? GetInfo(string path)
        {
            var normalized = path.Replace('/', Path.DirectorySeparatorChar).Trim(Path.DirectorySeparatorChar);
            if (normalized == _relPath)
                return new FileSystemNodeInfo { IsDirectory = false };

            if (_relPath.StartsWith(normalized + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return new FileSystemNodeInfo { IsDirectory = true };

            return null;
        }

        public IEnumerable<string> ReadDirectory(string path)
        {
            var normalized = path.Replace('/', Path.DirectorySeparatorChar).Trim(Path.DirectorySeparatorChar);
            var parts      = _relPath.Split(Path.DirectorySeparatorChar);

            if (string.IsNullOrEmpty(normalized))
                return new[] { parts[0] };

            if (_relPath.StartsWith(normalized + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                var rest = _relPath[(normalized.Length + 1)..];
                return new[] { rest.Split(Path.DirectorySeparatorChar)[0] };
            }

            return Array.Empty<string>();
        }

        public Stream? OpenFile(string path) =>
            path.Replace('/', Path.DirectorySeparatorChar).Trim(Path.DirectorySeparatorChar)
                == _relPath ? File.OpenRead(_physPath) : null;

        public string? GetPhysicalPath(string path) =>
            path.Replace('/', Path.DirectorySeparatorChar).Trim(Path.DirectorySeparatorChar)
                == _relPath ? _physPath : null;
    }
}
