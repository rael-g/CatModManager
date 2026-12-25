using System.Collections.Generic;

namespace CatModManager.PluginSdk;

/// <summary>A submenu of mod actions, such as one per group in use.</summary>
[ImplementedBy(ImplementedBy.Plugins)]
public interface IModActionMenu : IModActionEntry
{
    /// <summary>What it opens onto, asked each time it is shown. Empty greys it out.</summary>
    IReadOnlyList<IModActionEntry> Items(IReadOnlyList<IModInfo> mods);
}
