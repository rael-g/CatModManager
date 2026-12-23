using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CatModManager.Ui.Views;

/// <summary>The files this profile kept out of the game folder, and where they are.</summary>
public partial class OverridesView : UserControl
{
    public OverridesView() => InitializeComponent();

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
