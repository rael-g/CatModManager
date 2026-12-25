using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CatModManager.Theme;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views.Inspector;
using CatModManager.Ui.Views.Sidebar;

namespace CatModManager.Ui.Views;

/// <summary>
/// What CMM puts into its own UI, registered through the same <see cref="IPluginRegistrar"/> a
/// plugin is handed. Called before any plugin loads, so CMM's entries come first.
/// </summary>
public static class BuiltinUi
{
    /// <param name="shell">Asked for only when an entry is shown or used, never while registering.</param>
    public static void Register(
        IPluginRegistrar ui, IModManagerState state, IDownloads downloads, IRecipeExport recipes,
        Func<MainWindowViewModel> shell,
        IPluginLogger log)
    {
        var openFolder       = new OpenModFolderAction();
        var changeMountPoint = new ChangeMountPointAction(state, AskMountPointAsync);
        var remove           = new RemoveModsAction(state);
        var tools            = new ToolsTabViewModel(state);

        new BuiltinMenus(state, recipes, shell, tools).Register(ui);

        foreach (var tab in BuiltinWorkspaceTab.Create(state, downloads, log)) ui.RegisterWorkspaceTab(tab);
        foreach (var tab in BuiltinInspectorTab.Create(
                     new InfoTabViewModel(state, openFolder, changeMountPoint, remove),
                     new FilesTabViewModel(state, () => shell().ManageDecisions?.Invoke() ?? Task.CompletedTask, log),
                     tools,
                     new LogTabViewModel(state)))
            ui.RegisterInspectorTab(tab);

        foreach (var section in BuiltinSidebarSection.Create(state)) ui.RegisterSidebarSection(section);
        ui.RegisterSidebarAction(new BuiltinSidebarAction("BROWSE PLUGINS", "⊞",
            () => WorkspaceActions.BrowsePluginsAsync(shell())));

        ui.RegisterModAction(openFolder);
        foreach (var menu in new BuiltinGroupActions(state, BuiltinGroupActions.AskNameAsync).All)
            ui.RegisterModAction(menu);

        ui.RegisterModAction(new SetModsEnabledAction("Enable",  enabled: true));
        ui.RegisterModAction(new SetModsEnabledAction("Disable", enabled: false));
        ui.RegisterModAction(changeMountPoint);
        ui.RegisterModAction(remove);
        ui.RegisterModAction(new RescanModsAction(state));
    }

    private static Task<string?> AskMountPointAsync(IReadOnlyList<MountPoint> points, string? currentId) =>
        CmmWindow.Main is { } owner
            ? MountPointPickerDialog.ShowAsync(owner, points, currentId)
            : Task.FromResult<string?>(null);
}
