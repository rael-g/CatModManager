using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Core.Models;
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
    private readonly MemoryHardlinkStateStore _store = new();
    private readonly List<string> _log = new();

    private string BackupRoot => BackupFolder.RootFor(_gameDir, "Game Root");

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
    /// The same write, from the other side: the link comes out and the mod folder keeps the edit,
    /// because the two names were always one file. Nothing can undo that at unmount — the copy the
    /// mod shipped is gone — so the least that has to happen is saying it happened.
    /// </summary>
    [Fact]
    public void AFileWrittenThroughTheLinkIsReportedAsEdited()
    {
        var driver = Mounted("enbseries.ini");

        File.AppendAllText(Path.Combine(_gameDir, "enbseries.ini"), "\nTechnique=4");

        driver.Unmount();

        Assert.Equal("enbseries.ini", Assert.Single(driver.EditedInPlace));
        Assert.Contains("mod: enbseries.ini\nTechnique=4", File.ReadAllText(Path.Combine(_modDir, "enbseries.ini")));
        Assert.Contains(_log, m => m.Contains("enbseries.ini") && m.Contains("part of the mod"));
    }

    /// <summary>A link nobody touched is not reported as edited, or the report means nothing.</summary>
    [Fact]
    public void AnUntouchedLinkIsNotReportedAsEdited()
    {
        var driver = Mounted("enbseries.ini");
        driver.Unmount();

        Assert.Empty(driver.EditedInPlace);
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

        var driver = new ReplacingThenFailingDriver(_store, dest, "UPDATED BY THE PLATFORM", BackupRoot);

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

        var found = UnmountAndSurvey(driver);

        Assert.True(File.Exists(log), "The survey took the file it was surveying.");
        Assert.Equal("d3d11.log", Assert.Single(Assert.Single(found).Appeared).RelPath);
        Assert.Contains(_log, m => m.Contains("1 file(s) appeared"));
        Assert.Contains(_log, m => m.Contains("1 file(s), 7 B"));
    }

    /// <summary>
    /// The links CMM itself deployed appeared during the session too. Reporting them would bury the
    /// handful of files worth reading about under the whole load order.
    /// </summary>
    [Fact]
    public void TheDeployedLinksAreNotReportedAsHavingAppeared()
    {
        // A file the survey would have to actively recognise as ours, rather than an empty folder
        // that reports nothing whatever the exclusion does.
        var found = UnmountAndSurvey(Mounted("mod.esp"));

        Assert.Empty(found);
        Assert.DoesNotContain(_log, m => m.Contains("appeared"));
    }

    /// <summary>
    /// A settings screen inside the game writes a new file over a mod's and renames it into place.
    /// The guard keeps it — but keeping it is only half the job: the profile's copy is still the old
    /// one, so the next mount deploys that over the edit and the player is back to the old settings,
    /// every session, in silence. It has to be offered.
    /// </summary>
    [Fact]
    public void AFileReplacedDuringTheSessionIsOfferedRatherThanCountedAsOurs()
    {
        var driver = Mounted("settings.ini");
        var dest   = Path.Combine(_gameDir, "settings.ini");

        ReplaceFromOutside(dest, "what the player changed in the MCM");

        var found = UnmountAndSurvey(driver);

        Assert.Equal("what the player changed in the MCM", File.ReadAllText(dest));
        Assert.Equal("settings.ini", Assert.Single(Assert.Single(found).Appeared).RelPath);
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Reverts and then asks what is left, the way the orchestrator does: the driver takes its links
    /// out, and the survey is a separate pass over every mount point that reverted. The mount's start
    /// is read first because clearing a mount point's entries also drops the record of when it began.
    /// </summary>
    private List<MountAftermath> UnmountAndSurvey(HardlinkDriver driver)
    {
        var since = _store.MountStart(_gameDir)!.Value;
        driver.Unmount();

        return MountSurvey.Run(
            [new RevertedMount(_gameDir, since, driver.RewrittenGameFiles)],
            driver.RevertedPaths, _log.Add);
    }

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

        public ReplacingThenFailingDriver(IHardlinkStateStore store, string replace, string content, string backupRoot)
            : base(store, null, backupRoot)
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

        var driver = new HardlinkDriver(_store, _log.Add, BackupRoot);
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

    private string BackupOf(string path) =>
        Path.Combine(BackupRoot, Path.GetRelativePath(_gameDir, path));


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
