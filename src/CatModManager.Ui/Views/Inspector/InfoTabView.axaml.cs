using Avalonia.Controls;
using Avalonia.Interactivity;
using CatModManager.Theme;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views.Inspector;

public partial class InfoTabView : UserControl
{
    public InfoTabView() => InitializeComponent();

    private void ChangeMountPoint_Click(object? sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is MainWindowViewModel vm) await ModActionEntries.RunAsync<ChangeMountPointAction>(vm);
    });

    private void OpenFolder_Click(object? sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is MainWindowViewModel vm) await ModActionEntries.RunAsync<OpenModFolderAction>(vm);
    });

    private void RemoveMod_Click(object? sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is MainWindowViewModel vm) await ModActionEntries.RunAsync<RemoveModsAction>(vm);
    });
}
