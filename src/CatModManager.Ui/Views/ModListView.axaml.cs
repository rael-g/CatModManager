using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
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
            DropSelectedHeadings(modsList);

            if (DataContext is MainWindowViewModel vm)
                vm.ModList.SelectedMods = modsList.SelectedItems?.OfType<Mod>().ToList() ?? new List<Mod>();
        };

        if (modsList.ContextMenu is { } menu)
            menu.Opening += (_, _) =>
            {
                if (DataContext is MainWindowViewModel vm)
                    ContributedMenuHost.Fill(vm, menu, ModActionEntries.For(vm, vm.ModList.ActionTargets.ToList()));
            };
    }

    /// <summary>
    /// Unselects any heading a range selection swept up. A heading names a group and owns nothing,
    /// so a bulk action must never find one among its targets.
    /// </summary>
    private static void DropSelectedHeadings(ListBox list)
    {
        if (list.SelectedItems is not { } selected) return;

        foreach (var heading in selected.OfType<ModGroupHeader>().ToList())
            selected.Remove(heading);
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void EnabledCheckBox_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && sender is CheckBox { DataContext: Mod mod } box)
            vm.ModList.SetEnabledFromRow(mod, box.IsChecked == true);
    }

    private void ChangeMountPoint_Click(object? sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (TopLevel.GetTopLevel(this) is not Window owner) return;

        await MountPointPickerDialog.AskAndAssignAsync(owner, vm);
    });
}
