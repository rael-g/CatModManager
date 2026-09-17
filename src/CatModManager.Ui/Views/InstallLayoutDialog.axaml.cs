using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>
/// Asks, for one archive, which folder is the mod root and where the mod mounts.
///
/// It asks every time rather than only when a guess looks shaky. Guessing needs a list of folder
/// names that mean "this is the root" — a list that is per game, ages, and decides silently when it
/// is wrong. Asking needs only the archive's own contents, so no part of CMM has to know anything
/// about any game: the user says what a mod is.
///
/// The mod packed correctly is one keypress, because the archive itself starts selected. Selecting a
/// second folder is how an archive holding two separate things becomes two mods.
/// </summary>
public partial class InstallLayoutDialog : Window
{
    private readonly ObservableCollection<InstallRootRow> _rows = new();
    private readonly IReadOnlyList<MountPointDef> _mountPoints = [];
    private readonly MountPointDef? _defaultMountPoint;
    private readonly string _archiveName = "Mod";

    private readonly TreeView _tree;
    private readonly CheckBox _separate;
    private readonly TextBlock _mergeHint;

    /// <summary>The folders the user picked, in the order they picked them, which decides overrides.</summary>
    private readonly List<ArchiveNode> _order = [];

    private InstallLayoutChoice? _choice;
    private bool _pruning;

    public InstallLayoutDialog() : this(null) { }

    public InstallLayoutDialog(InstallLayoutRequest? request)
    {
        InitializeComponent();

        _tree        = this.FindControl<TreeView>("FolderTree")!;
        _separate    = this.FindControl<CheckBox>("SeparateMods")!;
        _mergeHint   = this.FindControl<TextBlock>("MergeHint")!;
        var rootRows = this.FindControl<ItemsControl>("RootRows")!;

        rootRows.ItemsSource = _rows;

        if (request != null)
        {
            _mountPoints = request.MountPoints;
            _defaultMountPoint = request.MountPoints.FirstOrDefault(mp => mp.Id == request.DefaultMountPointId)
                              ?? request.MountPoints.FirstOrDefault();

            _archiveName = request.SuggestedName;
            this.FindControl<TextBlock>("SourceText")!.Text = _archiveName;

            var root = BuildItem(request.Tree, isRoot: true);
            _tree.ItemsSource = new[] { root };
            _tree.SelectedItem = root;
        }

        _tree.SelectionChanged += (_, e) => { TrackOrder(e); if (!DropOverlapping(e)) RebuildRows(); };
        _separate.IsCheckedChanged += (_, _) => ShowMergeState();
        RebuildRows();

        this.FindControl<Button>("CancelBtn")!.Click += (_, _) => Close();
        this.FindControl<Button>("InstallBtn")!.Click += (_, _) =>
        {
            if (_rows.Count > 0)
                _choice = new InstallLayoutChoice(_rows.Select(r => r.ToRoot()).ToList(), Merging);
            Close();
        };
    }

    /// <summary>The folders offered for the user to point at.</summary>
    internal TreeView FolderTreeView => _tree;

    /// <summary>The default: several folders become one mod.</summary>
    private bool Merging => _separate.IsChecked != true;

    /// <summary>
    /// Selection order, which the tree does not keep: it reports what is selected, not when. Order is
    /// what decides overrides, so it is tracked from the events rather than read back afterwards.
    /// </summary>
    private void TrackOrder(SelectionChangedEventArgs e)
    {
        foreach (var node in e.RemovedItems.OfType<TreeViewItem>().Select(i => i.Tag).OfType<ArchiveNode>())
            _order.RemoveAll(n => n.Path == node.Path);

        foreach (var node in e.AddedItems.OfType<TreeViewItem>().Select(i => i.Tag).OfType<ArchiveNode>())
            if (!_order.Any(n => n.Path == node.Path)) _order.Add(node);
    }

    /// <summary>The folders that would become mods if Install were pressed now.</summary>
    internal IReadOnlyList<string> SelectedRootPaths => _rows.Select(r => r.Path).ToList();

    /// <summary>The dialog's answer, or null when it was cancelled or closed.</summary>
    public static async Task<InstallLayoutChoice?> AskAsync(Window owner, InstallLayoutRequest request)
    {
        var dialog = new InstallLayoutDialog(request);
        await dialog.ShowDialog(owner);
        return dialog._choice;
    }

    /// <summary>
    /// A folder and a folder inside it cannot both be mod roots: everything under the inner one would
    /// install twice, once on its own and once as part of the outer one. The folder just clicked wins
    /// and the overlapping selection is dropped — clicking inside the archive replaces "the archive as
    /// it came" instead of the click doing nothing.
    /// </summary>
    /// <returns>True when it changed the selection, which raises this event again.</returns>
    private bool DropOverlapping(SelectionChangedEventArgs e)
    {
        if (_pruning || _tree.SelectedItems == null) return false;

        var added = e.AddedItems.OfType<TreeViewItem>().Select(i => i.Tag).OfType<ArchiveNode>().ToList();
        if (added.Count == 0) return false;

        var overlapping = _tree.SelectedItems.OfType<TreeViewItem>()
            .Where(i => i.Tag is ArchiveNode node && added.Any(a => a.Path != node.Path && Overlaps(a.Path, node.Path)))
            .ToList();

        if (overlapping.Count == 0) return false;

        _pruning = true;
        try { foreach (var item in overlapping) _tree.SelectedItems.Remove(item); }
        finally { _pruning = false; }

        RebuildRows();
        return true;
    }

    /// <summary>True when one of these folders holds the other. An empty path is the archive itself.</summary>
    private static bool Overlaps(string a, string b) =>
        a.Length == 0 || b.Length == 0 ||
        a.StartsWith(b + '\\', StringComparison.OrdinalIgnoreCase) ||
        b.StartsWith(a + '\\', StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// One row per selected folder, keeping the name and mount point already typed into a row that
    /// is still selected — retyping a name because a second folder was clicked is the dialog fighting
    /// the user.
    /// </summary>
    private void RebuildRows()
    {
        var selected = (_tree.SelectedItems ?? new List<object>())
            .OfType<TreeViewItem>()
            .Select(i => i.Tag)
            .OfType<ArchiveNode>()
            .ToList();

        _order.RemoveAll(n => selected.All(s => s.Path != n.Path));
        foreach (var node in selected)
            if (!_order.Any(n => n.Path == node.Path)) _order.Add(node);

        var kept = _rows.ToDictionary(r => r.Path, r => r);
        _rows.Clear();

        foreach (var node in _order)
        {
            var row = kept.TryGetValue(node.Path, out var existing)
                ? existing
                : new InstallRootRow(node.Path, _archiveName, _mountPoints, _defaultMountPoint);

            row.Position = _rows.Count + 1;
            _rows.Add(row);
        }

        ShowMergeState();
    }

    /// <summary>
    /// Says on screen what the picks add up to: which one is the mod, which ones fold into it, and
    /// that the last pick is the one that wins a file two of them both carry.
    /// </summary>
    private void ShowMergeState()
    {
        bool merging = Merging && _rows.Count > 1;

        _separate.IsVisible  = _rows.Count > 1;
        _mergeHint.IsVisible = merging;
        _mergeHint.Text      = merging
            ? $"One mod, built in this order. A file in more than one folder comes from {_rows.Count}."
            : "";

        foreach (var row in _rows)
        {
            row.IsOwnMod = !merging || row.Position == 1;
            row.Propose(NameFor(row.Path, sharingTheList: !merging && _rows.Count > 1));
        }
    }

    /// <summary>
    /// One mod carries the archive's name. Two cannot both carry it, so each takes the folder it came
    /// from — "MyENB" and "MyENB — Optional" rather than two rows spelled the same.
    /// </summary>
    private string NameFor(string path, bool sharingTheList)
    {
        string folder = path.Split('\\').LastOrDefault() ?? "";
        return !sharingTheList || folder.Length == 0 ? _archiveName : $"{_archiveName} — {folder}";
    }

    /// <summary>
    /// Only the first level is expanded. A deep archive expanded whole is a wall of folders, and the
    /// answer is nearly always at the top.
    /// </summary>
    private static TreeViewItem BuildItem(ArchiveNode node, bool isRoot = false)
    {
        var item = new TreeViewItem
        {
            Tag        = node,
            Header     = isRoot ? $"(the archive as it came) — {node.TotalFileCount} files"
                                : $"{node.Name} — {node.TotalFileCount} files",
            IsExpanded = isRoot,
        };

        foreach (var child in node.Children) item.Items.Add(BuildItem(child));
        return item;
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
