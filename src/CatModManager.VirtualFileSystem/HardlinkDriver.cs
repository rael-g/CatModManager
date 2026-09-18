using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace CatModManager.VirtualFileSystem;

/// <summary>
/// Deploys mod files into the game root via hard links at mount time, and removes
/// them at unmount time. No VFS kernel driver is involved.
///
/// Hard link semantics:
///   • A hard link is a second directory entry pointing at the same inode / MFT
///     record — O(1), no bytes copied, no extra disk space.
///   • The game sees a perfectly normal file: DRM, anti-cheat and file verifiers
///     (Steam/GOG) are fully transparent.
///
/// Works on Windows (CreateHardLinkW) and Linux (link(2)). On Linux this is the
/// only option when the game lives on NTFS: fusermount refuses to mount over an
/// ntfs3 filesystem, so the FUSE overlay is unavailable there — but NTFS itself
/// supports hard links, so this driver works fine.
///
/// Cross-volume fallback:
///   If the mod folder is on a different drive than the game folder,
///   CreateHardLinkW fails with ERROR_NOT_SAME_DEVICE. In that case the driver
///   falls back to File.Copy. Unmount cleans up copied files exactly like links.
///
/// Backup strategy:
///   If a game file already exists at the link destination, it is moved under
///   <c>backupRoot</c>, keeping its path relative to the mount point, before linking.
///   On unmount the link/copy is deleted and the backup is moved back.
///   The path it went to is recorded per entry, so a backup written by an older
///   version — a ".<originalName>" beside the original — restores from where it is.
///
/// Crash recovery:
///   All deployed links are persisted via IHardlinkStateStore (SQLite-backed).
///   VfsOrchestrationService calls Unmount() on startup — a fresh instance with
///   no in-memory state will load all stale DB entries and clean them up.
/// </summary>
public class HardlinkDriver : IFileSystemDriver
{
    private readonly IHardlinkStateStore _store;
    private readonly Action<string>?     _log;
    private readonly string?             _backupRoot;

    private int  _rewrittenGameFiles;
    private bool _reportedCopyFallback;

    private readonly HashSet<string> _reverted = new(PathComparer);
    private readonly List<string>    _edited   = new();

    private string? _mountPoint;
    private string? _revertedMountPoint;
    private bool    _isMounted;

    public bool IsMounted => _isMounted;

    public IReadOnlyCollection<string> RevertedPaths  => _reverted;

    /// <summary>
    /// Paths, relative to the mount point, whose file was written through the link during the
    /// session — the deployed file, and therefore the mod's own copy of it, is no longer what the
    /// mod shipped.
    ///
    /// Reported, not acted on. The link still comes out at unmount: it is a second name for a file
    /// that lives in the mod folder, so removing it loses nothing. What is left is the mod carrying
    /// an edit it did not ship, in every profile that uses it.
    /// </summary>
    public IReadOnlyList<string> EditedInPlace => _edited;
    public int                         RewrittenGameFiles => _rewrittenGameFiles;
    public string?                     RevertedMountPoint => _revertedMountPoint;

    /// <param name="backupRoot">
    /// Where the game's own files go while mods stand over them, one tree per mount point. Null is
    /// for a driver that only reverts — each entry says where its backup went, so undoing needs no
    /// root. A mount that has to set a file aside without one throws.
    /// </param>
    public HardlinkDriver(IHardlinkStateStore store, Action<string>? log = null, string? backupRoot = null)
    {
        _store      = store;
        _log        = log;
        _backupRoot = backupRoot;
    }

    // ── IFileSystemDriver ────────────────────────────────────────────────────

    public void Mount(string mountPoint, IFileSystem fileSystem)
    {
        if (_isMounted) return;

        _mountPoint = mountPoint;
        _reportedCopyFallback = false;
        var entries = new List<HardlinkStateEntry>();

        // Before the first link, not after the last: a file deployed early in a long mount would
        // otherwise look older than the mount that deployed it.
        _store.BeginMount(mountPoint, FileFacts.ClockOf(mountPoint));

        // Everything from here to Save() is the window where the game folder is modified but
        // nothing is recorded anywhere. Any escape from it without undoing the work leaves the
        // user's real game files renamed to dot-backups that no future unmount and no crash
        // recovery will ever restore, because the DB never learned they existed.
        try
        {
            WalkAndLink(this, fileSystem, "", mountPoint, entries, new HashSet<string>(PathComparer));
            _store.Save(mountPoint, entries);
        }
        catch (Exception ex)
        {
            var stranded = Rollback(entries);

            // Whatever rollback could not undo is still sitting in the game folder. Recording it
            // is the only way the next unmount — or the next startup's crash recovery — can find
            // it: an unrecorded link is invisible to this driver forever, and the real game file
            // it displaced stays a dot-backup nobody will ever restore.
            if (stranded.Count > 0)
                try { _store.Save(mountPoint, stranded); } catch { /* nothing better to try */ }

            // Losing write access to the state store is worth its own advice; anything else
            // propagates as-is, with the diagnosis WalkAndLink already attached.
            if (ex is UnauthorizedAccessException)
                throw new IOException(
                    $"Cannot persist crash-recovery state for '{mountPoint}'. " +
                    $"Run CMM as administrator or move the game outside of Program Files. ({ex.Message})", ex);

            throw;
        }

        _isMounted = true;
    }

    /// <summary>
    /// Undoes a partial mount: drops each deployed link and puts the displaced game file back.
    ///
    /// Deliberately best-effort per entry — one file that refuses to budge (locked by a running
    /// game, say) must not strand the other several hundred. Runs in reverse so a later entry
    /// nested under an earlier one is cleared first.
    /// </summary>
    /// <returns>The entries that could not be fully undone, so the caller can record them.</returns>
    private List<HardlinkStateEntry> Rollback(List<HardlinkStateEntry> entries)
    {
        var stranded = new List<HardlinkStateEntry>();

        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var e = entries[i];
            try
            {
                if (WasReplaced(e))
                {
                    LeaveInPlace(e);
                    continue;
                }

                RemoveDeployed(e.DestPath);
                if (e.BackupPath != null && File.Exists(e.BackupPath))
                {
                    File.Move(e.BackupPath, e.DestPath, overwrite: true);
                    TryClearHidden(e.DestPath);
                }
            }
            catch { stranded.Add(e); /* best-effort: restore as much as can be restored */ }
        }

        return stranded;
    }

    /// <summary>
    /// Undoes what a session left at one mount point that this driver never mounted, and surveys the
    /// folder afterwards exactly as an unmount does.
    ///
    /// The survey is the reason this exists rather than one recovery pass over everything. Working
    /// out what a dead session left behind needs a folder to walk and the instant the mount began,
    /// and an entry carries neither — only a mount point does. Recovering one at a time is what puts
    /// the crashed session's leavings in front of the user instead of leaving them in the game
    /// folder unasked.
    /// </summary>
    public void Recover(string mountPoint)
    {
        _mountPoint = mountPoint;
        _isMounted  = false;
        Unmount();
    }

    public void Unmount()
    {
        IReadOnlyList<HardlinkStateEntry> entries;

        if (!_isMounted && _mountPoint == null)
        {
            // Crash recovery: clean up any stale links from a previous session.
            entries = _store.Load(null);
            if (entries.Count == 0) return;
        }
        else
        {
            entries = _store.Load(_mountPoint);
        }

        // "Gone" and "cannot be reached" arrive here as the same answer: File.Delete is silent about
        // a missing file and about a missing tree, File.Exists says false for both, and Identify
        // returns null either way. Judged per entry they all look reverted, the state is cleared, and
        // the links and backups on the drive that is not plugged in stop being anybody's to undo.
        //
        // The mount point is where the difference is still visible.
        if (entries.Count > 0 && _mountPoint != null && !Directory.Exists(_mountPoint))
            throw new IOException(
                $"'{_mountPoint}' cannot be reached, so the {entries.Count} file(s) deployed there " +
                $"cannot be taken back out. The record of them is kept: reconnect the drive or mount " +
                $"the filesystem and unmount again.");

        // Unordered: the deepest-first pass below sorts by length anyway, and a sorted set pays a
        // comparison per insert for every ancestor of every entry.
        var dirsToCheck = new HashSet<string>(PathComparer);
        var failed      = new List<HardlinkStateEntry>();

        // Deployed by us, and no longer what we deployed. The path is ours; the file sitting at it
        // is not, so it does not belong in the set the survey treats as already accounted for.
        var replaced = new HashSet<string>(PathComparer);

        foreach (var e in entries)
        {
            try
            {
                if (WasReplaced(e))
                {
                    LeaveInPlace(e);
                    replaced.Add(e.DestPath);
                    continue;
                }

                if (WasEditedInPlace(e)) ReportEdit(e);

                // Delete straight out: File.Delete is silent about a file that is already gone, and
                // probing first doubles the syscalls for every entry. It is not silent about a
                // missing parent directory, which is equally "already gone" here.
                try { File.Delete(e.DestPath); }
                catch (DirectoryNotFoundException) { }

                if (e.BackupPath != null && File.Exists(e.BackupPath))
                {
                    File.Move(e.BackupPath, e.DestPath, overwrite: true);
                    TryClearHidden(e.DestPath);
                }
            }
            catch
            {
                // Remembered, not swallowed: a file the game still holds open must keep its record,
                // or the link stays in the game folder with nothing saying it is ours.
                failed.Add(e);
                continue;
            }

            // Both trees: the game folder is left with the directories a mod's files created, and
            // the backup tree with the mirror of them the originals were filed into. Sweeping only
            // the first one leaves a skeleton under the backup root that never shrinks.
            CollectAncestors(e.DestPath, dirsToCheck);
            if (e.BackupPath != null) CollectAncestors(e.BackupPath, dirsToCheck);
        }

        // Said, not surveyed. Working out what is left in the folder needs every mount point that
        // reaches into it to have reverted first, and this driver only knows about one of them.
        _revertedMountPoint = _mountPoint;
        foreach (var e in entries)
        {
            // A replaced destination is left out on purpose: it holds the newer version of a file
            // the profile owns, and the survey is the only thing that can offer to keep it. Counting
            // it as ours is how an edit made through the game's own settings screens ends up
            // shadowed by the older copy on every following mount, without a word.
            if (!replaced.Contains(e.DestPath)) _reverted.Add(e.DestPath);
            if (e.BackupPath != null) _reverted.Add(e.BackupPath);
        }

        // Remove empty directories that were created for mod files, deepest first
        foreach (var dir in dirsToCheck.OrderByDescending(d => d.Length))
        {
            try
            {
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                    Directory.Delete(dir);
            }
            catch { /* best-effort */ }
        }

        if (failed.Count == 0)
        {
            _store.Clear(_mountPoint); // null → clears all
            _isMounted  = false;
            _mountPoint = null;
            return;
        }

        // Something is still deployed. Narrow the stored state down to just those entries so a
        // retry — or the crash recovery on the next launch — knows exactly what is left to undo.
        // In crash-recovery mode (_mountPoint == null) the entries span every mount point and
        // carry no mount point of their own, so the whole set stays: re-reverting an entry that
        // already succeeded is a no-op, losing one is not.
        if (_mountPoint != null)
        {
            _store.Clear(_mountPoint);
            _store.Save(_mountPoint, failed);
        }

        // Thrown, not logged. The caller's retry loop only reacts to IOException, and it never
        // fired before because every failure was absorbed here.
        throw new IOException(
            $"{failed.Count} of {entries.Count} file(s) could not be reverted; " +
            $"first: '{failed[0].DestPath}'");
    }

    private static void CollectAncestors(string path, HashSet<string> into)
    {
        var dir = Path.GetDirectoryName(path);
        while (!string.IsNullOrEmpty(dir))
        {
            into.Add(dir);
            dir = Path.GetDirectoryName(dir);
        }
    }

    /// <summary>
    /// Whether something other than the link this driver deployed is now sitting at the destination:
    /// a platform update, an integrity check, a patcher, or a tool that wrote a temporary file and
    /// renamed it over the mod's.
    ///
    /// An unknown identity — on either side — answers false. A recorded identity is the only
    /// evidence that would justify departing from the normal revert, and its absence is not evidence
    /// of anything.
    /// </summary>
    private bool WasReplaced(HardlinkStateEntry e)
    {
        if (e.Identity == null) return false;

        var now = Identify(e.DestPath);
        return now != null && now != e.Identity;
    }

    /// <summary>
    /// Whether the destination is still the very file that was deployed and that file has changed
    /// since: written through the link rather than over it.
    ///
    /// The two answers are exclusive by construction — the identity either held or it did not — and
    /// they call for opposite dispositions. A replacement is somebody else's file and stays; an
    /// in-place edit is the mod's own file and the link comes out as always, because the edit is
    /// already in the mod folder and taking the link out cannot remove it.
    ///
    /// Only the change time can see this, and only where the platform moves it: on Linux ctime,
    /// which no program can set. Windows has no equivalent to ask for, so there this answers false.
    /// </summary>
    private bool WasEditedInPlace(HardlinkStateEntry e)
    {
        if (e.Identity == null || e.ChangedAt == null) return false;
        if (Identify(e.DestPath) is not { } now || now != e.Identity) return false;

        return FileFacts.ChangedAtUtc(e.DestPath) is { } changed && changed != e.ChangedAt;
    }

    private void ReportEdit(HardlinkStateEntry e)
    {
        _edited.Add(e.RelPath);

        _log?.Invoke(
            $"[VFS] '{e.RelPath}' was written to while it was deployed. The deployed file is the " +
            $"mod's own file, so the change is now part of the mod and every profile using it " +
            $"carries it.");
    }

    /// <summary>
    /// Steps away from a destination this driver no longer owns. The file that took the link's place
    /// is already at the path it belongs at, so the whole disposition is to not touch it — and to
    /// drop the backup, which is the superseded version of a file somebody has since replaced.
    /// </summary>
    private void LeaveInPlace(HardlinkStateEntry e)
    {
        bool restored = e.BackupPath != null && File.Exists(e.BackupPath);
        if (restored)
        {
            // A file of the game, replaced from outside while a mod was standing in for it. That is
            // what a platform update looks like from here, and the only evidence for saying so.
            _rewrittenGameFiles++;
            try { File.Delete(e.BackupPath!); } catch { }
        }

        _log?.Invoke(restored
            ? $"[VFS] '{e.RelPath}' was rewritten by something outside CMM during this session — " +
              $"keeping it and dropping the backup of the older version."
            : $"[VFS] '{e.RelPath}' is no longer the file CMM deployed — leaving it in the game folder.");
    }

    /// <summary>
    /// Where the game's file at <paramref name="destPath"/> goes while a mod stands over it.
    ///
    /// Keyed by the path relative to the mount point, under a root that already names the mount
    /// point: two mount points reaching into the same game hold the same relative path — a Data and
    /// an Other both with a foo.esp — and one tree for both would file the second over the first and
    /// restore the wrong original on the way out.
    /// </summary>
    /// <exception cref="IOException">
    /// The driver was built to revert rather than to mount, and a file needs setting aside.
    /// </exception>
    private string BackupPathFor(string rel, string destPath)
    {
        if (_backupRoot == null)
            throw new IOException(
                $"A game file is in the way and there is nowhere to put it: this driver was built " +
                $"without a backup root.\n" +
                $"  entry: '{rel}'\n" +
                $"  dest:  '{destPath}'");

        return Path.Combine(_backupRoot, rel);
    }

    public void Dispose() => Unmount();

    // ── Link walk ────────────────────────────────────────────────────────────

    /// <param name="createdDirs">
    /// Destination directories already created. <see cref="Directory.CreateDirectory"/> is a syscall
    /// even when the directory is already there, and every file in a mod shares its parent.
    /// </param>
    private static void WalkAndLink(
        HardlinkDriver driver, IFileSystem fs, string relDir, string mountPoint,
        List<HardlinkStateEntry> entries, HashSet<string> createdDirs)
    {
        foreach (var name in fs.ReadDirectory(relDir))
        {
            var rel  = string.IsNullOrEmpty(relDir) ? name : relDir + Path.DirectorySeparatorChar + name;
            var info = fs.GetInfo(rel);
            if (info == null) continue;

            if (info.IsDirectory)
            {
                WalkAndLink(driver, fs, rel, mountPoint, entries, createdDirs);
                continue;
            }

            var physPath = fs.GetPhysicalPath(rel);
            if (physPath == null)
            {
                System.Diagnostics.Debug.WriteLine($"[HardlinkDriver] Skipping archive-backed file '{rel}' — extract the mod to a folder to deploy it.");
                continue;
            }

            var destPath = Path.Combine(mountPoint, rel);

            // physPath may carry a \\?\ long-path prefix; strip it for comparison.
            var physPathNorm = physPath.StartsWith(@"\\?\", StringComparison.Ordinal) ? physPath[4..] : physPath;

            // File is already at the destination (unoverridden base game file) — no action needed.
            if (string.Equals(physPathNorm, destPath, PathComparison))
                continue;

            string destDir = Path.GetDirectoryName(destPath)!;
            if (createdDirs.Add(destDir))
                Directory.CreateDirectory(destDir);

            string? backupPath = null;
            if (File.Exists(destPath))
            {
                // A destination that is already a hard link to this very mod file is this driver's
                // own work, left behind by a session that never got to unmount. Moving it aside
                // would file a mod file away as if it were the player's original — and the next
                // unmount would then "restore" it over the real game file. Adopt it instead: record
                // it so unmount removes it, and leave the link exactly where it is.
                if (driver.IsSameFile(destPath, physPath))
                {
                    entries.Add(new HardlinkStateEntry(
                        rel, destPath, null, driver.Identify(destPath), FileFacts.ChangedAtUtc(destPath)));
                    continue;
                }

                backupPath = driver.BackupPathFor(rel, destPath);
                Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);

                try
                {
                    File.Move(destPath, backupPath, overwrite: true);
                }
                catch (Exception ex)
                {
                    // The raw exception names one path and does not say which role it played, so a
                    // failure here read as "could not find <backup>" — a file that is supposed not
                    // to exist yet. Say what was being moved where, and what was actually on disk.
                    throw new IOException(
                        $"Could not set aside the existing file before linking a mod over it.\n" +
                        $"  entry:      '{rel}'\n" +
                        $"  mount point:'{mountPoint}'\n" +
                        $"  move from:  '{destPath}' (exists now: {File.Exists(destPath)})\n" +
                        $"  move to:    '{backupPath}' (exists now: {File.Exists(backupPath)})\n" +
                        $"  mod source: '{physPath}' (exists now: {File.Exists(physPath)})\n" +
                        $"  reason:     {ex.GetType().Name}: {ex.Message}\n" +
                        Diagnose(destPath, backupPath), ex);
                }

                // POSIX rename(2) is a documented no-op — reporting success — when both names are
                // links to the same inode. So "the move did not throw" does not mean the
                // destination is free. When two mount points deploy over the same physical path,
                // the file the second one sets aside is the link the first one just made, and both
                // names survive: link() then fails EEXIST, and the recorded backup would restore a
                // *mod* file into the game folder on unmount as though it were the original.
                if (File.Exists(destPath))
                    throw new IOException(
                        $"Two mount points are deploying to the same file, and the backup of the " +
                        $"original has already been overwritten.\n" +
                        $"  entry:      '{rel}'\n" +
                        $"  mount point:'{mountPoint}'\n" +
                        $"  dest:       '{destPath}'\n" +
                        $"  mod source: '{physPath}'\n" +
                        $"Refusing to continue: carrying on would record '{backupPath}' as the " +
                        $"game's original file when it is a mod file.\n" +
                        Diagnose(destPath, backupPath));
            }

            // Recorded before deploying, not after. The game file has already been moved aside at
            // this point, so if the link fails the entry is the only thing that knows where the
            // real file went — appending afterwards means a failed deploy strands it permanently.
            entries.Add(new HardlinkStateEntry(rel, destPath, backupPath));

            driver.DeployFile(physPath, destPath, rel);

            // Identity only exists once the file does, and the entry has to be on the list before
            // then. Amending it is what keeps both true.
            entries[^1] = entries[^1] with
            {
                Identity  = driver.Identify(destPath),
                ChangedAt = FileFacts.ChangedAtUtc(destPath),
            };
        }
    }

    // ── Deploy (overridable for testing) ─────────────────────────────────────

    /// <summary>
    /// Deploys <paramref name="sourcePath"/> to <paramref name="destPath"/>.
    /// Tries a hard link first; falls back to File.Copy when source and destination
    /// are on different volumes (Win32 error 17 — ERROR_NOT_SAME_DEVICE).
    /// </summary>
    /// <summary>
    /// Removes a file this driver deployed. Virtual because a file the OS refuses to release is the
    /// case rollback exists for, and reproducing it with real permissions works on one platform and
    /// not the other.
    /// </summary>
    internal virtual void RemoveDeployed(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    internal virtual void DeployFile(string sourcePath, string destPath, string relPath)
    {
        if (Hardlinks.TryLink(sourcePath, destPath, out int errno)) return;

        if (Hardlinks.IsCrossDevice(errno))
        {
            ReportCopyFallback(sourcePath, destPath);
            File.Copy(sourcePath, destPath, overwrite: true);
            return;
        }

        if (OperatingSystem.IsWindows())
            throw new IOException($"CreateHardLink failed for '{relPath}': Win32 error {errno}");

        const int EEXIST = 17;
        if (errno == EEXIST)
            // The caller only reaches here after File.Exists(destPath) came back false, so something
            // is at that name that File.Exists does not count: a directory, a dangling symlink, or
            // an entry created since the check. "errno 17" alone cannot tell those apart, and every
            // occurrence so far has cost an archaeology session to guess at. Say what is there.
            throw new IOException(
                $"link() failed for '{relPath}': errno 17 (EEXIST) — the destination name is already taken.\n" +
                $"  source: '{sourcePath}'\n" +
                $"  dest:   '{destPath}'\n" +
                Describe(destPath));

        throw new IOException($"link() failed for '{relPath}': errno {errno}");
    }

    /// <summary>
    /// Says once per mount that the mod files and the game are on different filesystems, so they are
    /// being copied instead of linked. Silent until now, and the difference is not cosmetic: a copy
    /// costs the disk space of every deployed file, and an edit made to a deployed file no longer
    /// reaches the mod, so it is lost at unmount.
    /// </summary>
    private void ReportCopyFallback(string sourcePath, string destPath)
    {
        if (_reportedCopyFallback) return;
        _reportedCopyFallback = true;

        _log?.Invoke(
            $"[VFS] Cannot hardlink into '{_mountPoint}': the mods are on " +
            $"{FileSystemFactory.DescribeFilesystem(Path.GetDirectoryName(sourcePath))} and the game is on " +
            $"{FileSystemFactory.DescribeFilesystem(Path.GetDirectoryName(destPath))}. " +
            $"Copying instead — this mount takes disk space, and edits made to the deployed files do " +
            $"not reach the mods and are lost on unmount.");
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>Windows paths are case-insensitive; Linux paths are not.</summary>
    private static StringComparison PathComparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    internal static StringComparer PathComparer => OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    /// <summary>
    /// Which file <paramref name="path"/> currently names, or null when that cannot be told.
    ///
    /// Virtual so the rules built on top of it — adoption at mount, the replacement guard at
    /// unmount — can be tested without a filesystem that answers the question. The rules are the
    /// same everywhere; only the answer is platform work.
    /// </summary>
    internal virtual string? Identify(string path) => FileFacts.Identity(path);

    /// <summary>
    /// Whether the two paths name one and the same file on disk — that is, whether one is already
    /// a hard link to the other. Two unknowns are not a match.
    /// </summary>
    internal virtual bool IsSameFile(string a, string b) =>
        Identify(a) is { } idA && Identify(b) is { } idB && idA == idB;

    /// <summary>
    /// Extra detail for a move that failed for no visible reason.
    ///
    /// Read-only on purpose. An earlier version retried the move to see whether the failure was
    /// stable, and undid it when it wasn't — writing to the game folder from inside an error path,
    /// at the exact moment the filesystem is behaving unexpectedly, is the last place to be taking
    /// liberties.
    ///
    /// What it answers: is the string we handed the OS the string we printed (invisible or
    /// non-UTF8 characters do not survive a log line), does the destination directory exist and
    /// hold something under that name already, and what does the source actually look like.
    /// </summary>
    /// <summary>
    /// What is actually sitting at <paramref name="path"/>, in the terms that matter when link(2)
    /// says EEXIST but File.Exists says no: entry kind, and for a regular file the inode and link
    /// count, which is what distinguishes "someone else's file" from "another name for the very
    /// file we are trying to link".
    /// </summary>
    private static string Describe(string path)
    {
        try
        {
            if (Directory.Exists(path))
                return $"  what is there: a DIRECTORY, not a file.\n{Diagnose(path, path)}";

            var info = new FileInfo(path);
            if (!info.Exists)
                // Neither a file nor a directory, yet the name is taken: a dangling symlink, or an
                // entry that appeared between the check and the call.
                return $"  what is there: name taken but neither file nor directory " +
                       $"(dangling symlink, or created since the check).\n" +
                       $"  link target: '{info.LinkTarget ?? "<none>"}'\n{Diagnose(path, path)}";

            return $"  what is there: a regular file, {info.Length} bytes, " +
                   $"last written {info.LastWriteTimeUtc:O}.\n{Diagnose(path, path)}";
        }
        catch (Exception ex) { return $"  (could not inspect the destination: {ex.Message})"; }
    }

    private static string Diagnose(string source, string dest)
    {
        var sb = new System.Text.StringBuilder();
        try
        {
            sb.Append("  from bytes: ").AppendLine(Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(source)));
            sb.Append("  to bytes:   ").AppendLine(Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(dest)));

            var dir = Path.GetDirectoryName(source)!;
            sb.Append("  dest dir:   '").Append(dir).Append("' exists: ").AppendLine(Directory.Exists(dir).ToString());

            // Every entry sharing the stem, dot-prefixed ones included. A "<stem>*" pattern skips
            // exactly the backup names this code creates, which are the ones worth seeing here.
            var stem = Path.GetFileNameWithoutExtension(source);
            var kin = Directory.EnumerateFileSystemEntries(dir)
                               .Select(Path.GetFileName)
                               .Where(n => n != null && n.Contains(stem, PathComparison))
                               .OrderBy(n => n, PathComparer);
            sb.Append("  siblings:   ").AppendLine(string.Join(", ", kin));

            // A directory sitting where the backup should go, or a dangling symlink, both read as
            // "does not exist" to File.Exists while still being in the way of a rename.
            sb.Append("  dest kind:  ").AppendLine(
                File.Exists(dest) ? "file" : Directory.Exists(dest) ? "DIRECTORY" : "absent");

            var info = new FileInfo(source);
            sb.Append("  source:     length ").Append(info.Length)
              .Append(", attributes ").Append(info.Attributes)
              .Append(", last written ").Append(info.LastWriteTimeUtc.ToString("O"));
        }
        catch (Exception ex) { sb.Append("  (diagnosis failed: ").Append(ex.Message).Append(')'); }

        return sb.ToString();
    }

    /// <summary>
    /// Clears what an older version set on a backup it put beside the original. A file restored from
    /// the backup tree never had the attribute, and one restored from a dot-backup still does.
    /// </summary>
    private static void TryClearHidden(string path)
    {
        try { File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.Hidden); }
        catch { }
    }

}
