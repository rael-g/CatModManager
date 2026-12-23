using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Capabilities;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>Turns the registered mod actions into menu entries bound to one selection.</summary>
internal static class ModActionEntries
{
    public static IReadOnlyList<MenuEntry> For(MainWindowViewModel vm) => Build(vm, vm.ModActions, Targets(vm));

    /// <summary>Runs one registered action on the mod the inspector is showing.</summary>
    public static async Task RunAsync<T>(MainWindowViewModel vm) where T : IModAction
    {
        if (vm.Inspector.Mod is not { } mod) return;

        foreach (var action in vm.ModActions.OfType<T>())
            await ContributedMenuHost.InvokeAsync(vm, Build(vm, action, [mod])!);
    }

    /// <summary>
    /// The mods selected in the list, or the capture folder the inspector is showing when the list
    /// has nothing selected.
    /// </summary>
    private static IReadOnlyList<IModInfo> Targets(MainWindowViewModel vm) =>
        vm.ModList.ActionTargets is { Count: > 0 } selected ? selected.ToList()
        : vm.Inspector.Mod is { } inspected                 ? [inspected]
        : [];

    private static IReadOnlyList<MenuEntry> Build(
        MainWindowViewModel vm, IEnumerable<IModActionEntry> actions, IReadOnlyList<IModInfo> mods) =>
        actions.Where(a => a.IsVisible(mods)).Select(a => Build(vm, a, mods)).OfType<MenuEntry>().ToList();

    private static MenuEntry? Build(MainWindowViewModel vm, IModActionEntry entry, IReadOnlyList<IModInfo> mods) =>
        entry switch
        {
            IModActionMenu menu => MenuEntry.Submenu(menu.Label, () => Build(vm, menu.Items(mods), mods))
                                   with { Section = menu.Section },
            IModAction action   => new MenuEntry(action.Label, () => action.IsEnabled(mods),
                                                 () => vm.Library.Batch(() => action.ExecuteAsync(mods)))
                                   { Section = action.Section, IsDestructive = action.IsDestructive },
            _ => null,
        };
}
