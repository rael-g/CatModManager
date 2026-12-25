using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>Profile &gt; Export Recipe.</summary>
public partial class ExportRecipeWindow : Window
{
    public ExportRecipeWindow() => InitializeComponent();

    public ExportRecipeWindow(IRecipeExport export) : this()
    {
        var model = new ExportRecipeViewModel(export, AskPathAsync);
        DataContext = model;
        CloseButton.Click += (_, _) => Close();
        Closed += (_, _) => model.Stop();
        Opened += async (_, _) => await model.LoadAsync();
    }

    private async Task<string?> AskPathAsync(string suggested)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Recipe",
            SuggestedFileName = suggested,
            DefaultExtension = "cmmrecipe",
            FileTypeChoices = [new FilePickerFileType("CatModManager recipe") { Patterns = ["*.cmmrecipe"] }],
        });
        return file?.TryGetLocalPath();
    }
}
