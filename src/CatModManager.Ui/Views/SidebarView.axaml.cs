using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using CatModManager.Theme;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>
/// The left panel: which game, which profile, the three actions that get used while working, and the
/// shortcuts the plugins contribute. It takes the window's own view model as its data context.
/// </summary>
public partial class SidebarView : UserControl
{
    public SidebarView() => InitializeComponent();

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void AddModFromArchive_Click(object sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is MainWindowViewModel vm) await WorkspaceActions.AddModFromArchiveAsync(this, vm);
    });

    private void AddModFromFolder_Click(object sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is MainWindowViewModel vm) await WorkspaceActions.AddModFromFolderAsync(this, vm);
    });

    private void BrowsePlugins_Click(object sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is MainWindowViewModel vm) await WorkspaceActions.BrowsePluginsAsync(this, vm);
    });
}
