using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CatModManager.Theme;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.Views.Inspector;

namespace CatModManager.Ui.Views;

/// <summary>
/// What CMM puts into its own UI, registered through the same <see cref="IPluginRegistrar"/> a
/// plugin is handed. Called before any plugin loads, so CMM's entries come first.
/// </summary>
public static class BuiltinUi
{
    public static void Register(IPluginRegistrar ui, IModManagerState state)
    {
        foreach (var tab in BuiltinWorkspaceTab.Create()) ui.RegisterWorkspaceTab(tab);
        foreach (var tab in BuiltinInspectorTab.Create()) ui.RegisterInspectorTab(tab);

        ui.RegisterModAction(new OpenModFolderAction());
        foreach (var menu in new BuiltinGroupActions(state, BuiltinGroupActions.AskNameAsync).All)
            ui.RegisterModAction(menu);

        ui.RegisterModAction(new SetModsEnabledAction("Enable",  enabled: true));
        ui.RegisterModAction(new SetModsEnabledAction("Disable", enabled: false));
        ui.RegisterModAction(new ChangeMountPointAction(state, AskMountPointAsync));
        ui.RegisterModAction(new RemoveModsAction(state));
        ui.RegisterModAction(new RescanModsAction(state));
    }

    private static Task<string?> AskMountPointAsync(IReadOnlyList<MountPoint> points, string? currentId) =>
        CmmWindow.Main is { } owner
            ? MountPointPickerDialog.ShowAsync(owner, points, currentId)
            : Task.FromResult<string?>(null);
}
