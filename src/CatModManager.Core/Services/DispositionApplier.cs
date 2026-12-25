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
    /// <summary>
    /// How many files a recorded rule may move without the user being asked again. A rule is written
    /// over a folder and then answers for everything that ever lands in it, so a wrong survey is
    /// carried out in full and in silence.
    /// </summary>
    public const int SilentCaptureLimit = 500;

    private readonly IFileDecisionMemory _memory;
    private readonly ILogService         _log;

    private readonly FileMover _mover;

    public DispositionApplier(IFileDecisionMemory memory, ILogService log, FileMover? mover = null)
    {
        _mover  = mover ?? new FileMover();
        _memory = memory;
        _log    = log;
    }

    public async Task<DispositionOutcome> ApplyAsync(
        long gameId, string mountPoint, string captureRoot, IReadOnlyList<AppearedFile> appeared)
    {
        var decisions = await _memory.LoadAsync(gameId);

        int captured = 0, ignored = 0, notCaptured = 0, copiedOnly = 0;
        var undecided = new List<AppearedFile>();
        var emptied   = new List<string>();

        int toCapture = appeared.Count(f => decisions.For(f.RelPath) == FileDisposition.Capture);
        bool tooMany  = toCapture > SilentCaptureLimit;

        if (tooMany)
            _log.Log($"[VFS] {toCapture} file(s) in '{mountPoint}' match a recorded Capture rule, " +
                     $"which is more than one session's leavings. None of them are moved: they are " +
                     $"put up for review instead.");

        foreach (var file in appeared)
        {
            var source = Path.Combine(mountPoint, file.RelPath);

            switch (decisions.For(file.RelPath))
            {
                case FileDisposition.Capture when tooMany:
                    undecided.Add(file);
                    break;

                case FileDisposition.Capture when captureRoot.Length == 0:
                    _log.Log($"[VFS] '{file.RelPath}' is recorded as Capture, but no overwrite folder " +
                             $"is configured. Leaving it in the game folder, still pending.");
                    undecided.Add(file);
                    notCaptured++;
                    break;

                case FileDisposition.Capture:
                    switch (Capture(source, Path.Combine(captureRoot, file.RelPath)))
                    {
                        case CaptureResult.Moved:
                            captured++;
                            emptied.Add(source);
                            break;

                        case var left when File.Exists(source):
                            if (left == CaptureResult.CopiedOnly) copiedOnly++;
                            undecided.Add(file);
                            notCaptured++;
                            break;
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

        EmptyFolders.PruneAbove(mountPoint, emptied);

        if (captured > 0)
            _log.Log($"[VFS] {captured} file(s) captured in '{mountPoint}', " +
                     $"by decisions recorded earlier.");

        return new DispositionOutcome(captured, ignored, undecided, notCaptured, copiedOnly);
    }

    private enum CaptureResult { Moved, CopiedOnly, Failed }

    private CaptureResult Capture(string source, string destination)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (_mover.Move(source, destination, overwrite: true)) return CaptureResult.Moved;

            _log.LogError($"[VFS] '{source}' was copied into the capture folder but could not be " +
                          "removed from the game folder.");
            return CaptureResult.CopiedOnly;
        }
        catch (Exception ex)
        {
            _log.LogError($"[VFS] Could not capture '{source}'. Leaving it where it is.", ex);
            return CaptureResult.Failed;
        }
    }

}
