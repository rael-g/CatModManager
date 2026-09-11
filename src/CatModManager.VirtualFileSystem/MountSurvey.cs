using System;
using System.Collections.Generic;
using System.IO;

namespace CatModManager.VirtualFileSystem;

/// <param name="Since">When this mount began — anything that arrived at its name earlier was not left by it.</param>
/// <param name="RewrittenGameFiles">Files of the game something outside CMM replaced while it was up.</param>
/// <param name="Ours">
/// Folders inside the mount point that belong to CMM — the mod library and the downloads, which
/// default to living inside the game folder.
/// </param>
/// <param name="StillUnanswered">
/// What earlier sessions found here and nobody answered. Carried forward so a row left blank is
/// asked about again instead of quietly becoming a file of the game.
/// </param>
public sealed record RevertedMount(
    string MountPoint,
    DateTime Since,
    int RewrittenGameFiles,
    IReadOnlyList<string>? Ours = null,
    IReadOnlyList<AppearedFile>? StillUnanswered = null);

/// <summary>
/// Works out what a session left in the folders it was deployed into, across every mount point at
/// once.
///
/// At once because mount points nest: a game root and its Data folder are two mount points over one
/// directory tree, and a file deployed by the outer one sits inside the inner one. Asked mount point
/// by mount point, each answer names the other's links as foreign — and the first to be asked is
/// answered while the second is still fully deployed.
/// </summary>
public static class MountSurvey
{
    /// <param name="ours">
    /// Every absolute path CMM deployed and has taken back out, from all mount points, links and
    /// backups alike.
    /// </param>
    /// <returns>
    /// One entry per mount point that has something left in it. A file is attributed to the deepest
    /// mount point containing it, which is the one whose overwrite folder puts it back where it is.
    /// </returns>
    public static List<MountAftermath> Run(
        IReadOnlyList<RevertedMount> mounts, IReadOnlyCollection<string> ours, Action<string>? log = null)
    {
        // Deepest first, so a file under a nested mount point is claimed by it before the mount
        // point above ever sees it. Claimed paths join the exclusion set on the way out.
        var deepestFirst = new List<RevertedMount>(mounts);
        deepestFirst.Sort((a, b) => b.MountPoint.Length.CompareTo(a.MountPoint.Length));

        var spokenFor = new HashSet<string>(ours, HardlinkDriver.PathComparer);
        var results   = new List<MountAftermath>();

        foreach (var mount in deepestFirst)
        {
            List<AppearedFile> found;
            try { found = MountScan.Since(mount.MountPoint, mount.Since, spokenFor, mount.Ours); }
            catch (Exception ex)
            {
                log?.Invoke($"[VFS] Could not survey '{mount.MountPoint}' after unmounting: {ex.Message}");
                continue;
            }

            // What an earlier session found and nobody answered. Dropped if it is no longer on disk:
            // the game deletes its own leftovers, and asking about a file that is gone is noise.
            var alreadyFound = new HashSet<string>(found.Select(f => f.RelPath), HardlinkDriver.PathComparer);
            foreach (var old in mount.StillUnanswered ?? [])
                if (!alreadyFound.Contains(old.RelPath) &&
                    File.Exists(Path.Combine(mount.MountPoint, old.RelPath)))
                    found.Add(old);

            foreach (var f in found)
                spokenFor.Add(Path.Combine(mount.MountPoint, f.RelPath));

            if (found.Count == 0) continue;

            long total = 0;
            foreach (var f in found) total += f.Size;

            log?.Invoke($"[VFS] {found.Count} file(s) appeared in '{mount.MountPoint}' during this " +
                        $"session ({MountScan.Bytes(total)}).");

            foreach (var line in MountScan.Summarize(found))
                log?.Invoke($"[VFS]   {line}");

            results.Add(new MountAftermath(mount.MountPoint, found, mount.RewrittenGameFiles));
        }

        return results;
    }
}
