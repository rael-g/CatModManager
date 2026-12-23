using CatModManager.PluginSdk;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.Views.Inspector;

namespace CatModManager.Ui.Views;

/// <summary>
/// What CMM puts into its own UI, registered through the same <see cref="IPluginRegistrar"/> a
/// plugin is handed. Called before any plugin loads, so CMM's entries come first.
/// </summary>
public static class BuiltinUi
{
    public static void Register(IPluginRegistrar ui)
    {
        foreach (var tab in BuiltinWorkspaceTab.Create()) ui.RegisterWorkspaceTab(tab);
        foreach (var tab in BuiltinInspectorTab.Create()) ui.RegisterInspectorTab(tab);

        ui.RegisterModAction(new OpenModFolderAction());
        ui.RegisterModAction(new SetModsEnabledAction("Enable",  enabled: true));
        ui.RegisterModAction(new SetModsEnabledAction("Disable", enabled: false));
    }
}
