using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using CatModManager.Theme;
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

    private Task<string?> AskFileAsync(string title) => CmmPick.FileAsync(this, title);
}
