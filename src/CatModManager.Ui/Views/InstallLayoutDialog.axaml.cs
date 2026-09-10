using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using CatModManager.Core.Models;

namespace CatModManager.Ui.Views;

/// <summary>
/// Asks, for one archive, which folder is the mod root and where the mod mounts.
///
/// It asks every time rather than only when a guess looks shaky. Guessing needs a list of folder
/// names that mean "this is the root" — a list that is per game, ages, and decides silently when it
/// is wrong. Asking needs only the archive's own contents, so no part of CMM has to know anything
/// about any game: the user says what a mod is.
///
/// The mod packed correctly is one keypress, because the archive itself starts selected.
/// </summary>
public partial class InstallLayoutDialog : Window
{
    private InstallLayoutChoice? _choice;

    public InstallLayoutDialog() : this(null) { }

    public InstallLayoutDialog(InstallLayoutRequest? request)
    {
        InitializeComponent();

        var tree      = this.FindControl<TreeView>("FolderTree")!;
        var mountBox  = this.FindControl<ComboBox>("MountPointBox")!;
        var sourceText = this.FindControl<TextBlock>("SourceText")!;

        if (request != null)
        {
            sourceText.Text = Path.GetFileName(Path.TrimEndingDirectorySeparator(request.SourcePath));

            var root = BuildItem(request.Tree, isRoot: true);
            tree.ItemsSource = new[] { root };
            tree.SelectedItem = root;

            mountBox.ItemsSource = request.MountPoints;
            mountBox.DisplayMemberBinding = new Avalonia.Data.Binding(nameof(MountPointDef.Name));
            mountBox.SelectedItem =
                request.MountPoints.FirstOrDefault(mp => mp.Id == request.DefaultMountPointId)
                ?? request.MountPoints.FirstOrDefault();
        }

        this.FindControl<Button>("CancelBtn")!.Click += (_, _) => Close();
        this.FindControl<Button>("InstallBtn")!.Click += (_, _) =>
        {
            var node = (tree.SelectedItem as TreeViewItem)?.Tag as ArchiveNode;
            _choice = new InstallLayoutChoice(node?.Path ?? "", (mountBox.SelectedItem as MountPointDef)?.Id);
            Close();
        };
    }

    /// <summary>The dialog's answer, or null when it was cancelled or closed.</summary>
    public static async Task<InstallLayoutChoice?> AskAsync(Window owner, InstallLayoutRequest request)
    {
        var dialog = new InstallLayoutDialog(request);
        await dialog.ShowDialog(owner);
        return dialog._choice;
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
