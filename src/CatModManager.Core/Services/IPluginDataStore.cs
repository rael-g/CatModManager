using System.Collections.Generic;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Services;

/// <summary>The data every plugin keeps per profile.</summary>
public interface IPluginDataStore
{
    IPluginProfileData For(string pluginId);

    /// <summary>
    /// Everything stored for the profile, the JSON of each value by plugin id and key, whether or not
    /// the plugin is here.
    /// </summary>
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> AllOf(long profileId);
}
