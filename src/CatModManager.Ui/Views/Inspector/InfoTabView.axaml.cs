using Avalonia.Controls;
using Avalonia.Interactivity;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views.Inspector;

public partial class InfoTabView : UserControl
{
    public InfoTabView() => InitializeComponent();

    private async void ChangeMountPoint_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && TopLevel.GetTopLevel(this) is Window owner)
            await MountPointPickerDialog.AskAndAssignAsync(owner, vm);
    }
}
