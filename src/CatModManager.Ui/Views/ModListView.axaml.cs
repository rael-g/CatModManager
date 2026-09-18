using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using CatModManager.Capabilities;
using CatModManager.Theme;
using CatModManager.Ui.Services;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>
/// The middle panel: the command bar that acts on the list, and the list itself. It takes the
/// window's own view model as its data context.
/// </summary>
public partial class ModListView : UserControl
{
    public ModListView()
    {
        InitializeComponent();

        var modsList = this.FindControl<ListBox>("ModsListBox");
        if (modsList != null)
            ListReorder.Attach(modsList, () => ModListReorderSource.For(DataContext));
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void ChangeMountPoint_Click(object? sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (TopLevel.GetTopLevel(this) is not Window owner) return;

        await MountPointPickerDialog.AskAndAssignAsync(owner, vm);
    });
}
