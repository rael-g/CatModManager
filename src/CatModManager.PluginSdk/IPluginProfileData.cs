using System;
using System.Collections.Generic;

namespace CatModManager.PluginSdk;

/// <summary>A mod enabled in the profile being exported.</summary>
/// <param name="Folder">Where its files are on this machine.</param>
public sealed record EnabledMod(string Name, string Folder);

/// <summary>What of one stored value goes into a recipe.</summary>
/// <param name="value">The value as stored, in JSON.</param>
/// <returns>The JSON to write, or null to leave the value out.</returns>
public delegate string? RecipeValueFilter(string key, string value, IReadOnlyList<EnabledMod> enabled);

/// <summary>
/// What a plugin keeps about each profile, private to that plugin. CMM copies it when the profile is
/// duplicated and deletes it with the profile. It also travels in exported recipes, so no absolute path
/// and nothing about this machine belongs here: that is what <see cref="IPluginSettings"/> is for.
/// Values are stored as JSON.
/// </summary>
[ImplementedBy(ImplementedBy.Cmm)]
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

    /// <summary>
    /// Registers how this plugin's values go into a recipe, replacing what was registered before. It
    /// is called on the thread that asked for the export and changes nothing that is stored. A value it
    /// throws on is left out of the recipe and reported as withheld. A plugin that registers none has
    /// its data written whole, and is then responsible for storing nothing a recipe must not hold.
    /// </summary>
    void ForRecipes(RecipeValueFilter filter);
}
