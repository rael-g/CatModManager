using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Plugins;

/// <summary>The ids our plugins had before a plugin's id became the one of its package.</summary>
public static class RenamedPlugins
{
    public static IReadOnlyDictionary<string, string> Ids { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["nexus-mods"] = "CmmPlugin.NexusMods",
            ["nexus-collections"] = "CmmPlugin.NexusCollections",
            ["fomod-installer"] = "CmmPlugin.FomodInstaller",
            ["bethesda-tools"] = "CmmPlugin.BethesdaTools",
            ["capcom-re-engine"] = "CmmPlugin.REEngine",
            ["save-manager"] = "CmmPlugin.SaveManager",
        };

    /// <summary>
    /// The recipe with its plugin data under the current ids. A value already there under the
    /// current id wins over the one under the old id.
    /// </summary>
    public static Recipe Apply(Recipe recipe)
    {
        if (!recipe.PluginData.Keys.Any(Ids.ContainsKey)) return recipe;

        var data = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, values) in recipe.PluginData.OrderBy(p => Ids.ContainsKey(p.Key)))
        {
            var current = Ids.GetValueOrDefault(id, id);
            var merged = new Dictionary<string, string>(data.GetValueOrDefault(current) ?? new Dictionary<string, string>());
            foreach (var (key, value) in values) merged.TryAdd(key, value);
            data[current] = merged;
        }
        return recipe with { PluginData = data };
    }
}
