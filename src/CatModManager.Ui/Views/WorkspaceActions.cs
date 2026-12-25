using Avalonia.Platform.Storage;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CatModManager.Theme;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>
/// The actions the sidebar and the top menu both offer. Each does nothing while there is no main
/// window for its dialog to belong to.
/// </summary>
internal static class WorkspaceActions
{
    /// <summary>
    /// Installs every archive the user picks. Archive and folder are separate actions so that
    /// cancelling one picker never opens the other.
    /// </summary>
    public static async Task AddModFromArchiveAsync(IModManagerState state)
    {
        if (CmmWindow.Main is not { } owner) return;

        var files = await CmmPick.FilesAsync(owner, "Select Mod Archive",
            [CmmPick.Kind("Mod Archives", "*.zip", "*.7z", "*.rar", "*.tar"), CmmPick.AnyFile],
            startIn: state.DownloadsFolderPath);

        foreach (var file in files) await state.InstallModAsync(file);
    }

    /// <summary>Installs a mod the user already unpacked somewhere.</summary>
    public static async Task AddModFromFolderAsync(IModManagerState state)
    {
        if (CmmWindow.Main is not { } owner) return;

        if (await CmmPick.FolderAsync(owner, "Select Mod Folder", state.DownloadsFolderPath) is { } picked)
            await state.InstallModAsync(picked);
    }

    public static async Task ImportRecipeAsync(MainWindowViewModel vm)
    {
        if (CmmWindow.Main is not { } owner || vm.OpenImport is not { } open) return;

        var picked = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Recipe",
            FileTypeFilter =
            [
                new FilePickerFileType("Recipes and collections") { Patterns = ["*.cmmrecipe", "*.7z", "*.zip"] },
                FilePickerFileTypes.All,
            ],
        });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path) return;

        if (await open(path, false) == ImportOutcome.NotARecipe && vm.Tell != null)
            await vm.Tell("Import recipe", "This is not a recipe, nor a file a plugin reads as one.");
    }

    public static async Task ExportRecipeAsync(IRecipeExport recipes)
    {
        if (CmmWindow.Main is { } owner) await new ExportRecipeWindow(recipes).ShowDialog(owner);
    }

    /// <summary>Opens the plugin browser and takes in whatever it installed.</summary>
    public static async Task BrowsePluginsAsync(MainWindowViewModel vm)
    {
        if (vm.PluginBrowser is not { } browser) return;
        if (CmmWindow.Main is not { } owner) return;

        await new PluginBrowserWindow(browser).ShowDialog(owner);

        browser.RefreshInstalledPlugins();
    }
}
