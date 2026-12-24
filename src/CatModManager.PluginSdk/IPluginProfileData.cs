using System;

namespace CatModManager.PluginSdk;

/// <summary>
/// What a plugin keeps about each profile, private to that plugin. CMM copies it when the profile is
/// duplicated and deletes it with the profile. It also travels in exported recipes, so no absolute path
/// and nothing about this machine belongs here: that is what <see cref="IPluginSettings"/> is for.
/// Values are stored as JSON.
/// </summary>
public interface IPluginProfileData
{
    /// <summary>
    /// The value stored for the profile under <paramref name="key"/>, or a fresh
    /// <typeparamref name="T"/> when there is none or it no longer reads as one. Never writes.
    /// </summary>
    T Get<T>(long profileId, string key) where T : class, new();

    /// <summary>Stores the value. A profile that does not exist takes nothing.</summary>
    void Set<T>(long profileId, string key, T value) where T : class;

    /// <summary>
    /// Raised before CMM copies or exports the data of a profile, with its id, on the thread that asked
    /// for it. A plugin that keeps the data elsewhere too brings it up to date here. A handler that
    /// throws is logged and stops nothing.
    /// </summary>
    event Action<long>? Gathering;
}
