using System.Collections.Generic;
using System.Linq;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.ViewModels;

internal static class ModCounts
{
    /// <summary>The mods the user installed, which leaves out the capture folders.</summary>
    public static IEnumerable<IModInfo> Installed(this IEnumerable<IModInfo> rows) => rows.Where(m => !m.IsOverwrite);
}
