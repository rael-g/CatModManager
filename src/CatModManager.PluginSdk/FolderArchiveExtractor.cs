using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CatModManager.PluginSdk;

/// <summary>
/// Reads an already-extracted folder through the archive interface, so an installer that inspects
/// an archive can inspect a folder with the same code.
///
/// Every path here means a directory, not a file: <c>archivePath</c> is the folder to read from,
/// and entry paths are relative to it.
/// </summary>
public sealed class FolderArchiveExtractor : IArchiveExtractor
{
    /// <summary>A directory, since that is what every path here means.</summary>
    public bool CanOpen(string archivePath) => Directory.Exists(archivePath);

    public IEnumerable<string> GetFileList(string archivePath) =>
        Directory.Exists(archivePath)
            ? Directory.EnumerateFiles(archivePath, "*", SearchOption.AllDirectories)
                       .Select(f => Path.GetRelativePath(archivePath, f).Replace('/', '\\'))
                       .ToList()
            : [];

    public Stream? OpenFileStream(string archivePath, string entryPath)
    {
        string full = Resolve(archivePath, entryPath);
        return File.Exists(full) ? File.OpenRead(full) : null;
    }

    public IReadOnlyDictionary<string, Stream> OpenFileStreams(string archivePath, IEnumerable<string> entryPaths)
    {
        var result = new Dictionary<string, Stream>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entryPaths)
        {
            var stream = OpenFileStream(archivePath, entry);
            if (stream != null) result[entry] = stream;
        }
        return result;
    }

    public async Task ExtractAsync(string archivePath, string destinationDir, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        await Task.Run(() =>
        {
            var files = GetFileList(archivePath).ToList();
            int done = 0;

            foreach (var entry in files)
            {
                ct.ThrowIfCancellationRequested();

                string destination = Resolve(destinationDir, entry);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(Resolve(archivePath, entry), destination, true);

                if (files.Count > 0) progress?.Report(++done / (double)files.Count * 100);
            }
        }, ct);
    }

    private static string Resolve(string root, string entryPath) =>
        Path.Combine(root, entryPath.Replace('\\', Path.DirectorySeparatorChar)
                                    .Replace('/', Path.DirectorySeparatorChar));
}
