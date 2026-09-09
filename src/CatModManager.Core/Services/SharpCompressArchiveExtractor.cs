using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace CatModManager.Core.Services;

/// <summary>Reads every format SharpCompress handles — zip, rar, tar and 7z alike.</summary>
public class SharpCompressArchiveExtractor : IArchiveExtractor
{
    /// <summary>Reads the header only, so it costs one short read per candidate file.</summary>
    public bool CanOpen(string archivePath)
    {
        try
        {
            return File.Exists(archivePath) && ArchiveFactory.IsArchive(archivePath, out _);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Extracts every file in the archive.
    ///
    /// A <em>solid</em> archive — the default for <c>.7z</c> — shares one LZMA2 stream across every
    /// file, so seeking to a file means decoding that stream from the start again, and extracting
    /// per entry costs O(files × archive size): a 708 MB mod with 126 entries took over ten minutes
    /// and was still slowing down, against 4 seconds for the `7z` CLI. Those get one forward pass
    /// through <see cref="IArchive.ExtractAllEntries"/>, which decodes the stream once.
    ///
    /// A zip stores each entry independently, so seeking is free and the per-entry path costs
    /// nothing extra — and it is the only one available, since the forward reader refuses any
    /// archive that is not solid.
    /// </summary>
    public async Task ExtractAsync(string archivePath, string destinationDir, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        await Task.Run(() =>
        {
            // The reader refuses to extract into a directory that is not already there.
            Directory.CreateDirectory(destinationDir);

            using var archive = ArchiveFactory.OpenArchive(archivePath, new ReaderOptions());
            int total = archive.Entries.Count(e => !e.IsDirectory);
            int count = 0;

            var options = new ExtractionOptions { ExtractFullPath = true, Overwrite = true };

            double lastReported = -1;

            // Throttled to whole percentage points, the way the downloader already does it.
            // Progress<T> marshals every report to the UI thread, and the handler there
            // recomputes an aggregate over the mod list and invalidates layout. Reporting once
            // per entry meant a large archive enqueued one such callback per file — tens of
            // thousands of them, for several archives at once. The UI thread could not drain
            // the queue as fast as extraction filled it, so the window stopped responding and
            // the backlog grew until the process was killed for memory.
            void Advance()
            {
                count++;
                if (progress == null || total <= 0) return;

                double pct = (double)count / total * 100;
                if (pct - lastReported >= 1.0 || count == total)
                {
                    progress.Report(pct);
                    lastReported = pct;
                }
            }

            if (archive.IsSolid)
            {
                using var reader = archive.ExtractAllEntries();
                while (reader.MoveToNextEntry())
                {
                    ct.ThrowIfCancellationRequested();
                    if (reader.Entry.IsDirectory) continue;

                    reader.WriteEntryToDirectory(destinationDir, options);
                    Advance();
                }
                return;
            }

            foreach (var entry in archive.Entries)
            {
                ct.ThrowIfCancellationRequested();
                if (entry.IsDirectory) continue;

                entry.WriteToDirectory(destinationDir, options);
                Advance();
            }
        }, ct);
    }

    /// <summary>
    /// The archive's <em>files</em>. Folder entries are deliberately excluded: every caller routes
    /// what it gets here as a file, and the folder tree is already implied by the file paths.
    /// Handing them back let an installer map "Data" onto itself, which InstallModFromMappingAsync
    /// resolves with CopyDirectory — installing the whole subtree a second time, next to the
    /// correctly routed files.
    /// </summary>
    public IEnumerable<string> GetFileList(string archivePath)
    {
        using var archive = ArchiveFactory.OpenArchive(archivePath, new ReaderOptions());
        return archive.Entries
            .Where(e => !e.IsDirectory)
            .Select(e => e.Key.Replace('/', '\\'))
            .ToList();
    }

    public Stream? OpenFileStream(string archivePath, string entryPath)
    {
        // We must return a stream that doesn't depend on the archive being disposed immediately.
        // MemoryStream is safest for small metadata files (FOMOD, etc).
        // For larger files, this interface might need a more complex 'Entry' abstraction.
        
        using var archive = ArchiveFactory.OpenArchive(archivePath, new ReaderOptions());
        var entry = archive.Entries.FirstOrDefault(e => 
            string.Equals(e.Key.Replace('/', '\\'), entryPath.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase));
        
        if (entry == null || entry.IsDirectory) return null;

        var ms = new MemoryStream();
        using (var entryStream = entry.OpenEntryStream())
        {
            entryStream.CopyTo(ms);
        }
        ms.Position = 0;
        return ms;
    }

    /// <summary>
    /// Opens several entries at once, for the same reason <see cref="ExtractAsync"/> splits on
    /// <see cref="IArchive.IsSolid"/>: a solid archive decodes from the start of the block on every
    /// random access, so asking for entries one at a time costs O(entries × archive size).
    /// </summary>
    public IReadOnlyDictionary<string, Stream> OpenFileStreams(string archivePath, IEnumerable<string> entryPaths)
    {
        // Map normalized key → the caller's spelling, so results come back under the paths asked for.
        var wanted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in entryPaths)
            wanted.TryAdd(p.Replace('/', '\\'), p);

        var result = new Dictionary<string, Stream>(StringComparer.OrdinalIgnoreCase);
        if (wanted.Count == 0) return result;

        using var archive = ArchiveFactory.OpenArchive(archivePath, new ReaderOptions());

        if (!archive.IsSolid)
        {
            foreach (var entry in archive.Entries)
            {
                if (entry.IsDirectory) continue;
                if (!wanted.TryGetValue(entry.Key?.Replace('/', '\\') ?? "", out var asked)) continue;

                result[asked] = CopyToMemory(entry.OpenEntryStream());
                if (result.Count == wanted.Count) break;
            }
            return result;
        }

        using var reader = archive.ExtractAllEntries();
        while (reader.MoveToNextEntry())
        {
            if (reader.Entry.IsDirectory) continue;
            if (!wanted.TryGetValue(reader.Entry.Key?.Replace('/', '\\') ?? "", out var asked)) continue;

            result[asked] = CopyToMemory(reader.OpenEntryStream());

            // Nothing left to find: stop decoding the rest of the archive. For a wizard whose
            // images sit near the front, this is the difference between reading a few megabytes
            // and reading the whole gigabyte.
            if (result.Count == wanted.Count) break;
        }

        return result;
    }

    private static MemoryStream CopyToMemory(Stream source)
    {
        var ms = new MemoryStream();
        using (source) source.CopyTo(ms);
        ms.Position = 0;
        return ms;
    }
}
