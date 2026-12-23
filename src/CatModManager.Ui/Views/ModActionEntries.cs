using System.Collections.Generic;
using System.Linq;
using CatModManager.Capabilities;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>Turns the registered mod actions into menu entries bound to one selection.</summary>
internal static class ModActionEntries
{
    public static IReadOnlyList<MenuEntry> For(MainWindowViewModel vm, IReadOnlyList<IModInfo> mods) =>
        Build(vm, vm.ModActions, mods);

    private static IReadOnlyList<MenuEntry> Build(
        MainWindowViewModel vm, IEnumerable<IModActionEntry> actions, IReadOnlyList<IModInfo> mods) =>
        actions.Where(a => a.IsVisible(mods)).Select(a => Build(vm, a, mods)).OfType<MenuEntry>().ToList();

    private static MenuEntry? Build(MainWindowViewModel vm, IModActionEntry entry, IReadOnlyList<IModInfo> mods) =>
        entry switch
        {
            IModActionMenu menu => MenuEntry.Submenu(menu.Label, () => Build(vm, menu.Items(mods), mods))
                                   with { Section = menu.Section },
            IModAction action   => new MenuEntry(action.Label, () => action.IsEnabled(mods),
                                                 () => vm.ModList.Batch(() => action.ExecuteAsync(mods)))
                                   { Section = action.Section },
            _ => null,
        };
}
