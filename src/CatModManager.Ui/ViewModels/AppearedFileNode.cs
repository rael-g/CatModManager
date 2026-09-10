using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CatModManager.Core.Models;
using CatModManager.VirtualFileSystem;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// A file or folder that turned up in the game folder during the session, and what the user has said
/// should become of it.
///
/// A folder has no disposition of its own: it shows what its children agree on, and null when they
/// do not — or when nobody has decided yet. Setting one on a folder sets it on everything under it,
/// which is what lets a cache of a thousand files be answered with one click and one exception.
/// </summary>
public partial class AppearedFileNode : ObservableObject
{
    /// <summary>Path relative to the mount point. Empty on the root, which is the mount point itself.</summary>
    public string RelPath { get; }

    public string Name { get; }
    public bool   IsDirectory => Children.Count > 0;

    public ObservableCollection<AppearedFileNode> Children { get; } = [];

    /// <summary>Bytes in this file, or in everything under this folder.</summary>
    public long Size { get; private set; }

    /// <summary>One for a file; how many files are under it for a folder.</summary>
    public int FileCount { get; private set; }

    private AppearedFileNode? _parent;
    private FileDisposition?  _disposition;

    /// <summary>
    /// What is to become of this. Null is the answer nobody gave — the file stays where it is and
    /// comes back next session, which is the only disposition that destroys nothing.
    /// </summary>
    public FileDisposition? Disposition
    {
        get => _disposition;
        set
        {
            Apply(value);
            _parent?.Recompute();
        }
    }

    /// <summary>
    /// The disposition as three radio buttons see it. A row is bound to the three, and unchecking is
    /// something only picking another one does — clearing a choice is not an offer the dialog makes.
    /// </summary>
    public bool IsCapture { get => Is(FileDisposition.Capture); set => Pick(FileDisposition.Capture, value); }
    public bool IsDiscard { get => Is(FileDisposition.Discard); set => Pick(FileDisposition.Discard, value); }
    public bool IsIgnore  { get => Is(FileDisposition.Ignore);  set => Pick(FileDisposition.Ignore,  value); }

    private bool Is(FileDisposition d) => _disposition == d;

    private void Pick(FileDisposition d, bool chosen)
    {
        if (chosen) Disposition = d;
    }

    /// <summary>How the row reads: "2 file(s), 4,0 MB" for a folder, the size alone for a file.</summary>
    public string Details => IsDirectory
        ? $"{FileCount} file(s), {MountScan.Bytes(Size)}"
        : MountScan.Bytes(Size);

    public AppearedFileNode(string relPath, string name)
    {
        RelPath = relPath;
        Name    = name;
    }

    /// <summary>
    /// The files as a tree, under a root standing for the mount point. Paths are normalized the same
    /// way the decision memory normalizes them, so what is shown and what is recorded agree.
    /// </summary>
    public static AppearedFileNode Build(IEnumerable<AppearedFile> files, string rootName)
    {
        var root = new AppearedFileNode("", rootName);

        foreach (var file in files)
        {
            var segments = FileDecisionSet.Normalize(file.RelPath).Split('/');
            var node     = root;

            for (int i = 0; i < segments.Length; i++)
            {
                var path  = string.Join('/', segments.Take(i + 1));
                var child = node.Children.FirstOrDefault(c => c.Name == segments[i]);

                if (child == null)
                {
                    child = new AppearedFileNode(path, segments[i]) { _parent = node };
                    node.Children.Add(child);
                }

                node = child;
            }

            node.Size      = file.Size;
            node.FileCount = 1;
        }

        root.Total();
        root.Sort();
        return root;
    }

    /// <summary>
    /// The decisions to record, folded to the shallowest path that carries them: a folder everything
    /// under which was answered the same way is one decision, not one per file. Undecided branches
    /// yield nothing.
    ///
    /// The root never folds. A decision on it would read as a standing rule over the whole game
    /// folder, covering files nobody has seen — and answering for what was on screen is the only
    /// thing the user did.
    /// </summary>
    public IEnumerable<FileDecision> Decisions() =>
        RelPath.Length == 0 ? Children.SelectMany(c => c.Fold()) : Fold();

    private IEnumerable<FileDecision> Fold()
    {
        if (_disposition is { } d)
        {
            yield return new FileDecision(RelPath, d);
            yield break;
        }

        foreach (var decision in Children.SelectMany(c => c.Fold()))
            yield return decision;
    }

    private void Apply(FileDisposition? disposition)
    {
        Set(disposition);
        foreach (var child in Children) child.Apply(disposition);
    }

    private void Set(FileDisposition? disposition)
    {
        if (!SetProperty(ref _disposition, disposition, nameof(Disposition))) return;

        OnPropertyChanged(nameof(IsCapture));
        OnPropertyChanged(nameof(IsDiscard));
        OnPropertyChanged(nameof(IsIgnore));
    }

    /// <summary>What the children agree on, or null when they do not. Folders only reflect.</summary>
    private void Recompute()
    {
        var first = Children[0]._disposition;
        var agreed = Children.All(c => c._disposition == first) ? first : null;

        Set(agreed);
        _parent?.Recompute();
    }

    private void Total()
    {
        if (Children.Count == 0) return;

        Size      = 0;
        FileCount = 0;

        foreach (var child in Children)
        {
            child.Total();
            Size      += child.Size;
            FileCount += child.FileCount;
        }
    }

    /// <summary>Folders first and largest first: what is worth a decision is what takes up room.</summary>
    private void Sort()
    {
        var ordered = Children.OrderByDescending(c => c.IsDirectory)
                              .ThenByDescending(c => c.Size)
                              .ThenBy(c => c.Name, System.StringComparer.Ordinal)
                              .ToList();

        Children.Clear();
        foreach (var child in ordered) { Children.Add(child); child.Sort(); }
    }
}
