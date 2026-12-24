using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CatModManager.Ui.Views;

/// <summary>What the open game has downloaded, is downloading and waits for.</summary>
public partial class DownloadsView : UserControl
{
    public DownloadsView() => InitializeComponent();

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
