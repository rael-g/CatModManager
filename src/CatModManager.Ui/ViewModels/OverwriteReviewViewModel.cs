using System.Collections.Generic;
using System.Linq;
using CatModManager.Core.Models;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// The review of what the session left in the game folder: one tree, three dispositions per row, and
/// the answers folded up into as few decisions as they can be.
///
/// Only files nobody has ruled on reach here. In a settled setup that is nothing at all, and the
/// dialog never opens — the memory exists so this stops happening, not so it happens prettily.
/// </summary>
public class OverwriteReviewViewModel
{
    public AppearedFileNode Root { get; }

    /// <summary>How many files the session left, and how much room they take.</summary>
    public int  FileCount => Root.FileCount;
    public long TotalSize => Root.Size;

    /// <summary>
    /// Whether to warn that this may have been a platform update. Only shown when something was
    /// observed — a permanent warning is one the user learns to skip.
    /// </summary>
    public bool WarnAboutRewrites => RewrittenGameFiles > 0;

    /// <summary>Files of the game that something outside CMM rewrote during the session.</summary>
    public int RewrittenGameFiles { get; }

    public OverwriteReviewViewModel(IReadOnlyList<AppearedFile> appeared, string mountPoint,
                                    int rewrittenGameFiles = 0)
    {
        Root               = AppearedFileNode.Build(appeared, mountPoint);
        RewrittenGameFiles = rewrittenGameFiles;
    }

    /// <summary>Sets one disposition on every row, for the user to then change the exceptions.</summary>
    public void ApplyToAll(FileDisposition disposition) => Root.Disposition = disposition;

    /// <summary>
    /// What to record. A row left undecided produces nothing: it stays where it is and is asked
    /// about again, which is the answer that cannot destroy anything.
    /// </summary>
    public IReadOnlyList<FileDecision> Decisions() => Root.Decisions().ToList();
}
