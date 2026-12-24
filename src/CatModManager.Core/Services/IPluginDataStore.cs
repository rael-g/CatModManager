using System.Collections.Generic;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Services;

/// <summary>The data every plugin keeps per profile.</summary>
public interface IPluginDataStore
{
    IPluginProfileData For(string pluginId);

    /// <summary>Has every plugin bring the data of the profile up to date, before it is copied.</summary>
    void Gather(long profileId);

    /// <summary>
    /// <see cref="Gather"/>s, then lists everything stored for the profile, the JSON of each value
    /// by plugin id and key, whether or not the plugin is here.
    /// </summary>
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> AllOf(long profileId);
}
