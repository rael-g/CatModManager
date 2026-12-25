using System.Collections.Generic;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Services;

/// <param name="Failed">The plugins with a value left out because trimming it threw.</param>
/// <param name="NotLoaded">The plugins whose data is left out because nothing here can trim it.</param>
public sealed record RecipePluginData(
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Values, IReadOnlyList<string> Failed,
    IReadOnlyList<string> NotLoaded);

/// <summary>The data every plugin keeps per profile.</summary>
public interface IPluginDataStore
{
    IPluginProfileData For(string pluginId);

    /// <summary>
    /// Keeps a value of a plugin that need not be here, as JSON. Unlike <see cref="For"/>, this does
    /// not count the plugin as loaded.
    /// </summary>
    void Store(long profileId, string pluginId, string key, string json);

    /// <summary>Takes back what <see cref="For"/> handed to a plugin that then failed to load.</summary>
    void Drop(string pluginId);

    /// <summary>Has every plugin bring the data of the profile up to date, before it is copied.</summary>
    void Gather(long profileId);

    /// <summary>
    /// <see cref="Gather"/>s, then lists everything stored for the profile, the JSON of each value
    /// by plugin id and key, whether or not the plugin is here.
    /// </summary>
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> AllOf(long profileId);

    /// <summary>
    /// <see cref="AllOf"/> for the loaded plugins, each value as its plugin has it go into a recipe
    /// that holds <paramref name="enabled"/>.
    /// </summary>
    RecipePluginData ForRecipe(long profileId, IReadOnlyList<EnabledMod> enabled);
}
