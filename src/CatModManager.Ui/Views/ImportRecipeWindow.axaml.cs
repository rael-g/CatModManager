using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CatModManager.Core.Imports;
using CatModManager.PluginSdk;
using CatModManager.Theme;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>Profile &gt; Import Recipe, and a download that says how to recreate a profile.</summary>
public partial class ImportRecipeWindow : Window
{
    public ImportRecipeWindow() => InitializeComponent();

    public ImportRecipeWindow(MainWindowViewModel shell, RecipeImport import, string path, bool fromDownload)
        : this()
    {
        var game = shell.CurrentGameId;
        var model = new ImportRecipeViewModel(
            cancellation => import.OpenAsync(game, path, cancellation), path, fromDownload,
            new ImportScreen(AskFolderAsync, url => DesktopOpen.Try(url), shell.ShowImportedAsync,
                outcome => Close(outcome)));
        DataContext = model;
        Closed += (_, _) => model.Dispose();
        Opened += async (_, _) => await model.LoadAsync();
    }

    /// <summary>Shows the window over the main one, for the open game.</summary>
    public static async Task<ImportOutcome> OpenAsync(
        MainWindowViewModel shell, RecipeImport import, string path, bool fromDownload)
    {
        if (CmmWindow.Main is not { } owner) return ImportOutcome.Closed;
        if (shell.CurrentGameId == 0)
        {
            if (shell.Tell != null) await shell.Tell("Import recipe", "Open the game it is for first.");
            return ImportOutcome.Closed;
        }

        return await new ImportRecipeWindow(shell, import, path, fromDownload)
            .ShowDialog<ImportOutcome>(owner);
    }

    private async Task<string?> AskFolderAsync(string title)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }
}
