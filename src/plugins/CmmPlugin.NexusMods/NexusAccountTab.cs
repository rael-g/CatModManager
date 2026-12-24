using CatModManager.PluginSdk;

namespace CmmPlugin.NexusMods;

internal sealed class NexusAccountTab : IInspectorTab
{
    private readonly IDownloadSource _source;
    private object? _view;

    public string TabId    => "nexus-account";
    public string TabLabel => "NEXUS";

    public NexusAccountTab(IDownloadSource source) => _source = source;

    public bool IsVisible(IModInfo? mod) => true;

    public object CreateView(IModInfo? mod) => _view ??= _source.CreateStatusView()!;
}
