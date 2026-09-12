using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views.Inspector;

public partial class ToolsTabView : UserControl
{
    public ToolsTabView() => InitializeComponent();

    /// <summary>
    /// Adds an empty tool for the editor to fill in, rather than opening a file dialog.
    ///
    /// A tool is not always a file: on Linux one usually has to be started through something else —
    /// "steam" with a rungameid argument, or a wine invocation. A picker can only name a file, which
    /// cannot express that, and it is also where arguments and "mount first" are set.
    /// </summary>
    private void AddTool_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm) vm.Tools.AddBlankTool();
    }

    /// <summary>Fills the selected tool's command from a file dialog, for the tools that are files.</summary>
    private async void BrowseTool_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (TopLevel.GetTopLevel(this) is not { } top) return;

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Tool Executable",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Executables") { Patterns = new[] { "*.exe" } },
                new FilePickerFileType("All Files")   { Patterns = new[] { "*.*"   } }
            }
        });
        if (files.Count >= 1)
            vm.Tools.SetExecutable(files[0].Path.LocalPath);
    }

    /// <summary>
    /// A field in the tool editor was left, or the checkbox toggled. The bindings already wrote the
    /// value into the tool — this is what persists it, and clears any stale launch error.
    /// </summary>
    private void ToolField_Changed(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm) vm.Tools.NotifyEdited();
    }
}
