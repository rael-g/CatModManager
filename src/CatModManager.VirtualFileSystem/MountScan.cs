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
    string MountPoint, IReadOnlyList<AppearedFile> Appeared, int RewrittenGameFiles);

/// <summary>
/// What turned up in the mount point while the mods were deployed there — the caches, logs, backups
/// and dumps that mods and their tools leave in the game folder and nobody removes.
///
/// Reports only. Nothing here writes, moves or deletes.
/// </summary>
public static class MountScan
{
    /// <summary>
    /// Files under <paramref name="mountPoint"/> that arrived at their name after
    /// <paramref name="since"/> and are not in <paramref name="ours"/>.
    ///
    /// A file that already existed and was rewritten in place arrives again by this measure, so it
    /// is included. That is a false positive for "new", and the reason nothing acts on this list on
    /// its own.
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

        foreach (var path in Directory.EnumerateFiles(mountPoint, "*", options))
        {
            if (ours.Contains(path)) continue;
            if (skipping.Any(s => path.StartsWith(s, StringComparison.Ordinal))) continue;

            var arrived = FileFacts.ChangedAtUtc(path);
            if (arrived == null || arrived < since) continue;

            long size;
            try { size = new FileInfo(path).Length; }
            catch { continue; }

            found.Add(new AppearedFile(Path.GetRelativePath(mountPoint, path), size));
        }

        return found;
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
            yield return $"{ordered[i].Key} — {ordered[i].Value.Count} file(s), {Bytes(ordered[i].Value.Bytes)}";

        if (ordered.Count > directories)
            yield return $"and {ordered.Count - directories} more director(ies)";
    }

    public static string Bytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double n = bytes;
        int u = 0;
        while (n >= 1024 && u < units.Length - 1) { n /= 1024; u++; }
        return u == 0 ? $"{bytes} B" : $"{n:0.#} {units[u]}";
    }
}
