using Avalonia.Controls;
using Avalonia.Interactivity;
using CatModManager.Ui.ViewModels;
using CatModManager.Theme;

namespace CatModManager.Ui.Views.Inspector;

public partial class ToolsTabView : UserControl
{
    public ToolsTabView() => InitializeComponent();

    /// <summary>Fills the selected tool's command from a file dialog, for the tools that are files.</summary>
    private void BrowseTool_Click(object? sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is not ToolsTabViewModel vm) return;

        if (await CmmPick.FileAsync(this, "Select Tool Executable",
                [CmmPick.Executables, CmmPick.AnyFile]) is { } picked)
            vm.SetExecutable(picked);
    });

    /// <summary>
    /// A field in the tool editor was left, or the checkbox toggled. The bindings already wrote the
    /// value into the tool — this is what persists it, and clears any stale launch error.
    /// </summary>
    private void ToolField_Changed(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ToolsTabViewModel vm) vm.Save();
    }
}
