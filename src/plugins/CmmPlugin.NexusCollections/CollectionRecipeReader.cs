using CatModManager.PluginSdk;

namespace CmmPlugin.NexusCollections;

/// <param name="log">Receives what was ignored or cannot be had.</param>
public sealed class CollectionRecipeReader(Action<string> log) : IRecipeReader
{
    public bool MayRead(IReadOnlyList<string> entries) =>
        entries.Contains("collection.json", StringComparer.OrdinalIgnoreCase);

    public bool CanRead(string folder) => CollectionManifestReader.IsCollection(folder);

    public RecipeReading Read(string folder, string workFolder)
    {
        var manifest = CollectionManifestReader.Read(folder, workFolder, log);
        return CollectionTranslator.Translate(manifest, new RecipeGame(null, "", manifest.Domain), log);
    }
}
