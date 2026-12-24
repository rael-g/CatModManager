using CatModManager.PluginSdk;

namespace CmmPlugin.NexusCollections;

public sealed class NexusCollectionsPlugin : ICmmPlugin
{
    public string Id          => "nexus-collections";
    public string DisplayName => "Nexus Collections";
    public string Version     => typeof(NexusCollectionsPlugin).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    public string Author      => "CMM";

    public void Initialize(IPluginContext context) =>
        context.Ui.RegisterRecipeReader(
            new CollectionRecipeReader(line => context.Log.Log($"[{DisplayName}] {line}")));
}
