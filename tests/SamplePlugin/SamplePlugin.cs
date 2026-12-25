using CatModManager.PluginSdk;

namespace SamplePlugin;

public sealed class Plugin : ICmmPlugin
{
    public void Initialize(IPluginContext context) => context.Ui.RegisterInspectorTab(new SampleTab());
}

public sealed class SampleTab : IInspectorTab
{
    private readonly SampleViewModel _viewModel = new();

    public string TabId => "sample";

    public string TabLabel => "SAMPLE";

    public bool IsVisible(IModInfo? selectedMod) => true;

    public object CreateView(IModInfo? mod)
    {
        _viewModel.Selected = mod?.Name ?? "No mod selected";
        return new SampleView { DataContext = _viewModel };
    }
}
