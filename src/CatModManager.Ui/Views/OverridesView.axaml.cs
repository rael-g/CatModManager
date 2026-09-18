using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CatModManager.Ui.Views;

/// <summary>
/// The workspace screen for what was kept out of the game folder. Takes the window's own view model
/// as its data context, like the mod list beside it.
/// </summary>
public partial class OverridesView : UserControl
{
    public OverridesView() => InitializeComponent();

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
