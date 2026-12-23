using System.Collections.Generic;
using System.Threading.Tasks;

namespace CatModManager.PluginSdk;

/// <summary>
/// Something the user can do to the mods selected in the list. Every member is called on the UI
/// thread with the whole selection, which is empty when nothing is selected.
/// </summary>
public interface IModAction
{
    /// <summary>Label as the user reads it, e.g. "Check for Updates (Nexus)".</summary>
    string Label { get; }

    /// <summary>
    /// Actions naming the same section are shown together, apart from the others. Use one of
    /// <see cref="ModActionSection"/> to sit among CMM's own, or any other name for a new one.
    /// </summary>
    string Section { get; }

    /// <summary>Whether this action has anything to do with these mods. False hides it.</summary>
    bool IsVisible(IReadOnlyList<IModInfo> mods) => true;

    /// <summary>Whether it can be used on these mods right now. False greys it out.</summary>
    bool IsEnabled(IReadOnlyList<IModInfo> mods) => mods.Count > 0;

    /// <summary>
    /// Runs the action. Mods changed before the first await are saved and redrawn once, however many
    /// there are; after it, each change is saved as it is made.
    /// </summary>
    /// <returns>A line for the status bar, or null for none.</returns>
    Task<string?> ExecuteAsync(IReadOnlyList<IModInfo> mods);
}
