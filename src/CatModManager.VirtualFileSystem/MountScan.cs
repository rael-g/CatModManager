using CatModManager.PluginSdk;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CatModManager.VirtualFileSystem;

/// <summary>Something in the mount point that CMM neither deployed nor found there.</summary>
/// <param name="RelPath">Where it is, relative to the mount point.</param>
public sealed record AppearedFile(string RelPath, long Size);

/// <summary>What one mount point looked like once the session's links were taken out of it.</summary>
/// <param name="RewrittenGameFiles">
/// Files of the game that something outside CMM replaced during the session. Evidence of a platform
/// update, and the only thing that earns a warning about one.
/// </param>
public sealed record MountAftermath(
    string MountPoint, IReadOnlyList<AppearedFile> Appeared, int RewrittenGameFiles)
{
    /// <summary>The game the mount was deployed for. Zero when nothing recorded one.</summary>
    public long GameId { get; init; }
}

/// <summary>
/// What turned up in the mount point while the mods were deployed there — the caches, logs, backups
/// and dumps that mods and their tools leave in the game folder and nobody removes.
///
/// Reports only. Nothing here writes, moves or deletes.
/// </summary>
public static class MountScan
{
    /// <summary>
    /// The files under <paramref name="mountPoint"/>, relative to it, before anything is deployed
    /// there. A mount point that does not exist yet holds none.
    /// </summary>
    /// <param name="ours">Absolute paths CMM has deployed and not taken back out.</param>
    /// <param name="skip">Folders under the mount point that are CMM's own.</param>
    /// <exception cref="IOException">When the folder cannot be listed.</exception>
    public static List<string> Names(
        string mountPoint, IEnumerable<string> ours, IReadOnlyList<string>? skip = null)
    {
        if (!Directory.Exists(mountPoint)) return [];

        var deployed = new HashSet<string>(ours, HardlinkDriver.PathComparer);

        return FilesOutside(mountPoint, skip)
            .Where(path => !deployed.Contains(path))
            .Select(path => Path.GetRelativePath(mountPoint, path))
            .Where(relative => !PartialCopy.Holds(relative))
            .ToList();
    }

    /// <summary>
    /// Files under <paramref name="mountPoint"/> that arrived at their name after
    /// <paramref name="since"/>, or are a <see cref="PartialCopy"/> left behind, and are not in
    /// <paramref name="ours"/>.
    ///
    /// A file that already existed and was replaced or rewritten arrives again by this measure, so
    /// it is included. Telling it from an addition takes the <see cref="Names"/> from before the
    /// mount, in <paramref name="ours"/>.
    /// </summary>
    /// <param name="ours">Absolute paths CMM put there itself, links and backups alike.</param>
    /// <param name="skip">
    /// Folders under the mount point that are CMM's own — the mod library and the downloads default
    /// to living inside the game folder, and a scan that walks into them offers the whole library as
    /// files somebody left behind.
    /// </param>
    public static List<AppearedFile> Since(
        string mountPoint, DateTime since, ISet<string> ours, IReadOnlyList<string>? skip = null)
    {
        var found = new List<AppearedFile>();

        foreach (var path in FilesOutside(mountPoint, skip))
        {
            if (ours.Contains(path)) continue;

            var relative = Path.GetRelativePath(mountPoint, path);
            var arrived = FileFacts.ArrivedAtUtc(path);
            if (!PartialCopy.Holds(relative) && (arrived == null || arrived < since)) continue;

            long size;
            try { size = new FileInfo(path).Length; }
            catch { continue; }

            found.Add(new AppearedFile(relative, size));
        }

        return found;
    }

    private static IEnumerable<string> FilesOutside(string mountPoint, IReadOnlyList<string>? skip)
    {
        var skipping = (skip ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)) + Path.DirectorySeparatorChar)
            .ToList();

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible    = true,
            AttributesToSkip      = 0,
        };

        return Directory.EnumerateFiles(mountPoint, "*", options)
            .Where(path => !skipping.Any(s => path.StartsWith(s, StringComparison.Ordinal)));
    }

    /// <summary>
    /// The scan folded into one line per directory, largest first. A cache folder is thousands of
    /// files and one fact; listing it file by file buries the single log line next to it that is
    /// worth reading.
    /// </summary>
    public static IEnumerable<string> Summarize(IReadOnlyList<AppearedFile> found, int directories = 10)
    {
        var byDir = new Dictionary<string, (int Count, long Bytes)>(StringComparer.Ordinal);

        foreach (var f in found)
        {
            var dir = Path.GetDirectoryName(f.RelPath);
            var key = string.IsNullOrEmpty(dir) ? "." : dir;
            var (count, bytes) = byDir.TryGetValue(key, out var acc) ? acc : (0, 0L);
            byDir[key] = (count + 1, bytes + f.Size);
        }

        var ordered = new List<KeyValuePair<string, (int Count, long Bytes)>>(byDir);
        ordered.Sort((a, b) => b.Value.Bytes.CompareTo(a.Value.Bytes));

        for (int i = 0; i < ordered.Count && i < directories; i++)
            yield return $"{ordered[i].Key} — {ordered[i].Value.Count} file(s), {FileSize.Text(ordered[i].Value.Bytes)}";

        if (ordered.Count > directories)
            yield return $"and {ordered.Count - directories} more director(ies)";
    }
}
