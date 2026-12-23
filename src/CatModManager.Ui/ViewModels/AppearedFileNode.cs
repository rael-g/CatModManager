using System.Collections.Generic;
using System.Linq;
using CatModManager.Capabilities;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// A file or folder that turned up in the game folder during the session, and what the user has said
/// should become of it.
///
/// Answering a folder answers everything under it, which is what lets a cache of a thousand files be
/// answered with one click and one exception. A folder never adopts what its children happen to
/// agree on: a decision on a folder is a standing rule over paths nobody has seen yet, and only the
/// user asking for one makes it one.
/// </summary>
public class AppearedFileNode : FileTreeNode
{
    private FileDisposition? _disposition;
    private bool             _answered;

    /// <summary>
    /// What is to become of this. Null is the answer nobody gave — the file stays where it is and
    /// comes back next session, which is the only disposition that destroys nothing.
    /// </summary>
    public FileDisposition? Disposition
    {
        get => _disposition;
        set
        {
            Answer(value);
            (Parent as AppearedFileNode)?.Reconsider();
        }
    }

    /// <summary>
    /// The disposition as the radio buttons see it. A row is bound to both, and unchecking is
    /// something only picking the other one does — clearing a choice is not an offer the dialog makes.
    /// </summary>
    public bool IsCapture { get => Is(FileDisposition.Capture); set => Pick(FileDisposition.Capture, value); }
    public bool IsIgnore  { get => Is(FileDisposition.Ignore);  set => Pick(FileDisposition.Ignore,  value); }

    private bool Is(FileDisposition d) => _disposition == d;

    private void Pick(FileDisposition d, bool chosen)
    {
        if (chosen) Disposition = d;
    }

    /// <summary>How the row reads: "2 file(s), 4,0 MB" for a folder, the size alone for a file.</summary>
    public override string Details => IsDirectory
        ? $"{FileCount} file(s), {FileSize.Text(Size)}"
        : FileSize.Text(Size);

    public AppearedFileNode(string relPath, string name) : base(relPath, name) { }

    private IEnumerable<AppearedFileNode> Kids => Children.Cast<AppearedFileNode>();

    /// <summary>
    /// The files as a tree, under a root standing for the mount point.
    /// </summary>
    public static AppearedFileNode Build(IEnumerable<AppearedFile> files, string rootName) =>
        Build(files.Select(f => (FileDecisionSet.Normalize(f.RelPath), f.Size)),
              rootName,
              (relPath, name) => new AppearedFileNode(relPath, name));

    /// <summary>
    /// The decisions to record, folded to the shallowest path the user actually answered: a folder
    /// answered as a folder is one decision, not one per file. Rows answered one by one stay one by
    /// one, even when they all say the same thing. Undecided branches yield nothing.
    ///
    /// The root never folds. A decision on it would read as a standing rule over the whole game
    /// folder, covering files nobody has seen — and answering for what was on screen is the only
    /// thing the user did.
    /// </summary>
    public IEnumerable<FileDecision> Decisions() =>
        RelPath.Length == 0 ? Kids.SelectMany(c => c.Fold()) : Fold();

    private IEnumerable<FileDecision> Fold()
    {
        if (_answered && _disposition is { } d)
        {
            yield return new FileDecision(RelPath, d);
            yield break;
        }

        foreach (var decision in Kids.SelectMany(c => c.Fold()))
            yield return decision;
    }

    private void Answer(FileDisposition? disposition)
    {
        Set(disposition);
        _answered = disposition is not null;

        foreach (var child in Kids) child.Answer(disposition);
    }

    private void Set(FileDisposition? disposition)
    {
        if (!SetProperty(ref _disposition, disposition, nameof(Disposition))) return;

        OnPropertyChanged(nameof(IsCapture));
        OnPropertyChanged(nameof(IsIgnore));
    }

    /// <summary>
    /// A folder stops claiming an answer the moment anything under it stops matching it, so that the
    /// exception is recorded instead of being swallowed by the rule it contradicts.
    /// </summary>
    private void Reconsider()
    {
        if (_answered && !AgreesWith(_disposition))
        {
            Set(null);
            _answered = false;
        }

        (Parent as AppearedFileNode)?.Reconsider();
    }

    private bool AgreesWith(FileDisposition? disposition) => IsDirectory
        ? Kids.All(c => c.AgreesWith(disposition))
        : _disposition == disposition;
}
