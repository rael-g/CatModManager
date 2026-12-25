using CommunityToolkit.Mvvm.ComponentModel;

namespace SamplePlugin;

public sealed partial class SampleViewModel : ObservableObject
{
    [ObservableProperty] private string _selected = "";
}
