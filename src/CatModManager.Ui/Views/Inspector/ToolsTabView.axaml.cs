using Avalonia.Controls;
using Avalonia.Interactivity;
using CatModManager.Ui.ViewModels;
using CatModManager.Theme;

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
    private void BrowseTool_Click(object? sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is not MainWindowViewModel vm) return;

        if (await CmmPick.FileAsync(this, "Select Tool Executable",
                [CmmPick.Executables, CmmPick.AnyFile]) is { } picked)
            vm.Tools.SetExecutable(picked);
    });

    /// <summary>
    /// A field in the tool editor was left, or the checkbox toggled. The bindings already wrote the
    /// value into the tool — this is what persists it, and clears any stale launch error.
    /// </summary>
    private void ToolField_Changed(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm) vm.Tools.NotifyEdited();
    }
}
