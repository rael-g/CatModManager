using CatModManager.PluginSdk;

namespace CmmPlugin.NexusCollections;

public sealed class NexusCollectionsPlugin : ICmmPlugin
{
    public void Initialize(IPluginContext context) =>
        context.Ui.RegisterRecipeReader(
            new CollectionRecipeReader(line => context.Log.Log($"[Nexus Collections] {line}")));
}
