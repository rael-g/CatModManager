using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>What the open game has downloaded, is downloading and waits for.</summary>
public partial class DownloadsView : UserControl
{
    public DownloadsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is DownloadsViewModel model) model.AskFile = AskFileAsync;
        };
    }

    private async Task<string?> AskFileAsync(string title)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return null;

        var picked = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
