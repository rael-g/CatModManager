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

    private InstallLayoutChoice? _choice;
    private bool _pruning;

    public InstallLayoutDialog() : this(null) { }

    public InstallLayoutDialog(InstallLayoutRequest? request)
    {
        InitializeComponent();

        _tree        = this.FindControl<TreeView>("FolderTree")!;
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

        _tree.SelectionChanged += (_, e) => { if (!DropOverlapping(e)) RebuildRows(); };
        RebuildRows();

        this.FindControl<Button>("CancelBtn")!.Click += (_, _) => Close();
        this.FindControl<Button>("InstallBtn")!.Click += (_, _) =>
        {
            if (_rows.Count > 0) _choice = new InstallLayoutChoice(_rows.Select(r => r.ToRoot()).ToList());
            Close();
        };
    }

    /// <summary>The folders offered for the user to point at.</summary>
    internal TreeView FolderTreeView => _tree;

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

        var kept = _rows.ToDictionary(r => r.Path, r => r);
        _rows.Clear();

        foreach (var node in selected)
        {
            if (kept.TryGetValue(node.Path, out var existing)) { _rows.Add(existing); continue; }

            _rows.Add(new InstallRootRow(node.Path, NameFor(node, selected.Count),
                                         _mountPoints, _defaultMountPoint));
        }
    }

    /// <summary>
    /// One mod carries the archive's name. Two cannot both carry it, so each takes the folder it came
    /// from — "MyENB" and "MyENB — Optional" rather than two rows spelled the same.
    /// </summary>
    private string NameFor(ArchiveNode node, int selectionCount) =>
        selectionCount <= 1 || node.Name.Length == 0
            ? _archiveName
            : $"{_archiveName} — {node.Name}";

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
