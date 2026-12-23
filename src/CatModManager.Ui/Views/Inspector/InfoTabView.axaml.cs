using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using CatModManager.Theme;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views.Inspector;

public partial class InfoTabView : UserControl
{
    public InfoTabView() => InitializeComponent();

    /// <summary>Leaving the field is what writes its text into the mod.</summary>
    private void Field_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
        e.Handled = true;
    }

    private void ChangeMountPoint_Click(object? sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is InfoTabViewModel vm) await vm.ChangeMountPointAsync();
    });

    private void OpenFolder_Click(object? sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is InfoTabViewModel vm) await vm.OpenFolderAsync();
    });

    private void RemoveMod_Click(object? sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is InfoTabViewModel vm) await vm.RemoveAsync();
    });
}
