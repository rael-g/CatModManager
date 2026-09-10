using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Core.Services;

/// <summary>Applies the decision memory to the game folder. See <see cref="IDispositionApplier"/>.</summary>
public class DispositionApplier : IDispositionApplier
{
    private readonly IFileDecisionMemory _memory;
    private readonly ILogService         _log;

    public DispositionApplier(IFileDecisionMemory memory, ILogService log)
    {
        _memory = memory;
        _log    = log;
    }

    public async Task<DispositionOutcome> ApplyAsync(
        long gameId, string mountPoint, string captureRoot, IReadOnlyList<AppearedFile> appeared)
    {
        var decisions = await _memory.LoadAsync(gameId);

        int captured = 0, discarded = 0, ignored = 0;
        var undecided = new List<AppearedFile>();
        var emptied   = new List<string>();

        foreach (var file in appeared)
        {
            var source = Path.Combine(mountPoint, file.RelPath);

            switch (decisions.For(file.RelPath))
            {
                case FileDisposition.Capture when captureRoot.Length == 0:
                    // Nowhere to capture to. Leaving the file in the game folder is the honest
                    // outcome; moving it somewhere nobody named is not.
                    _log.Log($"[VFS] '{file.RelPath}' is recorded as Capture, but no overwrite folder " +
                             $"is configured. Leaving it in the game folder.");
                    break;

                case FileDisposition.Capture:
                    if (Capture(source, Path.Combine(captureRoot, file.RelPath)))
                    {
                        captured++;
                        emptied.Add(source);
                    }
                    break;

                case FileDisposition.Discard:
                    if (Discard(source, file))
                    {
                        discarded++;
                        emptied.Add(source);
                    }
                    break;

                case FileDisposition.Ignore:
                    ignored++;
                    break;

                case null:
                    undecided.Add(file);
                    break;
            }
        }

        PruneEmptyFolders(mountPoint, emptied);

        if (captured > 0 || discarded > 0)
            _log.Log($"[VFS] {captured} file(s) captured and {discarded} deleted in '{mountPoint}', " +
                     $"by decisions recorded earlier.");

        return new DispositionOutcome(captured, discarded, ignored, undecided);
    }

    private bool Capture(string source, string destination)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Move(source, destination, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            _log.Log($"[VFS] Could not capture '{source}': {ex.Message}. Leaving it where it is.");
            return false;
        }
    }

    /// <summary>
    /// Deletes, and says what it deleted. Discard is the one answer with no way back and it runs
    /// without asking again, so the log line is the only record that it happened.
    /// </summary>
    private bool Discard(string source, AppearedFile file)
    {
        try
        {
            File.Delete(source);
            _log.Log($"[VFS] Deleted '{file.RelPath}' ({MountScan.Bytes(file.Size)}) — recorded as Discard.");
            return true;
        }
        catch (Exception ex)
        {
            _log.Log($"[VFS] Could not delete '{source}': {ex.Message}. Leaving it where it is.");
            return false;
        }
    }

    /// <summary>
    /// Takes away the directories emptied by what was just moved or deleted, deepest first, stopping
    /// at the mount point — a game folder left holding the skeleton of a cache is the mess this was
    /// supposed to clear.
    /// </summary>
    private static void PruneEmptyFolders(string mountPoint, IReadOnlyList<string> touched)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(mountPoint));

        var candidates = new HashSet<string>();

        foreach (var path in touched)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            while (!string.IsNullOrEmpty(dir) && dir.Length > root.Length)
            {
                candidates.Add(dir);
                dir = Path.GetDirectoryName(dir);
            }
        }

        foreach (var dir in candidates.OrderByDescending(d => d.Length))
        {
            try
            {
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                    Directory.Delete(dir);
            }
            catch { }
        }
    }
}
