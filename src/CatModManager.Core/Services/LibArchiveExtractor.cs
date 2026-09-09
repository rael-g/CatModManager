using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using LibArchive.Net;

namespace CatModManager.Core.Services;

/// <summary>
/// Extraction through libarchive, the same engine behind bsdtar.
///
/// It reads forward only: there is no entry table to seek into, so every operation here is one pass
/// from the start of the file. That suits a solid archive, where seeking would decode the block
/// again anyway, and costs a zip nothing worth measuring.
///
/// Reading headers is cheap even so — 2717 entries of a 338 MB solid 7z take about 11 ms — so the
/// size of the job is known before any of it is done.
/// </summary>
public sealed class LibArchiveExtractor : IArchiveExtractor
{
    /// <summary>
    /// Opens the file and looks for a first entry.
    ///
    /// The entry matters: libarchive accepts a zero-byte file as an archive with nothing in it, and
    /// a download that was cut short is exactly that. Without this check a truncated file appears in
    /// the list as an installable mod.
    /// </summary>
    public bool CanOpen(string archivePath)
    {
        try
        {
            using var reader = new LibArchiveReader(archivePath);
            foreach (var _ in reader.Entries()) return true;
            return false;
        }
        catch
        {
            return false;
        }
    }

    public async Task ExtractAsync(string archivePath, string destinationDir, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        await Task.Run(() =>
        {
            Directory.CreateDirectory(destinationDir);
            string root = Path.GetFullPath(destinationDir);

            long total = 0;
            using (var headers = new LibArchiveReader(archivePath))
                foreach (var entry in headers.Entries())
                    if (!entry.IsDirectory) total += entry.LengthBytes ?? 0;

            long written = 0;
            double lastReported = -1;
            var buffer = new byte[1 << 20];

            using var reader = new LibArchiveReader(archivePath);
            foreach (var entry in reader.Entries())
            {
                ct.ThrowIfCancellationRequested();
                if (entry.IsDirectory) continue;

                string? target = ResolveWithin(root, entry.Name);
                if (target == null) continue;

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);

                using (var source = entry.Stream)
                using (var file = new FileStream(target, FileMode.Create, FileAccess.Write))
                {
                    int read;
                    while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        file.Write(buffer, 0, read);
                        written += read;

                        // Throttled to whole percentage points: Progress<T> marshals every report to
                        // the UI thread, which recomputes an aggregate over the mod list and
                        // invalidates layout for each one.
                        if (progress == null || total <= 0) continue;
                        double pct = (double)written / total * 100;
                        if (pct - lastReported >= 1.0)
                        {
                            progress.Report(pct);
                            lastReported = pct;
                        }
                    }
                }
            }

            if (progress != null && total > 0) progress.Report(100);
        }, ct);
    }

    public IEnumerable<string> GetFileList(string archivePath)
    {
        var files = new List<string>();
        using var reader = new LibArchiveReader(archivePath);
        foreach (var entry in reader.Entries())
            if (!entry.IsDirectory)
                files.Add(entry.Name.Replace('/', '\\'));
        return files;
    }

    public Stream? OpenFileStream(string archivePath, string entryPath)
    {
        var opened = OpenFileStreams(archivePath, [entryPath]);
        return opened.TryGetValue(entryPath, out var stream) ? stream : null;
    }

    public IReadOnlyDictionary<string, Stream> OpenFileStreams(string archivePath, IEnumerable<string> entryPaths)
    {
        // Map normalized key → the caller's spelling, so results come back under the paths asked for.
        var wanted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in entryPaths) wanted.TryAdd(p.Replace('/', '\\'), p);

        var result = new Dictionary<string, Stream>(StringComparer.OrdinalIgnoreCase);
        if (wanted.Count == 0) return result;

        using var reader = new LibArchiveReader(archivePath);
        foreach (var entry in reader.Entries())
        {
            if (entry.IsDirectory) continue;
            if (!wanted.TryGetValue(entry.Name.Replace('/', '\\'), out var asked)) continue;

            var ms = new MemoryStream();
            using (var source = entry.Stream) source.CopyTo(ms);
            ms.Position = 0;
            result[asked] = ms;

            // Nothing left to find: stop decoding the rest. For a wizard whose images sit near the
            // front, this is the difference between reading a few megabytes and the whole gigabyte.
            if (result.Count == wanted.Count) break;
        }

        return result;
    }

    /// <summary>
    /// Where an entry may be written, or null if it asked to land outside the destination.
    ///
    /// libarchive hands entry names over verbatim, <c>../../</c> and all, and writing one of those
    /// puts an archive's contents anywhere the process can reach. Every caller of this class feeds
    /// it files downloaded from the internet.
    /// </summary>
    private static string? ResolveWithin(string root, string entryName)
    {
        string relative = entryName.Replace('\\', '/').TrimStart('/');
        if (relative.Length == 0) return null;

        string full = Path.GetFullPath(Path.Combine(root, relative));
        string fence = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;

        return full.StartsWith(fence, StringComparison.Ordinal) ? full : null;
    }
}
