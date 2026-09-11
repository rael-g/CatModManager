using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using CatModManager.Tests.Support;
using Xunit;
using CatModManager.VirtualFileSystem;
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

    private HardlinkDriver NewDriver() => new(_store);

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
    public void Mount_BacksUpExistingFile_WithDotPrefix()
    {
        var gameFile = Path.Combine(_gameDir, "pak.pak");
        File.WriteAllText(gameFile, "original content");

        var sourceFile = Path.Combine(_modDir, "pak.pak");
        File.WriteAllText(sourceFile, "mod content");

        var driver = NewDriver();
        driver.Mount(_gameDir, SingleFileFs("pak.pak", sourceFile));

        var backup = Path.Combine(_gameDir, ".pak.pak");
        Assert.True(File.Exists(backup), "Backup should be dot-prefixed");
        Assert.Equal("original content", File.ReadAllText(backup));
        Assert.Equal("mod content", File.ReadAllText(gameFile));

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
        Assert.False(File.Exists(Path.Combine(_gameDir, ".pak.pak")));
        // No .cmm_hl.json should exist — state is in DB now
        Assert.False(File.Exists(Path.Combine(_gameDir, ".cmm_hl.json")));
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
        Assert.False(File.Exists(Path.Combine(_gameDir, ".pak.pak")));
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

        var driver = new CrossVolumeSimulatingDriver(_store);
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

        var driver = new CrossVolumeSimulatingDriver(_store);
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
        public CrossVolumeSimulatingDriver(IHardlinkStateStore store) : base(store) { }

        internal override void DeployFile(string sourcePath, string destPath, string relPath)
            => File.Copy(sourcePath, destPath, overwrite: true);
    }

    private class MockCatPathService : ICatPathService
    {
        public string BaseDataPath { get; }
        public string ProfilesPath     => Path.Combine(BaseDataPath, "profiles");
        public string GameSupportsPath => Path.Combine(BaseDataPath, "game_definitions");
        public string ActiveMountsFile => Path.Combine(BaseDataPath, "active_mounts.toml");
        public string DownloadsPath    => Path.Combine(BaseDataPath, "downloads");
        public MockCatPathService(string path) => BaseDataPath = path;
        public string GetProfilePath(string n) => Path.Combine(ProfilesPath, n + ".toml");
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
