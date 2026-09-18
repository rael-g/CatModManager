using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using CatModManager.Capabilities;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using CatModManager.Theme;
using CatModManager.Ui.Plugins;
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
        if (modsList == null) return;

        ListReorder.Attach(modsList, () => ModListReorderSource.For(DataContext));

        modsList.SelectionChanged += (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm)
                vm.ModList.SelectedMods = modsList.SelectedItems?.OfType<Mod>().ToList() ?? new List<Mod>();
        };

        if (modsList.ContextMenu is { } menu)
            menu.Opening += (_, _) => RebuildPluginContextMenuItems(menu);
    }

    /// <summary>
    /// Refills the contributed half of the context menu from the mod under the pointer. Built on
    /// opening rather than kept: which actions apply is a question about the selection.
    /// </summary>
    private void RebuildPluginContextMenuItems(ContextMenu menu)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        IModInfo? mod = vm.ModList.SelectedMod != null ? new ModInfoAdapter(vm.ModList.SelectedMod) : null;

        _ = ContributedMenuHost.Fill(vm, menu, mod == null
            ? []
            : vm.PluginModContextActions
                .Where(a => a.IsVisible(mod))
                .Select(a => new MenuEntry(a.Label, () => true, () => a.ExecuteAsync(mod))));
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void ChangeMountPoint_Click(object? sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (TopLevel.GetTopLevel(this) is not Window owner) return;

        await MountPointPickerDialog.AskAndAssignAsync(owner, vm);
    });
}
