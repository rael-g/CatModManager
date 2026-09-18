using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using CatModManager.Theme;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>
/// The actions the sidebar and the top menu both offer. They need a dialog owner, which is why they
/// take a <see cref="Visual"/> rather than living on the view model.
/// </summary>
internal static class WorkspaceActions
{
    /// <summary>
    /// Installs every archive the user picks.
    ///
    /// Archive and folder are separate entries rather than one picker falling back to the other. The
    /// fallback made cancelling the file dialog open a folder dialog, so backing out of "add a mod"
    /// took two dismissals and looked like the app had ignored the first one.
    /// </summary>
    public static async Task AddModFromArchiveAsync(Visual owner, MainWindowViewModel vm)
    {
        var files = await CmmPick.FilesAsync(owner, "Select Mod Archive",
            [CmmPick.Kind("Mod Archives", "*.zip", "*.7z", "*.rar", "*.tar"), CmmPick.AnyFile],
            startIn: vm.GameConfig.DownloadsFolderPath);

        foreach (var file in files)
            await vm.AddModCommand.ExecuteAsync(file);
    }

    /// <summary>Installs a mod the user already unpacked somewhere.</summary>
    public static async Task AddModFromFolderAsync(Visual owner, MainWindowViewModel vm)
    {
        if (await CmmPick.FolderAsync(owner, "Select Mod Folder", vm.GameConfig.DownloadsFolderPath)
            is { } picked)
            await vm.AddModCommand.ExecuteAsync(picked);
    }

    /// <summary>
    /// Opens the plugin browser and takes in whatever it installed. Does nothing when the owner is
    /// not on screen: a modal dialog has nothing to be modal to.
    /// </summary>
    public static async Task BrowsePluginsAsync(Visual owner, MainWindowViewModel vm)
    {
        if (vm.PluginBrowser is not { } browser) return;
        if (TopLevel.GetTopLevel(owner) is not Window window) return;

        await new PluginBrowserWindow(browser).ShowDialog(window);

        browser.RefreshInstalledPlugins();
    }
}
