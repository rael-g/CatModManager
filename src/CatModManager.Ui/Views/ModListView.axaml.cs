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
                RebuildGroupMenuItems();
                RebuildPluginContextMenuItems(menu);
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

    /// <summary>
    /// Refills the three group submenus from the groups in use. Built on opening rather than kept:
    /// a group exists only while a mod points at it, so the list is never settled.
    /// </summary>
    private void RebuildGroupMenuItems()
    {
        if (DataContext is not MainWindowViewModel vm) return;

        var list   = vm.ModList;
        var inUse  = list.GroupFilter.Choices.Select(c => c.Name).ToList();
        var chosen = list.ActionTargets;

        Fill("MainGroupMenu",  inUse, list.SetMainGroupOnSelectionCommand,
             new MenuItem { Header = "New group...", Command = list.SetNewMainGroupOnSelectionCommand });

        Fill("JoinGroupMenu",  inUse.Where(g => chosen.Any(m => !m.Groups.Contains(g, StringComparer.OrdinalIgnoreCase))),
             list.JoinGroupOnSelectionCommand);

        Fill("LeaveGroupMenu", inUse.Where(g => chosen.Any(m => m.Groups.Contains(g, StringComparer.OrdinalIgnoreCase))),
             list.LeaveGroupOnSelectionCommand);

        void Fill(string name, IEnumerable<string> groups, ICommand command, MenuItem? tail = null)
        {
            if (this.FindControl<MenuItem>(name) is not { } menu) return;

            var items = groups
                .Select(g => (object)new MenuItem { Header = g, Command = command, CommandParameter = g })
                .ToList();

            if (tail != null)
            {
                if (items.Count > 0) items.Add(new Separator());
                items.Add(tail);
            }

            menu.ItemsSource = items;
            menu.IsEnabled   = items.Count > 0 && chosen.Count > 0;
        }
    }

    /// <summary>
    /// Refills the contributed half of the context menu from the mod under the pointer. Built on
    /// opening rather than kept: which actions apply is a question about the selection.
    /// </summary>
    private void RebuildPluginContextMenuItems(ContextMenu menu)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        IModInfo? mod = vm.ModList.SelectedMod;

        _ = ContributedMenuHost.Fill(vm, menu, mod == null
            ? []
            : vm.PluginModContextActions
                .Where(a => a.IsVisible(mod))
                .Select(a => new MenuEntry(a.Label, () => true, () => a.ExecuteAsync(mod))));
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
