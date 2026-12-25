using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace SamplePlugin;

public sealed partial class SampleView : UserControl
{
    public SampleView() => AvaloniaXamlLoader.Load(this);
}
