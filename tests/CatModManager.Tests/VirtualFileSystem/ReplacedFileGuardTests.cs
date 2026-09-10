using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.VirtualFileSystem;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.VirtualFileSystem;

/// <summary>
/// Unmounting over a destination that something else took during the session.
///
/// Reverting used to mean "delete whatever is at this path and move the backup back on top". While
/// the mods are mounted the game folder is not frozen: the platform applies an update, an integrity
/// check rewrites a file, a tool writes a temporary and renames it over a mod's. All of those land
/// on a path CMM has a record of, and all of them were then thrown away and papered over with an
/// older copy, without a word.
///
/// The record now carries which file was deployed, and a destination that is no longer that file is
/// not CMM's to delete.
/// </summary>
[Integration]
public class ReplacedFileGuardTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "CMM_Replaced_" + Guid.NewGuid().ToString("N"));
    private readonly string _gameDir;
    private readonly string _modDir;
    private readonly MemoryStore _store = new();
    private readonly List<string> _log = new();

    public ReplacedFileGuardTests()
    {
        _gameDir = Path.Combine(_root, "Game");
        _modDir  = Path.Combine(_root, "Mod");
        Directory.CreateDirectory(_gameDir);
        Directory.CreateDirectory(_modDir);
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Fact]
    public void TwoNamesForOneFileShareAnIdentityAndAReplacementDoesNot()
    {
        var a = Path.Combine(_root, "a.bin");
        File.WriteAllText(a, "x");

        var before = FileFacts.Identity(a);
        Assert.NotNull(before);

        File.Delete(a);
        File.WriteAllText(a, "x");

        Assert.NotEqual(before, FileFacts.Identity(a));
    }

    /// <summary>
    /// A game file rewritten from outside — a platform update is the case that matters. The new file
    /// is already exactly where it belongs, so the whole disposition is to leave it there; the
    /// backup is the version it superseded and goes away with it.
    /// </summary>
    [Fact]
    public void AGameFileRewrittenDuringTheSessionSurvivesTheUnmount()
    {
        var dest = Path.Combine(_gameDir, "game.esm");
        File.WriteAllText(dest, "ORIGINAL");

        var driver = Mounted("game.esm");
        Assert.True(File.Exists(BackupOf(dest)));

        ReplaceFromOutside(dest, "UPDATED BY THE PLATFORM");

        driver.Unmount();

        Assert.Equal("UPDATED BY THE PLATFORM", File.ReadAllText(dest));
        Assert.False(File.Exists(BackupOf(dest)), "The superseded backup outlived the file it was a backup of.");
        Assert.Contains(_log, m => m.Contains("game.esm"));
    }

    /// <summary>
    /// A file a mod introduced, rewritten by a tool during the session. There is no backup, because
    /// the path only ever existed because of the mod — and the tool's output is the user's.
    /// </summary>
    [Fact]
    public void AToolsOutputOverAModFileIsNotDeleted()
    {
        var dest = Path.Combine(_gameDir, "enbseries.ini");

        var driver = Mounted("enbseries.ini");
        ReplaceFromOutside(dest, "TUNED BY THE USER");

        driver.Unmount();

        Assert.Equal("TUNED BY THE USER", File.ReadAllText(dest));
    }

    /// <summary>
    /// The guard must not turn into an excuse to leave mod files behind: an untouched link is still
    /// this driver's, and still goes.
    /// </summary>
    [Fact]
    public void AnUntouchedLinkIsStillReverted()
    {
        var dest = Path.Combine(_gameDir, "game.esm");
        File.WriteAllText(dest, "ORIGINAL");

        Mounted("game.esm").Unmount();

        Assert.Equal("ORIGINAL", File.ReadAllText(dest));
    }

    /// <summary>
    /// Writing through the link, rather than over it, does not make a new file — the inode is the
    /// mod's own, and the change already went to the mod folder. The link comes out as always.
    ///
    /// This is what identity buys over comparing size and timestamps, which would call this a
    /// replacement and strand a mod file in the game folder for good.
    /// </summary>
    [Fact]
    public void WritingThroughTheLinkDoesNotMakeItSomebodyElsesFile()
    {
        var dest = Path.Combine(_gameDir, "enbseries.ini");
        var driver = Mounted("enbseries.ini");

        File.AppendAllText(dest, "\nTechnique=4");

        driver.Unmount();

        Assert.False(File.Exists(dest), "An in-place edit was mistaken for a replacement.");
    }

    /// <summary>
    /// The same guard on the other path that reverts links. A mount that fails partway undoes what
    /// it deployed, and it is undoing it in the game folder just as the filesystem is misbehaving —
    /// the last place to be deleting a file on the strength of its name alone.
    /// </summary>
    [Fact]
    public void RollbackAfterAFailedMountAlsoLeavesAReplacedFileAlone()
    {
        var dest = Path.Combine(_gameDir, "a.esp");
        File.WriteAllText(dest, "ORIGINAL");

        foreach (var n in new[] { "a.esp", "b.esp" }) File.WriteAllText(Path.Combine(_modDir, n), "mod: " + n);
        var fs = new FlatFs(new() { ["a.esp"] = Path.Combine(_modDir, "a.esp"), ["b.esp"] = Path.Combine(_modDir, "b.esp") });

        var driver = new ReplacingThenFailingDriver(_store, dest, "UPDATED BY THE PLATFORM");

        Assert.Throws<IOException>(() => driver.Mount(_gameDir, fs));

        Assert.Equal("UPDATED BY THE PLATFORM", File.ReadAllText(dest));
        Assert.False(File.Exists(BackupOf(dest)));
    }

    /// <summary>
    /// The other half of leaving things alone: saying so. A file the session left in the game folder
    /// is reported once the links are gone, and it is still there afterwards — the survey is a
    /// survey, and what to do with any of it is a question nobody has been asked yet.
    /// </summary>
    [Fact]
    public void WhatTheSessionLeftBehindIsReportedAndLeftWhereItIs()
    {
        var driver = Mounted("mod.esp");

        var log = Path.Combine(_gameDir, "d3d11.log");
        File.WriteAllText(log, "chatter");

        driver.Unmount();

        Assert.True(File.Exists(log), "The survey took the file it was surveying.");
        Assert.Contains(_log, m => m.Contains("1 file(s) appeared"));
        Assert.Contains(_log, m => m.Contains("Nothing was moved or deleted"));
    }

    /// <summary>
    /// The links CMM itself deployed appeared during the session too. Reporting them would bury the
    /// handful of files worth reading about under the whole load order.
    /// </summary>
    [Fact]
    public void TheDeployedLinksAreNotReportedAsHavingAppeared()
    {
        Mounted("mod.esp").Unmount();

        Assert.DoesNotContain(_log, m => m.Contains("appeared"));
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Deploys the first file for real, then — standing in for the platform picking that moment to
    /// write — replaces it from outside and fails the mount, so rollback meets a destination that
    /// is no longer the link it deployed.
    /// </summary>
    private class ReplacingThenFailingDriver : HardlinkDriver
    {
        private readonly string _replace;
        private readonly string _content;
        private int _calls;

        public ReplacingThenFailingDriver(IHardlinkStateStore store, string replace, string content) : base(store)
            => (_replace, _content) = (replace, content);

        internal override void DeployFile(string sourcePath, string destPath, string relPath)
        {
            if (++_calls == 2)
            {
                ReplaceFromOutside(_replace, _content);
                throw new IOException("errno 5");
            }

            base.DeployFile(sourcePath, destPath, relPath);
        }
    }

    /// <summary>A driver with the named mod files deployed into the game folder, for real.</summary>
    private HardlinkDriver Mounted(params string[] names)
    {
        foreach (var n in names) File.WriteAllText(Path.Combine(_modDir, n), "mod: " + n);

        var driver = new HardlinkDriver(_store, _log.Add);
        driver.Mount(_gameDir, new FlatFs(names.ToDictionary(n => n, n => Path.Combine(_modDir, n))));
        return driver;
    }

    /// <summary>
    /// How everything that is not CMM writes to a path that already exists: a new file under a
    /// temporary name, renamed over the old one. The name survives, the file behind it does not.
    /// </summary>
    private static void ReplaceFromOutside(string path, string content)
    {
        var tmp = path + ".incoming";
        File.WriteAllText(tmp, content);
        File.Move(tmp, path, overwrite: true);
    }

    private static string BackupOf(string path) =>
        Path.Combine(Path.GetDirectoryName(path)!, '.' + Path.GetFileName(path));

    private class MemoryStore : IHardlinkStateStore
    {
        private readonly List<HardlinkStateEntry> _entries = new();
        public void Save(string mountPoint, IReadOnlyList<HardlinkStateEntry> entries) => _entries.AddRange(entries);
        public IReadOnlyList<HardlinkStateEntry> Load(string? mountPoint) => _entries.ToList();
        public void Clear(string? mountPoint) { _entries.Clear(); _starts.Clear(); }

        private readonly Dictionary<string, DateTime> _starts = new(StringComparer.Ordinal);
        public void BeginMount(string mountPoint, DateTime startedAtUtc) => _starts[mountPoint] = startedAtUtc;
        public DateTime? MountStart(string mountPoint) => _starts.TryGetValue(mountPoint, out var t) ? t : null;
    }

    /// <summary>A flat set of files in the mount root.</summary>
    private class FlatFs : IFileSystem
    {
        private readonly Dictionary<string, string> _files;
        public FlatFs(Dictionary<string, string> files) => _files = files;

        public FileSystemNodeInfo? GetInfo(string path)
        {
            var name = path.Trim(Path.DirectorySeparatorChar);
            if (string.IsNullOrEmpty(name)) return new FileSystemNodeInfo { IsDirectory = true };
            return _files.ContainsKey(name) ? new FileSystemNodeInfo { IsDirectory = false } : null;
        }

        public IEnumerable<string> ReadDirectory(string path)
            => string.IsNullOrEmpty(path.Trim(Path.DirectorySeparatorChar)) ? _files.Keys : Enumerable.Empty<string>();

        public Stream? OpenFile(string path)
            => _files.TryGetValue(path.Trim(Path.DirectorySeparatorChar), out var p) ? File.OpenRead(p) : null;

        public string? GetPhysicalPath(string path)
            => _files.TryGetValue(path.Trim(Path.DirectorySeparatorChar), out var p) ? p : null;
    }
}
