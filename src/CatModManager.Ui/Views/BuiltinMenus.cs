using System;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CatModManager.Theme;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>
/// The entries CMM puts in its own top menus. What the open session can do goes through
/// <see cref="IModManagerState"/>; <paramref name="shell"/> is for managing CMM itself, such as
/// adding a game or a profile, which is not offered to plugins.
/// </summary>
internal sealed class BuiltinMenus(
    IModManagerState state, IRecipeExport recipes, Func<MainWindowViewModel> shell, ToolsTabViewModel tools)
{
    public void Register(IPluginRegistrar ui)
    {
        File(ui);
        Game(ui);
        Profile(ui);
        Tools(ui);
    }

    private void File(IPluginRegistrar ui)
    {
        ui.RegisterMenuAction("File", new MenuSubmenu("Add Mod", () =>
        [
            new MenuAction("From _Archive…", () => WorkspaceActions.AddModFromArchiveAsync(state)),
            new MenuAction("From _Folder…",  () => WorkspaceActions.AddModFromFolderAsync(state)),
        ]) { Section = "mods" });
        ui.RegisterMenuAction("File", new MenuAction("_Rescan Mods Folder", state.RescanModsAsync) { Section = "mods" });

        ui.RegisterMenuAction("File", new MenuSubmenu("Open Folder", () => shell().FolderTargets
            .Select(t => new MenuAction(t.Label, () => shell().OpenFolderTargetCommand.ExecuteAsync(t))))
            { Section = "folders" });

        ui.RegisterMenuAction("File", new MenuAction("E_xit", Do(() => CmmWindow.Main?.Close())) { Section = "exit" });
    }

    private void Game(IPluginRegistrar ui)
    {
        ui.RegisterMenuAction("Game", new MenuSubmenu("_Add Game", () =>
        [
            new MenuAction("_Auto Detect…",       () => shell().GameManager.AddGame(GameAddMethod.Detect)),
            new MenuAction("Select _Executable…", () => shell().GameManager.AddGame(GameAddMethod.Executable)),
            new MenuAction("Select _Folder…",     () => shell().GameManager.AddGame(GameAddMethod.Folder)),
        ]) { Section = "manage" });
        ui.RegisterMenuAction("Game", new MenuAction("_Edit Game…", EditGameAsync) { Section = "manage" });
        ui.RegisterMenuAction("Game", new MenuAction("Re_move Game", () => shell().GameManager.DeleteGame()) { Section = "manage" });

        ui.RegisterMenuAction("Game", new MenuSubmenu("_Switch To", () => state.Games
            .Select(g => new MenuAction(Literal(g.Name), () => state.SwitchGameAsync(g.Id)))) { Section = "switch" });

        ui.RegisterMenuAction("Game", new MenuAction(
            () => state.IsMounted ? "Unmount" : "Mount",
            () => state.IsMounted ? state.UnmountAsync() : state.MountAsync()) { Section = "run" });
        ui.RegisterMenuAction("Game", new MenuAction("_Launch Game", state.LaunchGameAsync) { Section = "run" });

        ui.RegisterMenuAction("Game", new MenuAction("Manage File _Decisions…",
            () => shell().ManageDecisions?.Invoke() ?? Task.CompletedTask) { Section = "decisions" });
    }

    private void Profile(IPluginRegistrar ui)
    {
        ui.RegisterMenuAction("Profile", new MenuAction("_New Profile", () => shell().ProfileManager.NewProfile()) { Section = "edit" });
        ui.RegisterMenuAction("Profile", new MenuAction("D_uplicate Profile", () => shell().ProfileManager.DuplicateProfile())
        {
            Section = "edit",
            ToolTip = "A new profile with this one's mods, already enabled and in the same order.",
        });
        ui.RegisterMenuAction("Profile", new MenuAction("_Rename Profile", () => shell().ProfileManager.RenameProfile()) { Section = "edit" });

        ui.RegisterMenuAction("Profile", new MenuAction("_Import Recipe…",
            () => WorkspaceActions.ImportRecipeAsync(shell()), () => state.Games.Any(g => g.IsOpen)) { Section = "recipe" });

        ui.RegisterMenuAction("Profile", new MenuAction("_Export Recipe…",
            () => WorkspaceActions.ExportRecipeAsync(recipes), () => state.Games.Any(g => g.IsOpen)) { Section = "recipe" });

        ui.RegisterMenuAction("Profile", new MenuAction("_Delete Profile", () => shell().ProfileManager.DeleteProfile()) { Section = "delete" });

        ui.RegisterMenuAction("Profile", new MenuSubmenu("_Switch To", () => state.Profiles
            .Select(p => new MenuAction(Literal(p.Name), () => state.SwitchProfileAsync(p.Id)))) { Section = "switch" });
    }

    private void Tools(IPluginRegistrar ui)
    {
        ui.RegisterMenuAction("Tools", new MenuAction("Add _Tool…", Do(tools.AddTool)) { Section = "tools" });

        ui.RegisterMenuAction("Tools", new MenuAction("_Browse Plugins…",
            () => WorkspaceActions.BrowsePluginsAsync(shell())) { Section = "plugins" });
        ui.RegisterMenuAction("Tools", new MenuSubmenu("Active _Plugins", () => shell().LoadedPlugins
            .Select(p => new MenuAction(Literal(p.Label), () => Task.CompletedTask) { ToolTip = p.Contributions }))
            { Section = "plugins" });
    }

    private async Task EditGameAsync()
    {
        if (shell().GameManager.CurrentGame is not { Id: > 0 }) return;
        if (CmmWindow.Main is { } owner) await GameSettingsDialog.ShowAsync(owner, shell());
    }

    /// <summary>A name the user typed, in which an underscore is not an access key.</summary>
    private static string Literal(string name) => name.Replace("_", "__");

    private static Func<Task> Do(Action run) => () => { run(); return Task.CompletedTask; };
}
