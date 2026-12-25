using System.Collections.Generic;
using System.Threading.Tasks;

namespace CatModManager.PluginSdk;

/// <summary>Something the user can do to the mods selected in the list.</summary>
[ImplementedBy(ImplementedBy.Plugins)]
public interface IModAction : IModActionEntry
{
    /// <summary>Whether it can be used on these mods right now. False greys it out.</summary>
    bool IsEnabled(IReadOnlyList<IModInfo> mods) => mods.Count > 0;

    /// <summary>Whether it destroys something. Shown as such where the action is a button.</summary>
    bool IsDestructive => false;

    /// <summary>
    /// Runs the action. Mods changed before the first await are saved and redrawn once, however many
    /// there are. After it, use <see cref="IModManagerState.ChangeTogether"/> for the same.
    /// </summary>
    /// <returns>A line for the status bar, or null for none.</returns>
    Task<string?> ExecuteAsync(IReadOnlyList<IModInfo> mods);
}
