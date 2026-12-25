using System.Collections.Generic;

namespace CatModManager.PluginSdk;

/// <summary>
/// Something offered on the mods selected in the list: an <see cref="IModAction"/> that does it, or
/// an <see cref="IModActionMenu"/> that opens onto more of them. Every member is called on the UI
/// thread with the whole selection, which is empty when nothing is selected.
/// </summary>
[ImplementedBy(ImplementedBy.Plugins)]
public interface IModActionEntry
{
    /// <summary>Label as the user reads it, e.g. "Check for Updates (Nexus)".</summary>
    string Label { get; }

    /// <summary>
    /// Entries naming the same section are shown together, apart from the others. Use one of
    /// <see cref="ModActionSection"/> to sit among CMM's own, or any other name for a new one.
    /// </summary>
    string Section { get; }

    /// <summary>Whether this has anything to do with these mods. False hides it.</summary>
    bool IsVisible(IReadOnlyList<IModInfo> mods) => true;
}
